using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>What a port or a mining site is, and why a pilot goes there: on the sailing desk and on both charts.</summary>
    public sealed class TacSimPlaceAboutTests
    {
        private static readonly string[] FromCeres = { "ahuna", "commons", "juling", "kerwan", "luna", "occator", "rheasilvia", "stickney", "urvara" };
        private GameObject _root;
        private TacSimHudController _hud;
        private TacSimTradeAndShipState _trade;
        private JsonNode _places;

        [SetUp]
        public void SetUp()
        {
            _places = RecordedPortServer.InRepository("web/src/lib/fixtures/places.json");
            _root = new GameObject("PlaceAboutRoot");
            _hud = _root.AddComponent<TacSimHudController>();
            _hud.BuildHud();
            _trade = new TacSimTradeAndShipState();
            _hud.BindTradeState(_trade);
            _trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""ceres"", ""ship"": { ""hull_id"": ""#77"", ""docked"": true, ""port"": ""ceres"" } }"));
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private RectTransform Named(string name) => _hud.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == name);

        private List<Button> Chips() => Named("CorridorPortButtons").GetComponentsInChildren<Button>(true).Where(chip => chip.gameObject.activeSelf).ToList();

        private static string Words(Component of) => of.GetComponentInChildren<Text>(true).text;

        private void OpenDesk(params string[] ports)
        {
            PassageFeed.ClearsOnlyFor(ports);
            _hud.OpenTradeAndSailingModal("SAILING PLAN", openSailingTab: true);
        }

        /// <summary>The player has read down to the end of a text, and then picks another place.</summary>
        private void PickedAfterScrolling(string shown, System.Action pick)
        {
            var text = _hud.GetComponentsInChildren<Text>(true).Single(it => it.text == shown).rectTransform;
            text.anchoredPosition = new Vector2(0f, 90f);
            pick();
            Assert.AreEqual(Vector2.zero, text.anchoredPosition, "the text of the new place shows from its first line");
        }

        private static void InOrder(string text, params string[] words)
        {
            int at = -1;
            foreach (string word in words)
            {
                int next = text.IndexOf(word, at + 1, System.StringComparison.Ordinal);
                Assert.Greater(next, at, $"\"{word}\" is not where it belongs in:\n{text}");
                at = next;
            }
        }

        [Test]
        public void ARowWithoutTheWholeText_HasNone()
        {
            foreach (string row in new[] { "{}", @"{ ""about"": null }", @"{ ""about"": { ""kind"": ""A port"" } }", @"{ ""about"": ""A port"" }" })
                Assert.IsNull(TacSimPlaceAbout.Of(JsonNode.Parse(row)), row);
        }

        [Test]
        public void TheSailingDesk_SaysTheKindOfEachPort_AndTheTextOfThePickedOneUnderItsFigures()
        {
            PassageFeed.Tell(_places);
            OpenDesk("luna", "stickney");
            Chips().Single(chip => Words(chip) == "Aitken Highport\nOrbital port over the Moon").onClick.Invoke();
            Assert.AreEqual("luna", _trade.SelectedDestinationPort);
            // The arrivals are what the captain chooses from, so they stand over all that is only to read.
            StringAssert.StartsWith("<size=12>* Soonest: ", _hud.SailingOutputSnapshot);
            InOrder(_hud.SailingOutputSnapshot, "* Soonest: ", TacSimQuestJournal.DepartureMarkup(_trade, "luna"), _places["luna"].Str("about"), _places["luna"].Str("why"));
            StringAssert.Contains(TacSimQuestJournal.DepartureMarkup(_trade, "luna"), _hud.SailingOutputSnapshot);
            // This sample has no text of Stickney, as for a port that a builder adds.
            PickedAfterScrolling(_hud.SailingOutputSnapshot, Chips().Single(chip => Words(chip) == "Stickney Yards").onClick.Invoke);
            InOrder(_hud.SailingOutputSnapshot, "* Soonest: ", TacSimQuestJournal.DepartureMarkup(_trade, "stickney"));
        }

        [TestCase(true, false, 2)]
        [TestCase(true, true, 2)]
        [TestCase(false, false, 1)]
        [TestCase(false, true, 1)]
        public void TheRowsOfTheDeskLieUnderThePorts(bool told, bool quest, int rows)
        {
            if (told) PassageFeed.Tell(_places);
            if (quest)
                _hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{ ""active"": [{
                    ""key"": ""deliver"", ""title"": ""Deliver Metals"",
                    ""checkpoints"": [{ ""id"": ""sail_stickney"", ""title"": ""Go to Stickney Yards (+ship/plan stickney)"", ""checked"": false }] }] }")));
            OpenDesk(FromCeres);
            _hud.RefreshTradeTerminal();
            Assert.AreEqual(quest, _hud.IsSailingQuestBannerVisible);

            var chips = Chips();
            Assert.AreEqual(FromCeres.Length, chips.Count);
            var strip = Named("CorridorPortBar");
            // The strip leaves 152 of the body to its label.
            float Width = _hud.Terminal.BodyWidth - 152f;
            float height = strip.offsetMax.y - strip.offsetMin.y - 8f;
            var places = chips.Select(chip => chip.GetComponent<RectTransform>())
                .Select(at => Rect.MinMaxRect(at.anchorMin.x * Width + at.offsetMin.x, at.offsetMin.y, at.anchorMax.x * Width + at.offsetMax.x, at.offsetMax.y)).ToList();
            Assert.AreEqual(rows, places.Select(at => at.yMax).Distinct().Count());
            foreach (var at in places)
            {
                Assert.IsTrue(at.xMin >= -0.01f && at.xMax <= Width + 0.01f && at.yMax <= 0f && at.yMin >= -height, $"{at} is outside the strip");
                Assert.GreaterOrEqual(at.width, told ? 160f : 90f);
                Assert.AreEqual(1, places.Count(other => other.Overlaps(at)), "it lies over another port");
            }

            var below = new[] { "CorridorPortBar", "SailingQuestBanner", "OrderRow1", "OrderRow2", "OrderRow3", "OrderLegPreviewStrip" }
                .Where(name => quest || name != "SailingQuestBanner").Select(Named).ToList();
            for (int i = 1; i < below.Count; i++) Assert.LessOrEqual(below[i].offsetMax.y, below[i - 1].offsetMin.y, below[i].name);
            Assert.IsTrue(_hud.IsSailingLegPreviewVisible);
            var output = Named("SailingOutputViewport");
            Assert.LessOrEqual(output.offsetMax.y, below.Last().offsetMin.y);
            if (!told) Assert.AreEqual(quest ? -250f : -218f, output.offsetMax.y, "an older server has the desk as it was");
            var answers = Named("SailingTextScrollViewport");
            float Room() => _hud.Terminal.BodyHeight + output.offsetMax.y + answers.offsetMax.y;
            Assert.GreaterOrEqual(Room(), 80f, "some lines of the answers show");
            Assert.Greater(answers.GetComponent<ScrollRect>().scrollSensitivity, 20f, "the wheel moves it as it moves the other texts");

            // The text of Aitken takes three lines of 14, and the departure with its reason up to two of 16.
            chips.Single(chip => Words(chip).Contains("Aitken")).onClick.Invoke();
            Assert.GreaterOrEqual(Room(), told ? 3f * 14f + 2f * 16f + 16f : 80f, "the departure shows under the text of the port");
            Assert.GreaterOrEqual(-Named("SailingOrdersCardsPanel").offsetMin.y, 55f, "a row of the plan shows with its buttons");
        }

        [Test]
        public void TheGroundSurvey_OpensTheDetailsOfASiteWithWhatItIs()
        {
            var frame = RecordedPortServer.InRepository("web/src/lib/fixtures/site/body_ground.json");
            foreach (var site in frame["ground"]["sites"].AsArray()) site["about"] = _places[site.Str("venue")];
            var chart = _hud.GroundChart;
            chart.ApplyGroundFrame(frame);
            chart.SelectSite("ahuna");
            InOrder(chart.DossierTextSnapshot, "Ahuna Flank", _places["ahuna"].Str("kind"), _places["ahuna"].Str("about"), _places["ahuna"].Str("why"), "COORDS", "TENURE");
            PickedAfterScrolling(chart.DossierTextSnapshot, () => chart.SelectSite("juling"));
            StringAssert.StartsWith("COORDS", chart.DossierTextSnapshot.Split('\n')[1]);
        }

        [Test]
        public void TheSolarChart_OpensTheDetailsOfAPortWithWhatItIs()
        {
            var frame = RecordedPortServer.InRepository("web/src/lib/fixtures/chart/sky_chart.json");
            foreach (var route in frame["chart"]["routes"].AsArray()) route["about"] = _places[route.Str("venue")];
            frame["chart"]["vantage"]["about"] = JsonNode.Parse(@"{ ""kind"": ""Belt trading port, Ceres"", ""about"": ""The great port."", ""why"": ""Buy ice."" }");
            var map = _hud.SolarMap;
            map.ApplyChartFrame(TacSimSolarChartFrame.FromJson(frame));
            map.SelectBody("luna", "luna");
            InOrder(map.DossierSnapshot, "Aitken Highport", _places["luna"].Str("kind"), _places["luna"].Str("about"), _places["luna"].Str("why"));
            string Card() => map.Places.Card.Shown;
            // It begins with the flight, and what the place is still comes before why one goes there.
            InOrder(Card(), _places["luna"].Str("kind"), "Aitken Highport", "2.81 AU", "Launch window", _places["luna"].Str("about"), _places["luna"].Str("why"));
            map.SelectBody("ceres", "kerwan");
            StringAssert.StartsWith($"{_places["kerwan"].Str("kind")}\nKerwan Floor\n", Card());
            // The body where she lies means the port that she is in.
            map.SelectBody("ceres");
            InOrder(Card(), "Belt trading port, Ceres", "Ceres Freeport", "The great port.", "Buy ice.");
            map.SelectBody("phobos");
            StringAssert.DoesNotContain("Buy ice.", map.DossierSnapshot);
            map.FocusPort("luna");
            map.SelectBody("mars");
            StringAssert.DoesNotContain("Buy ice.", map.DossierSnapshot);
            map.SelectBody("ceres");
            map.SelectOrbitalCluster("ceres_halo");
            StringAssert.StartsWith("<color=#FFDD55><b>[ORBITAL CLUSTER]", map.DossierSnapshot);
        }
    }
}
