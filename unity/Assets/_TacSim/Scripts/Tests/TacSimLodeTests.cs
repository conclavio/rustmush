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
        private static JsonNode Echoes() => ScreenStage.AroundTheRig("site/site_map_echoes.json");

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
        }

        private void Told(string ask, string find)
        {
            _server.Panel("tv.status", "keyframe", JsonNode.Parse($@"{{ ""rig"": {{ ""tv"": 4111, ""slot"": 1, ""hull"": 411, ""state"": ""out"", ""doing"": null, ""plan"": null, ""ask"": {ask}, ""find"": {find} }} }}"));
            _server.Client.PumpMainThread();
        }

        private static string Find(string id, string title) => $@"{{ ""id"": ""{id}"", ""good"": ""star_window"", ""title"": ""{title}"", ""lines"": [""It is a church.""] }}";

        /// <summary>A quest that asks for a scan and a sounding alone needs no ore.</summary>
        [Test]
        public void AQuestWithoutAMiningStep_NamesNoOre()
        {
            OnTheGround();
            var panel = TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, 0);
            foreach (var quest in panel.Active) quest.Checkpoints.RemoveAll(step => step.Title.StartsWith("Mine at least"));
            _coord.Hud.QuestJournal.ApplyQuestsPanel(panel);
            Assert.IsTrue(_coord.Hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var status) && !status.HasMineStep, "the quest of this test has a mining step");
            Assert.IsEmpty(_coord.Hud.Ground.NeedsOre, "so no card says that a hole or a run brings the wrong one");
        }

        /// <summary>An odd echo and a faint one stand on the ground with their words and look the same there: nothing says which one is better.</summary>
        [Test]
        public void WhatWasRead_HasOneLookOnTheGround()
        {
            OnTheGround();
            Maps(Echoes());
            CollectionAssert.Contains(_coord.SurfaceStage.GetComponentsInChildren<TMPro.TextMeshPro>(true).Select(tag => tag.text), "M21 odd, no match");
            Color Glyph(char glyph) => TacSimTerrainDecoder.ColorForTerrain(TerrainCellClass.Regolith, "ceres", 0f, glyph);
            Assert.AreEqual(1, "321*!;".Select(Glyph).Distinct().Count());
            CollectionAssert.AllItemsAreUnique(new[] { Glyph('3'), Glyph('V'), Glyph('#'), Glyph(',') });
            foreach (char glyph in "3V#") Assert.Less(Glyph(glyph).r - Glyph(glyph).b, 0.05f, $"{glyph} reads as amber, which is the quest alone");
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
        public void AFindIsToldOnce_AndNotWhenItWasThereAtTheLogin()
        {
            OnTheGround();
            var callouts = _coord.Hud.FloatingCallouts;
            Told("null", Find("565-6", "SEALED CRATE"));
            Maps(Echoes());
            Assert.AreNotEqual("SEALED CRATE", callouts.ActiveMilestoneBannerText, "it was there before");

            Told("null", "null");
            Told("null", Find("4111-60", "STAR WINDOW"));
            Assert.AreEqual("STAR WINDOW", callouts.ActiveMilestoneBannerText);
            Assert.AreEqual("market_chime", _coord.Audio.LastPlayedSfxKindForTests);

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
            foreach (var page in TacSimDossier.Pages)
            {
                _coord.Hud.OpenDossier(page);
                Frames(2);
            }
            _coord.Hud.OpsDirectory.SetOpen(true);
            _coord.Hud.OpsDirectory.RefreshModalContents();
            Frames(2);
        }

        [Test]
        public void AFindIsNotSoldWithTheRestOfTheHold_AndHasASellOfItsOwn()
        {
            OpenFullHold();
            Loads(86, Case("flight_recorder", "flight recorder", 1, 7, 200_000), Case("survey_rover", "lost survey rover", 1, 9, 30_000), Case("star_iron_ore", "star iron", 10, 8, 1_000), Ore(10));
            Follow();
            _sent.Clear();
            StringAssert.Contains("a find is sold by itself", InHold("survey_rover"));
            Sells("survey_rover", "Sell 1");
            CollectionAssert.AreEqual(new[] { "+market/sell 9=1" }, _sent);
            CollectionAssert.AreEqual(new[] { "star_iron_ore", "metal_ore" }, TacSimHoldSales.Of(Trade, null).Where(row => row.InSellAll).Select(row => row.Good));
            Loads(86, Case("flight_recorder", "flight recorder", 1, 7, 200_000));
            CollectionAssert.IsEmpty(TacSimHoldSales.Of(Trade, null).Where(row => row.InSellAll));
        }
    }
}
#endif
