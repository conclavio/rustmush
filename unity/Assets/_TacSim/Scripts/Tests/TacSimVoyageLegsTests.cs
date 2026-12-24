using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The legs of a passage (doc 53 unit CL.53): their words, which `voyage_legs_words.json` holds to those of the web and the
    /// terminal, and how they show on the Sailing tab. The twins are `voyageLegs.test.ts` and `VoyageLegs.test.ts`.
    /// </summary>
    [TestFixture]
    public sealed class TacSimVoyageLegsTests
    {
        [Test]
        public void TheLegs_SayTheSameAsTheOtherClients()
        {
            var cases = RecordedPortServer.Sample("../voyage_legs_words.json")["cases"].AsArray();
            Assert.Greater(cases.Count, 12);
            foreach (var of in cases)
            {
                var view = HullsFeed.Sampled(of.Str("sample"), of.ContainsKey("set") ? of["set"] : null, of.ContainsKey("drop") ? of["drop"] : null);
                var words = TacSimVoyageLegs.Of(view.Data, view.Frame, of.Long("passed"))
                    .SelectMany(group => group.Lines.Select(line => line.Warn ? $"! {line.Text}" : line.Text).Prepend($"== {group.Title}"));
                CollectionAssert.AreEqual(of["words"].AsArray().ConvertAll(text => text.AsString()), words, of.Str("name"));
                Assert.AreEqual(of["again"].IsNull ? (double?)null : of.Long("again"), TacSimVoyageLegs.NextIn(view.Data, view.Frame), of.Str("name"));
            }
        }
    }

    public sealed partial class TacSimPortFeedTests
    {
        private void Sails(long realSecondsLeft)
        {
            long now = Sample("port_fleet_under_way.json")["now_ic"].AsStrictLong();
            Files("port_fleet_under_way", $@"{{ ""/hulls/rows/0/voyage/legs/0/due_ic"": {now + realSecondsLeft * 24} }}");
        }

        [Test]
        public void ThePassage_ShowsEachLegWithItsRealTime_AndSendsNoCommand()
        {
            var sample = Sample("port_fleet_under_way.json");
            Files("port_fleet_under_way");
            OpenTrade(TradeTerminalTab.Sailing);
            var ship = sample["hulls"]["rows"][0];
            var leg = ship["voyage"]["legs"][0];
            StringAssert.Contains($"The passage of the {ship.Str("hull_name")} ({ship.Str("hull_id")})", PlanRows.Shown);
            string left = TacSimTradeAndShipState.FormatRealCountdown((leg.Long("due_ic") - sample.Long("now_ic")) / 24);
            StringAssert.Contains($"Leg 1 to {leg.Str("to_name")}: arrives in {left}", PlanRows.Shown);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void ThePassage_SaysWhyAShipStopped_AndIsNotThereAtABerth()
        {
            Files("port_fleet_stopped");
            OpenTrade(TradeTerminalTab.Sailing);
            StringAssert.Contains(Sample("port_fleet_stopped.json")["hulls"]["rows"][0]["voyage"].Str("stopped_text"), PlanRows.Shown);
            Files("port_fleet");
            PressPlan("Refresh");
            _server.Pass(AnsweredMs);
            StringAssert.DoesNotContain("The passage of", PlanRows.Shown);
        }

        [Test]
        public void ThePassage_CountsDown_AndLeavesALimitThatIsBeingTyped()
        {
            Sails(100);
            OpenTrade(TradeTerminalTab.Sailing);
            var draft = _coord.Hud.PlanDraft;
            draft.Start("Metals", new[] { "+ship/order buy metals 20 max=210 short=hold" });
            Time.unscaledTime += TacSimPlanDraft.AnswerSecs;
            Follow();
            var box = PlanRows.Boxes.Single();
            box.ActivateInputField();
            box.text = "12";
            Time.unscaledTime += 50f;
            Follow();
            StringAssert.Contains("arrives in 00:50", PlanRows.Shown);
            Assert.AreEqual("12", box.text);
            box.DeactivateInputField();
            box.onEndEdit.Invoke("12");
            Assert.AreEqual(("12", "12"), (draft.Orders[0].Limit, PlanRows.Boxes.Single().text));
        }

        [Test]
        public void ThePassage_CountsDown_AndIsReadOnceMoreWhenItsTimeHasPassed()
        {
            Sails(100);
            OpenTrade(TradeTerminalTab.Sailing);
            StringAssert.Contains("arrives in 01:40", PlanRows.Shown);
            Time.unscaledTime += 50f;
            Follow();
            StringAssert.Contains("arrives in 00:50", PlanRows.Shown);
            Time.unscaledTime += 55f;
            Follow();
            StringAssert.Contains("due now", PlanRows.Shown);
            CollectionAssert.IsEmpty(_server.Asked);
            // The answer says the same of her: something may hold her, and her time is over by it.
            Sails(-1);
            Time.unscaledTime += 60f;
            Follow();
            CollectionAssert.AreEqual(new[] { Hulls }, _server.Asked);
            Time.unscaledTime += 300f;
            Follow();
            StringAssert.Contains("due now", PlanRows.Shown);
            CollectionAssert.AreEqual(new[] { Hulls }, _server.Asked);
            CollectionAssert.IsEmpty(_sent);
        }
    }
}
