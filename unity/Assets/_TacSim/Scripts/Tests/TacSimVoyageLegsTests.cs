using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The legs of a passage (doc 53 unit CL.53): their times, which `voyage_legs_words.json` holds to those of the web and the
    /// terminal, and how they show on the Sailing tab. The twins are `voyageLegs.test.ts` and `VoyageLegs.test.ts`.
    /// </summary>
    [TestFixture]
    public sealed class TacSimVoyageLegsTests
    {
        /// <summary>The other clients count in hours, minutes and seconds, and this one in the words of its own pages. They have to mean the same time.</summary>
        private static string InOwnWords(string says)
        {
            var left = Regex.Match(says, @"^arrives in (?:(\d+):)?(\d+):(\d+)$");
            if (!left.Success) return says == "whether she has passed it is unknown" ? "arrival time unknown" : says;
            int hours = left.Groups[1].Success ? int.Parse(left.Groups[1].Value) : 0, minutes = int.Parse(left.Groups[2].Value);
            return hours > 0 ? $"arrives in {hours} h {minutes:00} min" : $"arrives in {minutes} min";
        }

        [Test]
        public void TheLegs_HaveTheTimesOfTheOtherClients()
        {
            var cases = RecordedPortServer.Sample("../voyage_legs_words.json")["cases"].AsArray();
            Assert.Greater(cases.Count, 12);
            int legs = 0;
            foreach (var of in cases)
            {
                var view = HullsFeed.Sampled(of.Str("sample"), of.ContainsKey("set") ? of["set"] : null, of.ContainsKey("drop") ? of["drop"] : null);
                var wanted = of["words"].AsArray().ConvertAll(text => text.AsString()).Where(line => line.StartsWith("Leg ")).Select(line => line.Split(new[] { ": " }, 2, System.StringSplitOptions.None))
                    .Select(leg => (leg[0].Replace(" to unknown", " to an unknown place"), InOwnWords(leg[1]))).ToList();
                var ships = (TacSimBayDesk.ListOf(view.Data) ?? new List<JsonNode>()).Select(hull => TacSimPassageNow.Of(hull, view.Frame, of.Long("passed"))).ToList();
                CollectionAssert.AreEqual(wanted, ships.SelectMany(on => on.Legs.Select((_, leg) => (on.LegName(leg), on.LegSays(leg)))), of.Str("name"));
                string stopped = of["words"].AsArray().ConvertAll(text => text.AsString()).Find(line => line.StartsWith("! "));
                Assert.AreEqual(stopped?.Replace("! Her passage stopped: ", string.Empty), ships.Select(on => on.StoppedText).FirstOrDefault(why => why != null), of.Str("name"));
                Assert.AreEqual(of["again"].IsNull ? (double?)null : of.Long("again"), TacSimVoyageLegs.NextIn(view.Data, view.Frame), of.Str("name"));
                legs += wanted.Count;
            }
            Assert.Greater(legs, 12);
        }

        /// <summary>A clearance that is out has its own plan, and the hours count from when the berth lets go.</summary>
        [Test]
        public void AShipThatIsCleared_HasItsPlan()
        {
            var view = HullsFeed.Sampled("port_fleet");
            var hull = view.Data["rows"].AsArray().Find(row => row.Bool("is_commanded"));
            var pending = TacSimPassagePending.Of(hull, view.Frame);
            var plan = hull["voyage"]["pending"]["plan"];
            Assert.AreEqual(("Ceres Freeport", (long?)plan.Long("total_ic_secs"), (long?)0L, (int?)1, (int?)1000, (long?)plan.Long("depart_ic")),
                (pending.ToName, pending.TotalIcSecs, pending.CoastIcSecs, pending.Legs, pending.ThrottlePermille, pending.DepartIc));
            double whole = plan.Long("total_ic_secs") / 24.0;
            Assert.AreEqual(whole, pending.SecondsLeft.Value, 0.01, "it leaves now");

            hull["voyage"]["pending"]["plan"]["depart_ic"] = JsonNode.FromLong(view.Frame.Long("now_ic") + 2_400L);
            Assert.AreEqual(whole + 100.0, TacSimPassagePending.Of(hull, view.Frame).SecondsLeft.Value, 0.01);
            Assert.AreEqual(whole + 40.0, TacSimPassagePending.Of(hull, view.Frame, passed: 60.0).SecondsLeft.Value, 0.01);
            Assert.AreEqual(whole, TacSimPassagePending.Of(hull, view.Frame, passed: 600.0).SecondsLeft.Value, 0.01, "nobody knows that it has left before the next answer");

            // What the server leaves out is unknown, and no 0.
            hull["voyage"]["pending"]["plan"] = JsonNode.Null;
            var bare = TacSimPassagePending.Of(hull, view.Frame);
            Assert.AreEqual(((long?)null, (long?)null, (int?)null, (double?)null), (bare.TotalIcSecs, bare.CoastIcSecs, bare.Legs, bare.SecondsLeft));
            hull["voyage"]["pending"] = JsonNode.Null;
            Assert.IsNull(TacSimPassagePending.Of(hull, view.Frame));
        }
    }

    public sealed partial class TacSimPortFeedTests
    {
        /// <summary>The ship is one that the player does not command. The one that they do has its flight on the page Departure.</summary>
        private const string Other = @"""/hulls/rows/0/is_commanded"": false";

        private void Sails(long realSecondsLeft)
        {
            long now = Sample("port_fleet_under_way.json")["now_ic"].AsStrictLong();
            Files("port_fleet_under_way", $@"{{ {Other}, ""/hulls/rows/0/voyage/legs/0/due_ic"": {now + realSecondsLeft * 24} }}");
        }

        [Test]
        public void ThePassage_ShowsEachLegWithItsRealTime_AndSendsNoCommand()
        {
            var sample = Sample("port_fleet_under_way.json");
            Files("port_fleet_under_way", $"{{ {Other} }}");
            OpenTrade(TacSimSailingPage.Plan);
            var ship = sample["hulls"]["rows"][0];
            var leg = ship["voyage"]["legs"][0];
            long left = (leg.Long("due_ic") - sample.Long("now_ic")) / 24 / 60;
            StringAssert.StartsWith($"{ship.Str("hull_name")} | Leg 1 to {leg.Str("to_name")}: arrives in {left / 60} h {left % 60:00} min", _coord.Hud.RowOf($"ship{ship.Str("hull_id")}"));
            StringAssert.Contains("Your other ships", PlanPageWords);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void ThePassage_SaysWhyAShipStopped_AndIsNotThereAtABerth()
        {
            Files("port_fleet_stopped", $"{{ {Other} }}");
            OpenTrade(TacSimSailingPage.Plan);
            StringAssert.Contains("The passage stopped: " + Sample("port_fleet_stopped.json")["hulls"]["rows"][0]["voyage"].Str("stopped_text"), _coord.Hud.PlanWords());
            Files("port_fleet");
            _coord.Hud.AskAgainFor(TacSimSailingPage.Plan);
            _server.Pass(AnsweredMs);
            StringAssert.DoesNotContain("Your other ships", PlanPageWords);
        }

        [Test]
        public void ThePassage_CountsDown_AndLeavesALimitThatIsBeingTyped()
        {
            Sails(220);
            OpenTrade(TacSimSailingPage.Plan);
            var draft = _coord.Hud.PlanDraft;
            draft.Add("Metals", new[] { "+ship/order buy metals 20 max=210 short=hold" });
            UnityEngine.UI.InputField Box() => ((TacSimKitFieldPart)_coord.Hud.PlanPage.List.Table.PartOf("new0")).Input;
            var box = Box();
            box.ActivateInputField();
            box.text = "12";
            Time.unscaledTime += 50f;
            Follow();
            StringAssert.Contains("arrives in 2 min", PlanPageWords);
            Assert.AreEqual(("12", box), (box.text, Box()), "the same field goes on");
            Assert.AreEqual("12", draft.Orders[0].Limit);
        }

        [Test]
        public void ThePassage_CountsDown_AndIsReadOnceMoreWhenItsTimeHasPassed()
        {
            Sails(100);
            OpenTrade(TacSimSailingPage.Plan);
            StringAssert.Contains("arrives in 1 min", PlanPageWords);
            Time.unscaledTime += 50f;
            Follow();
            StringAssert.Contains("arrives in 1 min", PlanPageWords);
            Time.unscaledTime += 55f;
            Follow();
            StringAssert.Contains("due now", PlanPageWords);
            CollectionAssert.IsEmpty(_server.Asked);
            // The answer says the same of her: something may hold her, and her time is over by it.
            Sails(-1);
            Time.unscaledTime += 60f;
            Follow();
            CollectionAssert.AreEqual(new[] { Hulls }, _server.Asked);
            Time.unscaledTime += 300f;
            Follow();
            StringAssert.Contains("due now", PlanPageWords);
            CollectionAssert.AreEqual(new[] { Hulls }, _server.Asked);
            CollectionAssert.IsEmpty(_sent);
        }
    }
}
