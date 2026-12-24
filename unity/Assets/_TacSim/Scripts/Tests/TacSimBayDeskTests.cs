using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The words of the bay desk (doc 53 unit CL.35). `bay_desk_words.json` is read by the tests of all three clients: the
    /// same row makes the same lines, the same acts and the same reasons in each. The twin of `bayDesk.test.ts`.
    /// </summary>
    [TestFixture]
    public sealed class TacSimBayDeskTests
    {
        private static List<string> Texts(JsonNode list) => list.AsArray().ConvertAll(text => text.AsString());

        /// <summary>A line and its act as the file has them.</summary>
        internal static IEnumerable<string> WordsOf(string text, TacSimBayAct act)
        {
            yield return text;
            if (act == null) yield break;
            string does = $"{act.Names} -> {act.Command}{(act.Twice ? string.Empty : " (one press)")}";
            yield return act.Gate.Interactable ? $"  {does}" : $"  off: {does}: {act.Gate.Reason}";
        }

        [Test]
        public void TheDesk_SaysTheSameAsTheOtherClients()
        {
            var cases = RecordedPortServer.Sample("../bay_desk_words.json")["cases"].AsArray();
            Assert.Greater(cases.Count, 5);
            foreach (var one in cases)
            {
                string name = one.Str("name");
                var row = one["row"].IsObject ? one["row"] : RecordedPortServer.Sample("port_industry_bay.json")["bay"]["rows"][0];
                var words = new List<string> { TacSimBayDesk.Title(row) };
                foreach (var group in TacSimBayDesk.Of(row))
                {
                    words.Add($"== {group.Title}");
                    words.AddRange(group.Lines.SelectMany(line => WordsOf(line.Text, line.Act)));
                }
                CollectionAssert.AreEqual(Texts(one["words"]), words, name);
                var together = TacSimBayDesk.OrderPicked(row, Texts(one["picked"]));
                Assert.AreEqual(one["together"].AsString(), together != null ? WordsOf(string.Empty, together).Last().Trim() : null, name);
            }
        }

        [Test]
        public void PickedJobs_AreAddedUp_OnlyWhereTheirSumIsThePrice()
        {
            JsonNode Tube(int n) => TacSimBayRows.Job($"magazine:tube.{n}", 1, @"""job"":{""kind"":""magazine"",""good"":""torpedo_lr""}");
            var row = TacSimBayRows.Row(string.Empty, TacSimBayRows.Job("unjam:cannon", 15), TacSimBayRows.Job("armor:hull", 120), Tube(1), Tube(2),
                TacSimBayRows.Job("replace:radar", 400), TacSimBayRows.Job("replace:sight", 400));
            TacSimBayAct Order(params string[] picks) => TacSimBayDesk.OrderPicked(row, picks.ToList());
            Assert.AreEqual("Order unjam cannon, armor hull for 135cr, in 1h00 IC time", Order("unjam:cannon", "armor:hull").Names);
            Assert.IsTrue(Order("unjam:cannon", "magazine:tube.1").Gate.Interactable);
            StringAssert.Contains("two of them load the same rounds", Order("magazine:tube.1", "magazine:tube.2").Gate.Reason);
            StringAssert.Contains("one part from its stores an order", Order("replace:radar", "replace:sight").Gate.Reason);
            // A job that has left the quote, or that the bay no longer takes, leaves the order too.
            var picked = new List<string> { "mend:drive", "armor:hull" };
            TacSimBayDesk.OrderPicked(row, picked);
            CollectionAssert.AreEqual(new[] { "armor:hull" }, picked);
            Assert.IsNull(Order("mend:drive"));
        }

        [Test]
        public void TheRepairBudget_PutsIntoOneOrderWhatTheBalancePaysFor_TheCheapestFirst()
        {
            const string refused = @"""can_order"":false,""order_blocked_text"":""The workshop has no radar, mark 1 in its stores.""";
            var bay = TacSimBayRows.Of(string.Empty, TacSimBayRows.Job("rebuild:hull", 400), TacSimBayRows.Job("mend:drive", 300), TacSimBayRows.Job("rearm:cannon", 250),
                TacSimBayRows.Job("replace:radar", 500, refused), TacSimBayRows.Job("mend:paint", 150));
            var plan = TacSimBayDesk.Budget(bay, 80_000);
            Assert.AreEqual("Fund 3/5 Now", plan.Label);
            Assert.AreEqual("3 of the 5 jobs of Phoenix (#77) go into one order for 700cr, the cheapest first.", plan.Note);
            Assert.AreEqual("+bay/order #77=mend:drive,rearm:cannon,mend:paint", plan.Order.Command);
            Assert.AreEqual("Your balance does not pay for the cheapest job, 150cr.", TacSimBayDesk.Budget(bay, 10_000).Note);
            Assert.AreEqual("Balance Unknown", TacSimBayDesk.Budget(bay, null).Label);
            Assert.AreEqual("Nothing To Order", TacSimBayDesk.Budget(TacSimBayRows.Of(string.Empty, TacSimBayRows.Job("replace:radar", 500, refused)), 80_000).Label);
            Assert.AreEqual("No Quoted Repairs", TacSimBayDesk.Budget(TacSimBayRows.Of(), 80_000).Label);
            Assert.AreEqual("No Quoted Repairs", TacSimBayDesk.Budget(TacSimBayRows.Of(@"""quote"":null"), 80_000).Label);
            Assert.AreEqual("Work Unknown", TacSimBayDesk.Budget(null, 80_000).Label);
            Assert.AreEqual("Work Unknown", TacSimBayDesk.Budget(TacSimBayDesk.FactsOf(JsonNode.NewObject()), 80_000).Label);
            // Two parts from the stores are never one order.
            var parts = TacSimBayDesk.Budget(TacSimBayRows.Of(string.Empty, TacSimBayRows.Job("replace:radar", 400), TacSimBayRows.Job("replace:sight", 500)), 1_000_000);
            Assert.AreEqual("+bay/order #77=replace:radar", parts.Order.Command);
        }

        [Test]
        public void TheCards_AreToldWhatIsNotKnown()
        {
            Assert.IsNull(TacSimBayDesk.FactsOf(JsonNode.Null));
            var nothing = TacSimBayDesk.FactsOf(JsonNode.NewObject());
            Assert.IsNull(nothing.NeedsRepair);
            Assert.IsNull(nothing.ShortOfRounds);
            Assert.IsNull(nothing.HasOpenOrder);
            Assert.IsNull(nothing.LaborMinor);
            var sound = TacSimBayRows.Of();
            Assert.AreEqual((false, false, false, 0L), (sound.NeedsRepair, sound.ShortOfRounds, sound.HasOpenOrder, sound.LaborMinor));
            Assert.IsTrue(TacSimBayRows.Of(@"""magazines"":[{""rounds"":2,""rounds_max"":4}]").ShortOfRounds);
            Assert.IsNull(TacSimBayRows.Of(@"""magazines"":null").ShortOfRounds);
        }
    }

    /// <summary>Rows of `bay` for tests. The twins of `bayRow` and `bayJob` in `heldFeeds.ts`.</summary>
    internal static class TacSimBayRows
    {
        private static JsonNode With(string json, string over)
        {
            var row = JsonNode.Parse(json);
            foreach (var entry in JsonNode.Parse($"{{{over}}}").AsObject()) row[entry.Key] = entry.Value;
            return row;
        }

        /// <summary>A job of a bay's quote. The kind is the first word of its selector.</summary>
        public static JsonNode Job(string selector, int credits, string over = "")
        {
            string[] words = selector.Split(':');
            return With($@"{{""selector"":""{selector}"",""target"":""{words[1]}"",""text"":""{words[0]} {words[1]}"",""job"":{{""kind"":""{words[0]}""}},
                ""needs_facility"":""carrier bay"",""cost_minor"":{credits}00,""cost_text"":""{credits}.00cr"",""part_minor"":0,""part_text"":""0.00cr"",
                ""duration_ic_secs"":1800,""can_order"":true,""order_blocked_text"":null,""fits"":null}}", over);
        }

        /// <summary>The row of a sound hull in a workshop, with these jobs in her quote.</summary>
        public static JsonNode Row(string over = "", params JsonNode[] jobs)
        {
            var row = With($@"{{""hull_id"":""#77"",""hull_name"":""Phoenix"",""mark"":""RIG-01"",""right"":{{""kind"":""title"",""text"":""title (everything)""}},
                ""facility"":{{""facility_id"":""#4"",""class"":""workshop"",""away"":false,""multiplier_permille"":1000}},""facility_blocked_text"":null,
                ""condition"":""operational"",""needs_repair"":{(jobs.Length > 0 ? "true" : "false")},""sections"":[],""components"":[],""magazines"":[],""last_order"":null,""bale"":null,
                ""quote"":{{""jobs"":[],""total"":null,""draws"":[],""bale_after"":null,""berth_cost_minor"":null}},
                ""can_order"":true,""order_blocked_text"":null,""can_cancel"":false,""cancel_blocked_text"":""That hull has no open order."",
                ""can_berth"":false,""berth_blocked_text"":""That hull is in the workshop already."",""stow_targets"":null,""scrap"":null,""bale_return"":null}}", over);
            foreach (var job in jobs) row["quote"]["jobs"].Add(job);
            return row;
        }

        /// <summary>What the planner cards make of that row.</summary>
        public static TacSimBayFacts Of(string over = "", params JsonNode[] jobs) => TacSimBayDesk.FactsOf(Row(over, jobs));
    }
}
