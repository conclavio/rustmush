using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The words of the jobs, the crew, the passengers and the salvage (doc 53 unit CL.37). `jobs_desk_words.json` is read by
    /// the tests of all three clients: the same answer makes the same lines, the same acts and the same reasons in each. The
    /// twin of `jobsDesk.test.ts`.
    /// </summary>
    [TestFixture]
    public sealed class TacSimJobsDeskTests
    {
        private static long? Now(JsonNode frame, string key) => TacSimBayDesk.Number(frame, key);

        private static List<TacSimBayGroup> GroupsOf(JsonNode of)
        {
            var frame = of["sample"].IsNull ? of["frame"] : RecordedPortServer.Sample(of.Str("sample"));
            switch (of.Str("desk"))
            {
                case "board": return TacSimJobsDesk.BoardDesk(frame["board"], Now(frame, "now_ic"), of.Str("route", string.Empty));
                case "work": return TacSimJobsDesk.WorkDesk(frame["work"], Now(frame, "now_ic"));
                case "for_hire": return new List<TacSimBayGroup> { TacSimJobsDesk.ForHireDesk(frame["crew_for_hire"]) };
                case "crew": return TacSimJobsDesk.CrewDesk(frame["crew"]);
                case "passengers": return TacSimJobsDesk.PassengersDesk(frame["passengers"]);
                case "salvage": return TacSimJobsDesk.SalvageDesk(frame["salvage"], Now(frame, "now_utc"));
                default: return new List<TacSimBayGroup> { TacSimJobsDesk.UsedHullsDesk(frame["used_hulls"]) };
            }
        }

        [Test]
        public void TheDesks_SayTheSameAsTheOtherClients()
        {
            var cases = RecordedPortServer.Sample("../jobs_desk_words.json")["cases"].AsArray();
            Assert.AreEqual(7, cases.Select(of => of.Str("desk")).Distinct().Count());
            foreach (var of in cases)
            {
                var words = new List<string>();
                foreach (var group in GroupsOf(of))
                {
                    words.Add($"== {group.Title}");
                    words.AddRange(group.Lines.SelectMany(line => TacSimBayDeskTests.WordsOf(line.Text, line.Act)));
                }
                CollectionAssert.AreEqual(of["words"].AsArray().ConvertAll(text => text.AsString()), words, of.Str("name"));
            }
        }

        [Test]
        public void ThePlanner_ReadsTheJobsThatThePlayerCanTakeNow_WithAPayThatIsAgreed()
        {
            var board = RecordedPortServer.Sample("port_jobs.json")["board"];
            CollectionAssert.AreEqual(new[]
            {
                ("+haul/accept 19 go", "stickney", 20_000L, 15_000L, 3_000L, 1_200L), ("+salvage/accept #585 go", "ceres", 2_000_000L, 400_000L, 0L, 0L),
                ("+escort/accept 20 with=#468 go", "stickney", 30_000L, 0L, 0L, 0L), ("+escort/accept 17 with=#468 go", "", 10_000L, 0L, 0L, 0L),
            }, TacSimJobsDesk.FactsOfJobs(board).Select(job => (job.Take.Command, job.EndsAt, job.PayMinor, job.BondMinor, job.MassKg, job.VolumeL)));
            Assert.IsEmpty(TacSimJobsDesk.FactsOfJobs(BookFeed.List(JobRows.Haul("metals", null, 1_200))), "no size is made up");
            Assert.IsEmpty(TacSimJobsDesk.FactsOfJobs(null));
        }

        [Test]
        public void TheBoard_LeavesOutWhatThePlayerCannotTake()
        {
            var board = RecordedPortServer.Sample("port_jobs.json")["board"];
            CollectionAssert.AreEqual(new[] { "19", "#585", "20", "17", "#836" }, TacSimJobsDesk.TakeableOf(board)["rows"].AsArray().ConvertAll(row => row.Str("job")));
            var none = JobRows.Haul("metals", 1_000, 400);
            none["can_take"] = JsonNode.FromBool(false);
            Assert.IsNull(TacSimJobsDesk.TakeableOf(BookFeed.List(none)));
        }
    }
}
