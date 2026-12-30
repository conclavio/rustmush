#if !UNITY_5_3_OR_NEWER
using System;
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
    /// The mining test at Ahuna Flank in a whole client. `site_map_echoes.json` is a frame of the server, and the web and the
    /// terminal read it too.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private static JsonNode Echoes() => ScreenStage.Fixture("site/site_map_echoes.json");

        private static JsonNode Reading(JsonNode map, string target) => map["site"]["readings"].AsArray().Single(row => row.Str("target") == target);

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
            Assert.AreEqual("GO DEEPER · 82%", Drill);
            StringAssert.Contains("About the same below, if the core holds: 82 in 100 come up crushed.", Ground.SurfaceReadingsTextForTests);
            StringAssert.EndsWith("✓ 3. DRIVE -> ▸ 4. DEEPER -> 5. RECOVER", Ground.SurfacePipelineSnapshot);
            _sent.Clear();
            Assert.IsTrue(Ground.TriggerSurfaceActionSlot(2));
            CollectionAssert.AreEqual(new[] { "+tv/1 mine metals at=N241:5 go" }, _sent);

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
        public void TheDrillButtonPromisesNoMoreThanTheSentence()
        {
            OnTheGround();
            string Says(string sign, int risk)
            {
                var map = Echoes();
                var ask = map["site"]["rigs"][0]["ask"];
                ask["sign"] = JsonNode.FromString(sign);
                ask["crush_pct"] = JsonNode.FromLong(risk);
                Maps(map);
                return Drill;
            }
            Assert.AreEqual("GO DEEPER · 82%", Says("richer", 82));
            // With no clear sign it can be a last core of 1 t, which nothing crushes.
            Assert.AreEqual("GO DEEPER · UP TO 82%", Says("none", 82));
            Assert.AreEqual("GO DEEPER", Says("none", 0));
        }

        [Test]
        public void TheLongestWordsOfTheDrillStandWholeOnItsButton_WithTheLettersOfTheClientAt150Percent()
        {
            OnTheGround();
            var map = Echoes();
            map["site"]["rigs"][0]["ask"]["sign"] = JsonNode.FromString("none");
            Maps(map);
            var words = Ground.GetComponentsInChildren<Button>(true).Single(button => button.gameObject.name == "Btn_CORE / DRILL").GetComponentInChildren<Text>();
            var bar = (RectTransform)words.transform.parent.parent;
            var row = bar.GetComponent<HorizontalLayoutGroup>();
            // The pill at the left takes its width first. It and the buttons share the rest of the row, also with the way home in it.
            var pill = bar.GetComponentInChildren<LayoutElement>(true);
            float rest = 1280f + bar.offsetMax.x - bar.offsetMin.x - row.padding.left - row.padding.right - row.spacing * (bar.childCount - 1) - pill.preferredWidth;
            float high = bar.offsetMax.y - bar.offsetMin.y - row.padding.top - row.padding.bottom;
            var label = words.rectTransform;
            var room = new Vector2(rest / bar.childCount + label.offsetMax.x - label.offsetMin.x, high + label.offsetMax.y - label.offsetMin.y);

            // The bold letters of the client's font, in thousandths of their size. A line is 1.15 high.
            int Wide(char letter) => "GO".IndexOf(letter) >= 0 ? 778 : "CDRU".IndexOf(letter) >= 0 ? 722 : "EPS".IndexOf(letter) >= 0 ? 667 : "FLT".IndexOf(letter) >= 0 ? 611
                : char.IsDigit(letter) ? 556 : letter == '%' ? 889 : letter == '·' ? 333 : letter == ' ' ? 278 : throw new ArgumentException(letter.ToString());
            Vector2 Measure(string text, int size, float width)
            {
                float Length(string part) => part.Sum(Wide) * size / 1000f;
                if (width <= 0f) return new Vector2(Length(text), size * 1.15f);
                int lines = 1;
                float at = 0f;
                foreach (string word in text.Split(' '))
                {
                    if (at > 0f && at + Length(word) > width) { lines++; at = 0f; }
                    at += Length(word + " ");
                }
                return new Vector2(width, lines * size * 1.15f);
            }
            Assert.AreEqual("GO DEEPER · UP TO 82%", words.text);
            int given = TacSimButtonWords.SizeFor(words.text, words.fontSize, room, Measure);
            Assert.LessOrEqual(Measure(words.text, given, room.x).y, room.y, $"letters of {given}, {room.x} wide");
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
            Assert.AreEqual("GO DEEPER · 82%", Drill);
            _coord.SurfaceStage.SelectRigSlot(2);
            Ground.RefreshSurfaceHud();
            Assert.AreEqual("CORE / DRILL", Drill);
            _sent.Clear();
            Ground.TriggerSurfaceActionSlot(2);
            CollectionAssert.AreEqual(new[] { "+tv/2 mine go" }, _sent);
        }

        [Test]
        public void TheDrillTakesTheOreOfTheQuest_WhereThePocketHasIt()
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
            Assert.AreEqual("+tv/1 mine carbon go", Sends(false, 4), "with no ore named, the server takes the one with the most tonnes left");
            Assert.AreEqual("+tv/1 mine go", Sends(false, 60));
        }

        /// <summary>A quest that asks for a scan and a sounding alone needs no ore.</summary>
        [Test]
        public void AQuestWithoutAMiningStep_NamesNoOre()
        {
            OnTheGround();
            var panel = TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, 0);
            foreach (var quest in panel.Active) quest.Checkpoints.RemoveAll(step => step.Title.StartsWith("Mine at least"));
            _coord.Hud.QuestJournal.ApplyQuestsPanel(panel);
            Assert.IsTrue(_coord.Hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var status) && !status.HasMineStep, "the quest of this test has a mining step");
            var map = Echoes();
            map["site"]["family_word"] = JsonNode.FromString("carbon");
            var rig = map["site"]["rigs"][0];
            rig["ask"] = JsonNode.Null;
            Maps(map);
            _sent.Clear();
            Ground.TriggerSurfaceActionSlot(2);
            CollectionAssert.AreEqual(new[] { "+tv/1 mine go" }, _sent);
            rig["run"] = JsonNode.Parse(@"{ ""k"": 1, ""cycles"": 4, ""text"": ""drilling"" }");
            rig["doing"] = JsonNode.Parse(@"{ ""kind"": ""mine"", ""k"": 1, ""cycles"": 4, ""ore"": ""ice ore"" }");
            Maps(map);
            StringAssert.DoesNotContain("THIS RUN DRILLS", Ground.SurfaceReadingsTextForTests);
        }

        [TestCase("ice ore", true)]
        [TestCase("carbon ore", false)]
        public void TheCardSaysWhenARunDrillsAnotherOreThanTheQuestNeeds(string ore, bool warns)
        {
            OnTheGround();
            _coord.Hud.QuestJournal.ApplyQuestsPanel(TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, 0));
            var map = Echoes();
            var rig = map["site"]["rigs"][0];
            rig["ask"] = JsonNode.Null;
            rig["run"] = JsonNode.Parse(@"{ ""k"": 1, ""cycles"": 4, ""text"": ""drilling"" }");
            rig["doing"] = JsonNode.Parse($@"{{ ""kind"": ""mine"", ""k"": 1, ""cycles"": 4, ""ore"": ""{ore}"" }}");
            Maps(map);
            const string warning = "THIS RUN DRILLS ICE ORE.</b> The quest needs carbon ore.";
            Assert.AreEqual(warns, Ground.SurfaceReadingsTextForTests.Contains(warning), Ground.SurfaceReadingsTextForTests);
        }

        [Test]
        public void TheHopperIsListedByWhatIsInIt_AndNeverPricedAsOneOre()
        {
            OnTheGround();
            var map = Echoes();
            Maps(map);
            string card = Ground.SurfaceReadingsTextForTests;
            StringAssert.Contains("1 sealed crate 500cr · 3 t metal ore 210cr · 6 cases penny copper 102cr · 10 cases star iron 40cr · and 1 more", card);
            StringAssert.Contains("HOPPER ~855cr:", card);
            StringAssert.Contains("FLEET HOPPERS: 5/12t (~855cr)", Ground.SurfaceFleetExtractionSnapshot);
            Told("null", "null");
            StringAssert.Contains("HOPPER ~855cr:", Ground.SurfaceReadingsTextForTests, "a status does not say what is in it");
            StringAssert.StartsWith("SITE ORE MARKET: ", Ground.SurfaceOreMarketSnapshot);
            StringAssert.DoesNotContain("~", Ground.SurfaceOreMarketSnapshot);

            // Everywhere else the ore in it has its price, as before.
            map["site"].AsObject().Remove("echoes");
            map["site"]["rigs"][0].AsObject().Remove("contents");
            Maps(map);
            StringAssert.Contains("Hopper (5t): ~", Ground.SurfaceOreMarketSnapshot);
        }

        [Test]
        public void AnEchoIsShownAsAnEcho_AndNoFilterOfAnotherSiteHidesIt()
        {
            OnTheGround();
            _coord.SurfaceStage.SetReadingFilterMode(TacSim.Surface.SurfaceReadingFilterMode.RichOnly);
            Maps(Echoes());
            StringAssert.StartsWith("POCKETS (8): 1 Odd · 2 Strong · 5 Faint · Top: M21", Ground.SurfaceReadingPortfolioSnapshot);
            var beacons = _coord.SurfaceStage.OreBeacons;
            Assert.AreEqual(8, beacons.Count);
            CollectionAssert.IsEmpty(beacons.Where(beacon => beacon.Label.Contains(" m SW")).Select(beacon => beacon.Label), "the lists add the way from the rig, and the way from the ship beside it is a riddle");
            CollectionAssert.Contains(_coord.SurfaceStage.GetComponentsInChildren<TMPro.TextMeshPro>(true).Select(tag => tag.text), "M21 metals\nodd echo, no match");
            TacSimEcho Echo(string line) => beacons.Single(beacon => beacon.Label.StartsWith(line, StringComparison.Ordinal)).Echo;
            var (odd, faint, heavy, strong) = (Echo("M21 metals: odd echo, no match"), Echo("M36 metals: faint metallic echo, deep"), Echo("M37 metals: faint heavy echo, deep"), Echo("N195 metals: strong metallic echo, shallow"));
            CollectionAssert.AreEqual(new[] { "Odd", "Faint", "Faint", "Strong" }, new[] { odd.Word, faint.Word, heavy.Word, strong.Word });
            CollectionAssert.AllItemsAreUnique(new[] { odd.Color, faint.Color, heavy.Color });
            Assert.AreEqual(strong.Color, faint.Color, "the kind of ground");
            Assert.IsTrue(_coord.SurfaceStage.TryFindBestOreBeacon(out var best, out _, out _));
            Assert.IsTrue(best.Echo.IsOdd);
            Color Glyph(char glyph) => TacSimTerrainDecoder.ColorForTerrain(TerrainCellClass.Regolith, "ceres", 0f, glyph);
            CollectionAssert.AllItemsAreUnique(new[] { Glyph('*'), Glyph('!'), Glyph(';'), Glyph(',') });
        }

        [Test]
        public void AHoleThatIsDrilledComesAfterEveryEchoThatIsNot()
        {
            OnTheGround();
            // The mark is the nearest to the rig. The words go by the way from the ship, which this view of the whole site gives.
            (string Mark, string Words) Best(params string[] drilled)
            {
                var map = Echoes();
                foreach (string target in drilled) Reading(map, target)["hint"]["drilled_t"] = JsonNode.FromLong(5);
                Maps(map);
                Assert.IsTrue(_coord.SurfaceStage.TryFindBestOreBeacon(out var best, out _, out _));
                string words = Ground.SurfaceReadingPortfolioSnapshot;
                return (best.Label.Split(' ')[0], words.Substring(words.IndexOf("Top: ", StringComparison.Ordinal) + 5).Split(' ')[0]);
            }
            // The strong echo of N241 is drilled in the frame.
            Assert.AreEqual(("M21", "M21"), Best());
            Assert.AreEqual(("N195", "N195"), Best("M21"));
            Assert.AreEqual(("N226", "M6"), Best("M21", "N195"));

            // The ore of a quest comes first, and there too the hole that is not drilled.
            _coord.Hud.QuestJournal.ApplyQuestsPanel(TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, 0));
            string family = _coord.SurfaceStage.QuestTargetFamily;
            var quest = Echoes();
            foreach (var row in quest["site"]["readings"].AsArray()) row["family"] = JsonNode.FromString(row.Str("target") is "N241" or "M224" ? family : "volatiles");
            Reading(quest, "N241")["m"] = JsonNode.FromLong(0);
            Maps(quest);
            Assert.IsTrue(_coord.SurfaceStage.TryFindBestOreBeacon(out var target, out _, out _));
            Assert.IsTrue(target.IsQuestTarget);
            StringAssert.StartsWith("M224", target.Label, "N241 is nearer, and it is drilled");
        }

        [Test]
        public void EveryFindAndEveryTreasureOfTheGroundIsMarkedInTheReferenceData()
        {
            var lode = RecordedPortServer.InRepository("crates/tacsim/content/surface/lode_ahuna.json");
            var goods = TacSimReference.At("goods").AsObject();
            CollectionAssert.AreEquivalent(lode["finds"].AsArray().Select(find => find.Str("id")), goods.Keys.Where(TacSimReference.IsFind));
            CollectionAssert.AreEquivalent(lode["groups"].AsObject().Values.Select(group => group.AsArray().Last().AsString()), goods.Where(good => good.Value.Bool("prize")).Select(good => good.Key));
            Assert.IsFalse(TacSimReference.IsFind("unheard_of_ore"));
        }

        [Test]
        public void ThePlanSaysThatItDigsPlainOre_AndKeepsOffTheOddEcho()
        {
            OnTheGround();
            Maps(Echoes());
            Assert.AreEqual("PLAN (PLAIN ORE)", Ground.SurfaceAutoPlanLabelSnapshot);
            _sent.Clear();
            Ground.TriggerSurfaceAutoPlanForTests();
            CollectionAssert.AreEqual(new[] { "+tv/1 plan M6,M37,M36,N195 family=metals go" }, _sent);
        }

        [Test]
        public void AFindIsToldOnce_AndNotWhenItWasThereAtTheLogin()
        {
            OnTheGround();
            var callouts = _coord.Hud.FloatingCallouts;
            Told("null", Find("565-6", "SEALED CRATE"));
            Maps(Echoes());
            Assert.AreNotEqual("SEALED CRATE", callouts.ActiveMilestoneBannerText, "it was there before");
            StringAssert.Contains("SEALED CRATE", Ground.SurfaceReadingsTextForTests);
            StringAssert.Contains("The address says only: YOU WILL KNOW.", Ground.SurfaceReadingsTextForTests);

            Told("null", "null");
            StringAssert.DoesNotContain("The address says only: YOU WILL KNOW.", Ground.SurfaceReadingsTextForTests);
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
        public void AMineralThatTheServerMarksAsAPrizeIsTold_WhenThereIsMoreOfIt()
        {
            OnTheGround();
            var callouts = _coord.Hud.FloatingCallouts;
            void Holds(int silver, bool isPrize = true)
            {
                var map = Echoes();
                var rig = map["site"]["rigs"][0];
                rig["find"] = JsonNode.Null;
                rig["contents"] = JsonNode.Parse($@"[{{ ""good"": ""sky_silver_ore"", ""label"": ""sky silver"", ""unit"": ""case"", ""qty"": {silver}, ""worth_cr"": {silver * 200}, ""prize"": {(isPrize ? "true" : "false")}, ""is_find"": false }}]");
                Maps(map);
            }
            Holds(1);
            Assert.IsFalse(callouts.ActiveMilestoneBannerText.Contains("SILVER"), "it was there before");
            Holds(3);
            Assert.AreEqual("3 CASES SKY SILVER", callouts.ActiveMilestoneBannerText);
            callouts.ShowMilestoneBanner("SOMETHING ELSE", Color.white);
            Holds(3);
            Holds(4, isPrize: false);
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
        public void AFindIsNotSoldWithTheRestOfTheHold_AndHasASellOfItsOwn()
        {
            OpenFullHold();
            Loads(86, Case("flight_recorder", "flight recorder", 1, 7, 200_000), Case("survey_rover", "lost survey rover", 1, 9, 30_000), Case("star_iron_ore", "star iron", 10, 8, 1_000), Ore(10));
            Follow();
            _sent.Clear();
            RowButton("VendorHold_survey_rover", "SELL ALL (+300cr)").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/sell 9=all" }, _sent);
            Assert.IsTrue(Trade.TryEvaluateExchangeHoldLiquidation(out var sale));
            CollectionAssert.AreEquivalent(new[] { "star_iron_ore", "metal_ore" }, sale.Offers.Select(offer => offer.Bid.GoodCode));
            Assert.AreEqual((2, 10 * 1_000L + 10 * 7_000L), (sale.TotalLotCount, sale.TotalGrossMinor));
            Loads(86, Case("flight_recorder", "flight recorder", 1, 7, 200_000));
            Assert.IsFalse(Trade.TryEvaluateExchangeHoldLiquidation(out _));
        }
    }
}
#endif
