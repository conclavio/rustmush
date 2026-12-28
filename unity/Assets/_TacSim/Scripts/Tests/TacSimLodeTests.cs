#if !UNITY_5_3_OR_NEWER
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The mining test at Ahuna Flank in a whole client. `site_map_echoes.json` was written by hand from the plan of the test and
    /// is not recorded from a server.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private static JsonNode Echoes() =>
            JsonNode.Parse(File.ReadAllText(TacSimDeadControlTests.RepoPath("unity/Assets/_TacSim/Scripts/Tests/Fixtures~/site_map_echoes.json")));

        private TacSimMissionOverlays Ground => _coord.Hud.Overlays;

        /// <summary>A rig stands on the ground at Ahuna, and the player looks at its metals.</summary>
        private void OnTheGround(string ground = null)
        {
            OpenClient();
            Aboard("bay", "pad", ground ?? @"[{ ""slot"": 1, ""state"": ""out"" }]");
            _coord.SurfaceStage.SetOreFamilyFilter("metals");
        }

        private void Maps(JsonNode frame)
        {
            _server.Panel("site.map", "keyframe", frame);
            _server.Client.PumpMainThread();
            Ground.RefreshSurfaceHud();
        }

        private void Told(string ask, string find)
        {
            _server.Panel("tv.status", "keyframe", JsonNode.Parse($@"{{ ""rig"": {{ ""tv"": 4111, ""slot"": 1, ""hull"": 411, ""state"": ""out"", ""doing"": null, ""plan"": null, ""ask"": {ask}, ""find"": {find} }} }}"));
            _server.Client.PumpMainThread();
            Ground.RefreshSurfaceHud();
        }

        private static string Find(string id, string title) => $@"{{ ""id"": ""{id}"", ""good"": ""star_window"", ""title"": ""{title}"", ""lines"": [""It is a church.""] }}";

        private string Drill => Ground.GetOverlayActionSlotLabel("Surface Rig", 2);

        [Test]
        public void TheDrillButtonAsksToGoDeeper_WithTheHeat_AndSendsTheOrderOfTheServer()
        {
            OnTheGround();
            var map = Echoes();
            Maps(map);
            Assert.AreEqual("GO DEEPER · 25%", Drill);
            StringAssert.Contains("Richer below, if the core holds: 25 in 100 come up crushed.", Ground.SurfaceReadingsTextForTests);
            StringAssert.EndsWith("✓ 3. DRIVE -> ▸ 4. DEEPER -> 5. RECOVER", Ground.SurfacePipelineSnapshot);
            _sent.Clear();
            Assert.IsTrue(Ground.TriggerSurfaceActionSlot(2));
            CollectionAssert.AreEqual(new[] { "+tv/1 mine metals at=C117:7 go" }, _sent);

            // No room for the next core.
            var ask = map["site"]["rigs"][0]["ask"];
            ask["yes"] = JsonNode.Null;
            ask["text"] = JsonNode.FromString("The hopper has no room for a core. Bring the rig in.");
            Maps(map);
            StringAssert.Contains("Bring the rig in.", Ground.SurfaceReadingsTextForTests);
            Assert.IsFalse(Ground.IsSurfaceDrillInteractable);
            StringAssert.EndsWith("▸ 5. RECOVER", Ground.SurfacePipelineSnapshot);

            // The next act of the rig ends the question.
            Told("null", "null");
            Assert.AreEqual("CORE / DRILL", Drill);
            Assert.IsTrue(Ground.IsSurfaceDrillInteractable);
            _sent.Clear();
            Assert.IsTrue(Ground.TriggerSurfaceActionSlot(2));
            CollectionAssert.AreEqual(new[] { "+tv/1 mine go" }, _sent);
        }

        [Test]
        public void TheQuestionOfOneRigIsNotThatOfAnother()
        {
            OnTheGround(@"[{ ""slot"": 1, ""state"": ""out"" }, { ""slot"": 2, ""state"": ""out"" }]");
            var map = Echoes();
            var second = map["site"]["rigs"][0].Clone();
            second["slot"] = JsonNode.FromLong(2);
            second["ask"] = second["find"] = JsonNode.Null;
            map["site"]["rigs"].Add(second);
            Maps(map);
            Assert.AreEqual("GO DEEPER · 25%", Drill);
            _coord.SurfaceStage.SelectRigSlot(2);
            Ground.RefreshSurfaceHud();
            Assert.AreEqual("CORE / DRILL", Drill);
            _sent.Clear();
            Ground.TriggerSurfaceActionSlot(2);
            CollectionAssert.AreEqual(new[] { "+tv/2 mine go" }, _sent);
        }

        [Test]
        public void TheDrillTakesTheOreOfTheQuest_WhereThePocketHasIt_AtASiteWithEchoesOnly()
        {
            OnTheGround();
            _coord.Hud.QuestJournal.ApplyQuestsPanel(TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, 0));
            _coord.SurfaceStage.SetOreFamilyFilter("carbon");
            string Sends(bool echoes, int metres)
            {
                var map = Echoes();
                map["site"]["echoes"] = JsonNode.FromBool(echoes);
                map["site"]["family_word"] = JsonNode.FromString("carbon");
                map["site"]["rigs"][0]["ask"] = JsonNode.Null;
                map["site"]["readings"] = JsonNode.Parse($@"[{{ ""target"": ""C102"", ""cell"": [3, 2], ""m"": {metres}, ""dir"": """", ""family"": ""carbon"", ""grade"": null, ""text"": ""C102 carbon feedstock: faint dark echo"",
                    ""hint"": {{ ""group"": ""dark"", ""strength"": ""faint"", ""depth"": ""shallow"", ""drilled_t"": 0 }} }}]");
                Maps(map);
                _sent.Clear();
                Ground.TriggerSurfaceActionSlot(2);
                return _sent.Single();
            }
            Assert.AreEqual("+tv/1 mine carbon go", Sends(true, 4));
            Assert.AreEqual("+tv/1 mine go", Sends(true, 60), "the pocket with it is somewhere else");
            Assert.AreEqual("+tv/1 mine go", Sends(false, 4));
        }

        [Test]
        public void TheHopperIsListedByWhatIsInIt_AndNeverPricedAsOneOre()
        {
            OnTheGround();
            var map = Echoes();
            Maps(map);
            string card = Ground.SurfaceReadingsTextForTests;
            StringAssert.Contains("1 flight recorder 2000cr · 5 t metal ore 350cr · 3 cases cobalt bloom 180cr · 5 cases penny copper 120cr · and 2 more", card);
            StringAssert.Contains("HOPPER ~2752cr:", card);
            StringAssert.Contains("FLEET HOPPERS: 7/12t (~2752cr)", Ground.SurfaceFleetExtractionSnapshot);
            Told("null", "null");
            StringAssert.Contains("HOPPER ~2752cr:", Ground.SurfaceReadingsTextForTests, "a status does not say what is in it");
            StringAssert.StartsWith("SITE ORE MARKET: ", Ground.SurfaceOreMarketSnapshot);
            StringAssert.DoesNotContain("~", Ground.SurfaceOreMarketSnapshot);

            // Everywhere else the ore in it has its price, as before.
            map["site"].AsObject().Remove("echoes");
            map["site"]["rigs"][0].AsObject().Remove("contents");
            Maps(map);
            StringAssert.Contains("Hopper (7t): ~", Ground.SurfaceOreMarketSnapshot);
        }

        [Test]
        public void AnEchoIsShownAsAnEcho_AndNoFilterOfAnotherSiteHidesIt()
        {
            OnTheGround();
            _coord.SurfaceStage.SetReadingFilterMode(TacSim.Surface.SurfaceReadingFilterMode.RichOnly);
            Maps(Echoes());
            StringAssert.StartsWith("POCKETS (3): 1 Odd · 1 Strong · 1 Faint · Top: C140 (22m NE)", Ground.SurfaceReadingPortfolioSnapshot);
            var beacons = _coord.SurfaceStage.OreBeacons;
            CollectionAssert.AreEqual(new[] { "Odd", "Strong", "Faint" }, beacons.Select(beacon => beacon.Echo.Word));
            CollectionAssert.AllItemsAreUnique(new[] { beacons[0].Echo.Color, beacons[1].Echo.Color });
            Assert.AreEqual(beacons[1].Echo.Color, beacons[2].Echo.Color, "the kind of ground");
            StringAssert.StartsWith("C117 strong metallic echo, deep", beacons[1].Label);
            Assert.IsTrue(_coord.SurfaceStage.TryFindBestOreBeacon(out var best, out _, out _));
            Assert.IsTrue(best.Echo.IsOdd);
            Color Glyph(char glyph) => TacSimTerrainDecoder.ColorForTerrain(TerrainCellClass.Regolith, "ceres", 0f, glyph);
            CollectionAssert.AllItemsAreUnique(new[] { Glyph('*'), Glyph('!'), Glyph(';'), Glyph(',') });
        }

        [Test]
        public void AHoleThatIsDrilledComesAfterEveryEchoThatIsNot()
        {
            OnTheGround();
            string Best(int odd, int strong, int faint)
            {
                var map = Echoes();
                int[] drilled = { odd, strong, faint };
                for (int i = 0; i < drilled.Length; i++) map["site"]["readings"][i]["hint"]["drilled_t"] = JsonNode.FromLong(drilled[i]);
                Maps(map);
                Assert.IsTrue(_coord.SurfaceStage.TryFindBestOreBeacon(out var best, out _, out _));
                string name = best.Label.Substring(0, 4);
                StringAssert.Contains($"Top: {name} ", Ground.SurfaceReadingPortfolioSnapshot);
                return name;
            }
            Assert.AreEqual("C140", Best(0, 0, 0));
            Assert.AreEqual("C117", Best(5, 0, 0));
            Assert.AreEqual("C102", Best(5, 7, 0));

            // The ore of a quest comes first, and there too the hole that is not drilled.
            _coord.Hud.QuestJournal.ApplyQuestsPanel(TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, 0));
            string family = _coord.SurfaceStage.QuestTargetFamily;
            var quest = Echoes();
            var readings = quest["site"]["readings"];
            for (int i = 0; i < 3; i++) readings[i]["family"] = JsonNode.FromString(i == 0 ? "volatiles" : family);
            Maps(quest);
            Assert.IsTrue(_coord.SurfaceStage.TryFindBestOreBeacon(out var target, out _, out _));
            Assert.IsTrue(target.IsQuestTarget);
            StringAssert.StartsWith("C102", target.Label, "C117 is nearer, and it is drilled");
        }

        [TestCase("flight_recorder")]
        [TestCase("flight_recorder_ore")]
        [TestCase("survey_rover_ore")]
        [TestCase("lost_survey_rover")]
        public void AFindIsKnownWithTheEndingOfAnOre_AndWithout(string good)
        {
            Assert.IsTrue(TacSimLode.IsFind(good));
            Assert.IsFalse(TacSimLode.IsTreasure(good));
            Assert.IsTrue(TacSimLode.IsTreasure("sky_silver_ore"));
            Assert.IsFalse(TacSimLode.IsFind("metal_ore"));
        }

        [Test]
        public void ThePlanSaysThatItDigsPlainOre_AndKeepsOffTheOddEcho()
        {
            OnTheGround();
            Maps(Echoes());
            Assert.AreEqual("PLAN (PLAIN ORE)", Ground.SurfaceAutoPlanLabelSnapshot);
            _sent.Clear();
            Ground.TriggerSurfaceAutoPlanForTests();
            CollectionAssert.AreEqual(new[] { "+tv/1 plan C117,C102 family=metals go" }, _sent);
        }

        [Test]
        public void AFindIsToldOnce_AndNotWhenItWasThereAtTheLogin()
        {
            OnTheGround();
            var callouts = _coord.Hud.FloatingCallouts;
            Told("null", Find("4111-52", "FLIGHT RECORDER"));
            Maps(Echoes());
            Assert.AreNotEqual("FLIGHT RECORDER", callouts.ActiveMilestoneBannerText, "it was there before");
            StringAssert.Contains("FLIGHT RECORDER", Ground.SurfaceReadingsTextForTests);
            StringAssert.Contains("Ahuna in sight.", Ground.SurfaceReadingsTextForTests);

            Told("null", "null");
            StringAssert.DoesNotContain("Ahuna in sight.", Ground.SurfaceReadingsTextForTests);
            Told("null", Find("4111-60", "STAR WINDOW"));
            Assert.AreEqual("STAR WINDOW", callouts.ActiveMilestoneBannerText);
            Assert.AreEqual("market_chime", _coord.Audio.LastPlayedSfxKindForTests);
            StringAssert.Contains("It is a church.", Ground.SurfaceReadingsTextForTests);

            callouts.ShowMilestoneBanner("SOMETHING ELSE", Color.white);
            Told("null", Find("4111-60", "STAR WINDOW"));
            Assert.AreEqual("SOMETHING ELSE", callouts.ActiveMilestoneBannerText);

            // Another character comes in, and the same find is no news to them.
            _coord.Hud.QuestJournal.ResetSessionState();
            Aboard("bay", "pad", @"[{ ""slot"": 1, ""state"": ""out"" }]");
            Told("null", Find("4111-60", "STAR WINDOW"));
            Assert.AreEqual("SOMETHING ELSE", callouts.ActiveMilestoneBannerText);
        }

        [Test]
        public void AMineralOfTheBestKindIsTold_WhenThereIsMoreOfIt()
        {
            OnTheGround();
            var callouts = _coord.Hud.FloatingCallouts;
            void Holds(int silver)
            {
                var map = Echoes();
                var rig = map["site"]["rigs"][0];
                rig["find"] = JsonNode.Null;
                rig["contents"] = JsonNode.Parse($@"[{{ ""good"": ""sky_silver_ore"", ""label"": ""sky silver"", ""unit"": ""case"", ""qty"": {silver}, ""worth_cr"": {silver * 200} }}]");
                Maps(map);
            }
            Holds(1);
            Assert.IsFalse(callouts.ActiveMilestoneBannerText.Contains("SILVER"), "it was there before");
            Holds(3);
            Assert.AreEqual("3 CASES SKY SILVER", callouts.ActiveMilestoneBannerText);
            callouts.ShowMilestoneBanner("SOMETHING ELSE", Color.white);
            Holds(3);
            Assert.AreEqual("SOMETHING ELSE", callouts.ActiveMilestoneBannerText);
        }

        // ---- Goods that this build does not know ------------------------------------------------------------

        private static JsonNode Case(string good, string label, int cases, int listing, int price)
        {
            var lot = FullHoldFeed.Lot(good, label, cases, "mined", $@"{{""listing"":{listing},""unit_price_minor"":{price},""price_text"":""{price / 100}.00cr"",""qty"":40,""net_unit_minor"":{price}}}");
            lot["unit"] = JsonNode.FromString("case");
            lot["unit_mass_kg"] = JsonNode.FromLong(100);
            lot["total_mass_kg"] = JsonNode.FromLong(cases * 100);
            return lot;
        }

        [Test]
        public void EveryWindowOpensWithAGoodThatThisBuildDoesNotKnow()
        {
            const string good = "unheard_of_ore", label = "unheard-of ore";
            Assert.IsFalse(TacSimReference.HasGood(good));
            OpenFullHold();
            foreach (var page in new[] { TradeFrame, _server.Frames["port.trade after"] })
                foreach (string side in new[] { "ask", "bid" })
                {
                    var row = page["listings"].AsArray().FirstOrDefault(one => one.Str("side") == side)?.Clone();
                    if (row == null) continue;
                    row["id"] = JsonNode.FromLong(side == "ask" ? 901 : 902);
                    row["good"] = JsonNode.FromString(good);
                    row["good_label"] = JsonNode.FromString(label);
                    page["listings"].Add(row);
                }
            _server.Change("port.trade");
            Loads(86, Case(good, label, 20, 902, 6000), Ore(10));
            foreach (TradeTerminalTab tab in Enum.GetValues(typeof(TradeTerminalTab)))
            {
                _coord.Hud.SwitchTradeTerminalTab(tab);
                Frames(3);
                _coord.Hud.RefreshTradeTerminal();
            }
            _coord.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Exchange);
            Frames(2);
            StringAssert.Contains(label, string.Join("\n", _coord.Hud.GetComponentsInChildren<Text>(true).Select(text => text.text)));
            _coord.Hud.CharacterSheet.SetOpen(true);
            _coord.Hud.CharacterSheet.RefreshContents();
            _coord.Hud.OpsDirectory.SetOpen(true);
            _coord.Hud.OpsDirectory.RefreshModalContents();
            Frames(2);
        }

        [Test]
        public void AJobOrALoopWithAGoodThatThisBuildDoesNotKnow_DoesNotThrow()
        {
            const string good = "unheard_of_ore";
            OpenFullHold();
            var job = new TacSimJobFacts { Title = "Haul", Good = good, MassKg = 1000, VolumeL = 400, PayMinor = 100, PayText = "1.00cr", EndsAt = "stickney" };
            Assert.DoesNotThrow(() => TacSimEconomyParsers.BuildJobAndTradeStackPlan(new[] { job }, Trade, "stickney"));

            Trade.Listings.Add(new MarketListingRow { ListingId = 901, GoodCode = good, ItemName = "unheard-of ore", UnitPriceMinor = 100, Quantity = 10 });
            Trade.BulletinByGood[good] = new System.Collections.Generic.List<PortBulletinQuote>
            {
                new PortBulletinQuote { PortId = "stickney", PortName = "Stickney Yards", BestBidMinor = 900, BidQuantity = 10 },
            };
            Assert.DoesNotThrow(() => TacSimEconomyParsers.BuildRoundTripCircuitPlan(Trade));
        }

        [Test]
        public void AFindIsNotSoldWithTheRestOfTheHold()
        {
            OpenFullHold();
            Loads(86, Case("flight_recorder", "flight recorder", 1, 7, 200_000), Case("star_iron_ore", "star iron", 10, 8, 1_000), Ore(10));
            Assert.AreEqual(3, Trade.ComputeSellableCargoOffers().Count, "each row still sells it");
            Assert.IsTrue(Trade.TryEvaluateExchangeHoldLiquidation(out var sale));
            CollectionAssert.AreEquivalent(new[] { "star_iron_ore", "metal_ore" }, sale.Offers.Select(offer => offer.Bid.GoodCode));
            Assert.AreEqual((2, 10 * 1_000L + 10 * 7_000L), (sale.TotalLotCount, sale.TotalGrossMinor));
            Loads(86, Case("flight_recorder", "flight recorder", 1, 7, 200_000));
            Assert.IsFalse(Trade.TryEvaluateExchangeHoldLiquidation(out _));
        }
    }
}
#endif
