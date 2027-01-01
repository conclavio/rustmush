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
    public sealed partial class TacSimPlaceAboutTests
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
        public void TheDeparture_SaysTheKindOfEachPort_AndTheTextOfThePickedOneInItsCard()
        {
            PassageFeed.Tell(_places);
            _hud.ShowLoginOverlay(false);
            OpenDesk("luna", "stickney");
            _hud.Departure.OpenPlaces();
            StringAssert.Contains("Aitken Highport | Orbital port over the Moon", _hud.Departure.Places.Shown);
            Named($"{TacSimDepartureView.PlacesName}_luna").GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual("luna", _trade.SelectedDestinationPort);
            string Card() => _hud.Departure.Card.Shown;
            InOrder(Card(), _places["luna"].Str("kind"), "Aitken Highport", _places["luna"].Str("about"), _places["luna"].Str("why"), "Clear and undock");
            InOrder(_hud.SailingOutputSnapshot, "Aitken Highport | Orbital port over the Moon", "Soonest | ", "Fuel ", "Provisions ", _places["luna"].Str("about"));
            // This sample has no text of Stickney, as for a port that a builder adds.
            _hud.PickTripTo("stickney");
            StringAssert.StartsWith("Stickney Yards\n", Card());
            StringAssert.DoesNotContain(_places["luna"].Str("about"), Card());
        }

        /// <summary>The desk with all the ports, and the quest of one of them.</summary>
        private void OpenDeskWithAllPorts(bool told, bool quest)
        {
            if (told) PassageFeed.Tell(_places);
            if (quest)
                _hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{ ""active"": [{
                    ""key"": ""deliver"", ""title"": ""Deliver Metals"",
                    ""checkpoints"": [{ ""id"": ""sail_stickney"", ""title"": ""Go to Stickney Yards (+ship/plan stickney)"", ""checked"": false }] }] }")));
            OpenDesk(FromCeres);
            Assert.AreEqual((quest, FromCeres.Length), (_hud.IsSailingQuestBannerVisible, _hud.SailingPorts.Count));
        }

        /// <summary>At the smallest window, and with the band of the quest over it, every part lies under the one before it and nothing goes over the edge of its pane.</summary>
        [TestCase(true, false)]
        [TestCase(true, true)]
        [TestCase(false, true)]
        public void ThePartsOfTheDepartureLieUnderEachOther(bool told, bool quest)
        {
            OpenDeskWithAllPorts(told, quest);
            _hud.PickTripTo("stickney");
            Assert.AreEqual(quest ? 563f : 617f, _hud.Sailing.Size.y);
            float Top(RectTransform part) => -part.anchoredPosition.y;
            var departure = _hud.Departure;
            var head = Named("ArrivalsHead");
            var rows = Named("ArrivalsRows");
            var route = Named(TacSimDepartureView.RouteName);
            float foot = 0f;
            foreach (var part in new[] { head, rows, route, departure.Bars[0].Root })
            {
                Assert.GreaterOrEqual(Top(part), foot, part.name);
                foot = Top(part) + part.sizeDelta.y;
            }
            Assert.AreEqual(Top(departure.Bars[0].Root), Top(departure.Bars[1].Root), "both bars stand beside each other");
            Assert.LessOrEqual(foot, departure.Left.High);
            Assert.AreEqual(_hud.Sailing.Size.y - 48f, departure.Left.Room);
            Assert.LessOrEqual(departure.Left.High, departure.Left.Room, "a port has room without a scroll");
            var card = departure.Card.Card.Root;
            Assert.AreEqual((new Vector2(666f, 0f), new Vector2(400f, _hud.Sailing.Size.y)), (new Vector2(card.offsetMin.x, Top(card)), card.sizeDelta));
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
            StringAssert.Contains("\nCeres Halo\nFlight from here ", map.DossierSnapshot);
        }
    }
}
