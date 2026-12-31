using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The Co-op's yard (doc 53 unit CL.35b): its words, which `refit_desk_words.json` holds to those of the web, and what a press
    /// does in the trade window. The twins are `refitDesk.test.ts` and `TacsimRefitDesk.test.ts`.
    /// </summary>
    [TestFixture]
    public sealed class TacSimRefitDeskTests
    {
        [Test]
        public void TheYard_SaysTheSameAsTheWeb()
        {
            foreach (var of in RecordedPortServer.Sample("../refit_desk_words.json")["cases"].AsArray())
            {
                var frame = of["sample"].IsNull ? of["frame"] : RecordedPortServer.Sample(of.Str("sample"));
                var group = TacSimRefitDesk.Of(frame["hulls"], frame);
                var words = new List<string> { $"== {group.Title}" };
                words.AddRange(group.Lines.SelectMany(line => TacSimBayDeskTests.WordsOf(line.Text, line.Act)));
                CollectionAssert.AreEqual(of["words"].AsArray().ConvertAll(text => Filled(text.AsString(), frame)), words, of.Str("name"));
            }
        }

        /// <summary>The words of a case, with what the sample has of the ship in the places for it.</summary>
        private static string Filled(string words, JsonNode frame) => Regex.Replace(words, @"\{(\w+)\}", place =>
        {
            var ship = frame["hulls"]["rows"].AsArray().Find(row => row.Bool("is_commanded", false));
            return place.Groups[1].Value switch
            {
                "name" => ship.Str("hull_name"),
                "id" => ship.Str("hull_id"),
                "class" => ship.Str("class"),
                _ => ship["refit"][0].Str("refit_blocked_text"),
            };
        });
    }

    public sealed partial class TacSimPortFeedTests
    {
        private const string RefitProspector = "+coop/refit prospector";

        private void OpenYard()
        {
            OpenTrade(TradeTerminalTab.Industry);
            Follow();
            Press("Co-op Yard");
            Follow();
            Follow();
            _server.Asked.Clear();
        }

        [Test]
        public void TheYard_ShowsWhyItDoesNotTakeHer_AndSendsNothing()
        {
            OpenYard();
            StringAssert.Contains(FleetShip["refit"][0].Str("refit_blocked_text"), Desk.YardTextForTests);
            Assert.IsFalse(Desk.YardActForTests(RefitProspector).interactable);
            Assert.IsFalse(Desk.YardActForTests("+coop/refit standard").interactable);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheYard_RefitsOnTheSecondPress_WhichSaysWhatItDoes_AndGoesOutOnce()
        {
            FleetShip["refit"][0]["can_refit"] = JsonNode.FromBool(true);
            FleetShip["refit"][0]["refit_blocked_text"] = JsonNode.Null;
            OpenYard();
            void PressRefit() => Desk.YardActForTests(RefitProspector).onClick.Invoke();
            PressRefit();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"Confirm: Refit the {FleetShip.Str("hull_name")} as a Dray-P. The yard takes no money and no time for it", Desk.YardTextForTests);
            PressRefit();
            PressRefit();
            CollectionAssert.AreEqual(new[] { RefitProspector }, _sent);
            Assert.IsFalse(Desk.YardActForTests(RefitProspector).interactable, "until the ship was read again");
            Follow();
            CollectionAssert.AreEqual(new[] { HullsAsk }, _server.Asked.Where(ask => ask.StartsWith("port.fleet")));

            // The answer shows no refit, so the game refused it. The player can try again.
            Assert.IsTrue(Desk.YardActForTests(RefitProspector).interactable);
            PressRefit();
            PressRefit();
            CollectionAssert.AreEqual(new[] { RefitProspector, RefitProspector }, _sent);
        }

        [Test]
        public void TheWindowOfTheCoop_LeadsToTheYard_AndSendsNothing()
        {
            OpenClient();
            _coord.DispatchCommandForTests("ui:open_coop_enrol");
            Assert.IsTrue(_coord.Hud.CoopPanel.IsOpen);
            Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;
            Assert.IsTrue(_coord.Hud.CoopPanel.Press("Show the Co-op yard"));
            Assert.IsFalse(_coord.Hud.CoopPanel.IsOpen);
            Follow();
            Follow();
            StringAssert.Contains("[CO-OP YARD]", Desk.YardTextForTests);
            StringAssert.Contains(FleetShip["refit"][0].Str("refit_blocked_text"), Desk.YardTextForTests);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheYard_AsksForHerAgain_WhenHerHoldTheBayOrHerRigsHaveChanged()
        {
            OpenYard();
            foreach (string section in new[] { "port.trade/ship", "port.industry/bay", "port.operations/rigs" })
            {
                _server.Asked.Clear();
                _server.Change(section);
                for (int i = 0; i < 3; i++) Follow();
                CollectionAssert.AreEqual(new[] { HullsAsk }, _server.Asked.Where(ask => ask.StartsWith("port.fleet")), section);
            }
        }
    }
}
