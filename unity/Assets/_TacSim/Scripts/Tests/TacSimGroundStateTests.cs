using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>What stands on the card of a rig, out of frames of the server.</summary>
    public sealed class TacSimGroundStateTests
    {
        private const long Noon = 1_797_940_800;
        private const double Now = 10_000;

        [SetUp]
        public void OwnTime() => TacSimOwnTime.ZoneMinutesForTests = -420;

        [TearDown]
        public void Back()
        {
            TacSimOwnTime.ZoneMinutesForTests = null;
            TacSimIcRate.Clear();
        }

        private static TacSimGroundState Of(JsonNode frame, string state = "out", double now = Now, string quest = "", int slot = 1, string refused = null, Action<TacSimRigBoard> then = null, string place = "")
        {
            var board = TacSimGroundFrames.Board(frame, now, (1, state), (2, "bay"));
            then?.Invoke(board);
            return TacSimGroundState.Of(new TacSimGroundState.Input
            {
                Site = frame == null ? null : TacSimSiteView.Read(frame), Refused = refused, Slot = slot, Board = board, Ship = "Salt Moth", QuestFamily = quest, NowUtc = Noon, Place = place,
            });
        }

        private static string All(TacSimGroundState it) => string.Join("\n", new[] { it.Kicker, it.Aside, it.Title }.Concat(it.Lines.Select(line => line.Words)).Where(words => words.Length > 0));

        private static JsonNode With(JsonNode frame, string key, string value, int slot = 1)
        {
            frame.Rig(slot)[key] = JsonNode.Parse(value);
            return frame;
        }

        private static JsonNode Rest => TacSimGroundFrames.Site("rest");
        private static string Doing(string kind, int k = 0, int cycles = 0, string ore = "") =>
            $@"{{ ""kind"": ""{kind}"", ""started_ic"": 9000, ""due_ic"": 12400, ""k"": {k}, ""cycles"": {cycles}, ""ore"": ""{ore}"" }}";
        private static string PlanOf(string state, string text, string next = @"[""mine J45"", ""mine K67""]", string deadline = "null") =>
            $@"{{ ""no"": 1, ""state"": ""{state}"", ""step"": 3, ""steps"": 4, ""next"": {next}, ""deadline_ic"": {deadline}, ""end"": null, ""text"": ""{text}"" }}";

        // ---- Each row of the table --------------------------------------------------------------------------

        [Test]
        public void WithoutAMap_ItSaysWhy_AndAnOldMapStaysWithItsActs()
        {
            var none = Of(null);
            Assert.AreEqual((TacSimGroundKind.NoMap, "The ground\nAsking for the map."), (none.Kind, All(none)));
            CollectionAssert.IsEmpty(none.Acts);
            Assert.AreEqual("The ground\nAhuna Flank's ground is still being mapped; try again in a moment.", All(Of(null, refused: "Ahuna Flank's ground is still being mapped; try again in a moment.")));
            var old = Of(Rest, refused: "No.");
            Assert.AreEqual((TacSimGroundKind.OnReading, true), (old.Kind, old.IsOld));
            CollectionAssert.IsNotEmpty(old.Acts);
        }

        [Test]
        public void ARigThatIsAway_IsNotOnThisSite()
        {
            // The ship left it on another site: its state is `out`, and the map of this one has no cell for it.
            var away = Of(With(Rest, "cell", "null"));
            Assert.AreEqual((TacSimGroundKind.Away, "Away\nRig 1 is not on this site."), (away.Kind, All(away)));
            CollectionAssert.IsEmpty(away.Acts);
            Assert.AreEqual(TacSimGroundKind.Away, Of(With(Rest, "cell", "null"), state: "bay", place: "away").Kind);
        }

        /// <summary>The recorded pair of a launch, and the same for an act and for a plan that begin in the bay.</summary>
        [Test]
        public void ARigOnTheRamp_GoesOut_AndIsNotAway()
        {
            (TacSimGroundKind, string, string) Is(Action<JsonNode> with = null)
            {
                var (frame, status) = (TacSimGroundFrames.Site("ramp"), TacSimGroundFrames.Site("ramp_status")["rig"]);
                foreach (var rig in new[] { frame.Rig(), status }) with?.Invoke(rig);
                var it = Of(frame, "bay", then: board =>
                {
                    board.ReadStatus(status);
                    board.ReadMap(frame["site"], 0);
                });
                return (it.Kind, it.Kicker, it.Title);
            }
            Assert.AreEqual((TacSimGroundKind.ComingIn, "Going out", "Going down the ramp"), Is());
            Assert.AreEqual((TacSimGroundKind.Busy, "Out", "Scanning"), Is(rig => rig["doing"]["kind"] = JsonNode.FromString("scan")), "nobody says yet that it is down");
            Assert.AreEqual((TacSimGroundKind.Plan, "The plan works the rig", "Plan 1: step 1 of 2, mine J45"), Is(rig => rig["plan"] = JsonNode.Parse(PlanOf("live", "Plan 1: step 1 of 2, mine J45"))));
            // In the bay it unloads, and that is no way out.
            Assert.AreEqual((TacSimGroundKind.ComingIn, "Coming home"), (Of(With(With(Rest, "doing", Doing("unload")), "cell", "null"), "bay").Kind, Of(With(With(Rest, "doing", Doing("unload")), "cell", "null"), "bay").Kicker));
        }

        [Test]
        public void APlanThatWorks_SaysItsStepAndTheNext_AndUntilWhen()
        {
            var plan = Of(TacSimGroundFrames.Site("plan"), now: 1_051_984 - 24 * 3_600);
            Assert.AreEqual(TacSimGroundKind.Plan, plan.Kind);
            Assert.AreEqual("The plan works the rig\nuntil 06:00 (13:00 UTC) today\nPlan 1: step 1 of 6, mine M167\nthen sound N-SW", All(plan));
            CollectionAssert.AreEqual(new[] { "plan:clear", "rig:stop", "rig:dump" }, plan.Acts);
            var mines = Of(With(With(Rest, "plan", PlanOf("live", "Plan 1: step 3 of 4, mine J45")), "doing", Doing("mine", 2, 4, "metal ore")));
            StringAssert.EndsWith("then mine K67\nMining metal ore, cycle 2 of 4, 1:40 left", All(mines));
        }

        [Test]
        public void APlanThatParks_HasNoNextStep()
        {
            var parks = Of(With(Rest, "plan", PlanOf("parking", "Plan 1: step 4 of 4, coming home to park", @"[""coming home to park"", ""x""]")));
            Assert.AreEqual((TacSimGroundKind.Parking, "The plan works the rig\nPlan 1: step 4 of 4, coming home to park"), (parks.Kind, All(parks)));
        }

        [Test]
        public void ARigThatComesHome_SaysItsTime_AndUnloadsOnlyWhenTheServerSaysIt()
        {
            var home = Of(With(Rest, "doing", Doing("recover")));
            Assert.AreEqual((TacSimGroundKind.ComingIn, "Coming home\n1:40 left\nComing back to the bay"), (home.Kind, All(home)));
            StringAssert.EndsWith("Coming back to the bay\nIt unloads its hopper next.\nUnloading takes 25 s.", All(Of(With(With(Rest, "doing", Doing("recover")), "queued", @"""It unloads its hopper next."""))));
            Assert.AreEqual((TacSimGroundKind.ComingIn, "Going out"), (Of(With(Rest, "doing", Doing("launch"))).Kind, Of(With(Rest, "doing", Doing("launch"))).Kicker));
            CollectionAssert.IsEmpty(home.Acts);
        }

        [Test]
        public void ARigInTheBay_HasItsPlan()
        {
            var bay = Of(Rest, slot: 2);
            Assert.AreEqual((TacSimGroundKind.InBay, "In the bay\nReady to launch\nCharge 100%\nHopper 0 of 12 t"), (bay.Kind, All(bay)));
            CollectionAssert.AreEqual(new[] { "plan:open", "rig:more" }, bay.Acts);
            StringAssert.StartsWith("In the bay\nUnloads next", All(Of(With(Rest, "queued", @"""next""", 2), slot: 2)));
            var untold = Rest;
            foreach (string key in new[] { "charge_pct", "hopper_kg" }) untold.Rig(2)[key] = JsonNode.Null;
            StringAssert.EndsWith("Charge unknown\nHopper unknown", All(Of(untold, slot: 2)));
        }

        [Test]
        public void ARun_SaysItsPocketAndItsCycle_AndNamesTheWrongOre()
        {
            var frame = With(With(Rest, "doing", Doing("mine", 1, 4, "metal ore")), "run", @"{ ""addr"": ""J45"", ""ore"": ""metal ore"", ""k"": 1, ""cycles"": 4, ""stop"": false, ""blind"": false }");
            var run = Of(frame, quest: "metals");
            Assert.AreEqual((TacSimGroundKind.Run, "The run\n1:40 left\nMetal ore at J45 · cycle 1 of 4\nWhen the run is over the rig waits here. Bring it in to unload."), (run.Kind, All(run)));
            CollectionAssert.AreEqual(new[] { "rig:stop", "plan:open", "rig:dump", "rig:more" }, run.Acts);
            var wrong = Of(frame, quest: "carbon").Lines.Single(line => line.IsOfQuest);
            Assert.AreEqual("The run drills metal ore. The step needs carbon ore.", wrong.Words);
            frame.Rig()["run"]["stop"] = JsonNode.FromBool(true);
            StringAssert.Contains("\nIt stops after this cycle.\n", All(Of(frame)));
            Assert.AreEqual("Metal ore at M165 · cycle 1 of 4", Of(TacSimGroundFrames.Site("run"), now: 9_000).Title);
            // The server says what it does a moment before it says where.
            Assert.AreEqual("Metal ore · cycle 1 of 4", Of(With(TacSimGroundFrames.Site("run"), "run", "null"), now: 9_000).Title);
        }

        [TestCase("drive", "Driving")]
        [TestCase("scan", "Scanning")]
        [TestCase("sound", "Sounding")]
        [TestCase("dump", "Emptying the hopper")]
        public void AnotherAct_IsItsWords(string kind, string words)
        {
            var it = Of(With(Rest, "doing", Doing(kind)));
            Assert.AreEqual((TacSimGroundKind.Busy, $"On the ground\n1:40 left\n{words}"), (it.Kind, All(it)));
        }

        /// <summary>A core is one cycle and no run, at the trial site also before the run itself is told.</summary>
        [Test]
        public void ACore_IsNoRun()
        {
            var trial = TacSimGroundFrames.Trial("ask");
            foreach (string key in new[] { "ask", "find", "core" }) trial.Rig()[key] = JsonNode.Null;
            Assert.AreEqual((TacSimGroundKind.Busy, "Coring"), (Of(With(trial, "doing", Doing("mine", 1, 1, "metal ore"))).Kind, Of(trial).Title));
            var blind = With(With(Rest, "doing", Doing("mine", 1, 1, "metal ore")), "run", @"{ ""addr"": ""J45"", ""ore"": ""metal ore"", ""k"": 1, ""cycles"": 1, ""blind"": true }");
            Assert.AreEqual((TacSimGroundKind.Busy, "Coring"), (Of(blind).Kind, Of(blind).Title));
        }

        [TestCase("held")]
        [TestCase("parked")]
        public void ARigThatCannotComeIn_HasTheNewestLineWhole(string state)
        {
            void Told(TacSimRigBoard board) => board.ReadStatus(TacSimRigProgressTests.Status(1, state, "null", hull: 412)["rig"]);
            var stuck = Of(Rest, then: Told);
            Assert.AreEqual((TacSimGroundKind.Stuck, "Parked\nRig 1 cannot come in by itself.\nRig 1 scanned 5 fields from regolith; 1 hidden from the mast:"), (stuck.Kind, All(stuck)));
            CollectionAssert.AreEqual(new[] { "rig:more" }, stuck.Acts);
            // Why the plan ended stands with it.
            Assert.AreEqual("Plan 1 ended: stranded", Of(With(Rest, "plan", PlanOf("ended", "Plan 1 ended: stranded")), then: Told).EndedPlan);
        }

        [Test]
        public void AHopperOrAHoldWithTooLittleRoom_SaysSo()
        {
            TacSimGroundState Full(JsonNode frame, long kg, int? hold = 86)
            {
                frame.Rig()["hopper_kg"] = JsonNode.FromLong(kg);
                frame["site"]["hold"] = hold == null ? JsonNode.Null : JsonNode.Parse($@"{{ ""room_t"": {hold} }}");
                return Of(frame);
            }
            var full = Full(Rest, 12_000);
            Assert.AreEqual((TacSimGroundKind.HopperFull, "The hopper is full", "12 of 12 t"), (full.Kind, full.Title, full.Lines[0].Words));
            StringAssert.StartsWith("With no order the rig comes home by itself", full.Lines[1].Words, "the wait is not hidden");
            // A pocket of this reader takes what is left in it, and nobody tells how much that is.
            Assert.AreEqual(TacSimGroundKind.OnReading, Full(Rest, 10_000).Kind);
            Assert.AreEqual((TacSimGroundKind.HopperFull, "The hopper has 2 t of room. A core needs 3 t."), (Full(With(Rest, "ores", "null"), 10_000).Kind, Full(With(Rest, "ores", "null"), 10_000).Title));
            Assert.AreEqual(TacSimGroundKind.Elsewhere, Full(TacSimGroundFrames.Of512("drive"), 9_000).Kind, "3 t are enough");

            var hold = Full(Rest, 0, 0);
            Assert.AreEqual((TacSimGroundKind.HoldFull, "The hold is full", "The Salt Moth's hold has no unreserved room for another cycle."), (hold.Kind, hold.Title, hold.Lines[0].Words));
            Assert.AreEqual("The hold has 2 t of room. A core needs 3 t.", Full(TacSimGroundFrames.Trial("ask"), 0, 2).Title);
            Assert.AreEqual(TacSimGroundKind.OnReading, Full(Rest, 0, null).Kind, "unknown takes nothing away");
            Assert.AreEqual(TacSimGroundKind.OnReading, Of(With(Rest, "hopper_kg", "null")).Kind);
            // Full by its volume: only the server knows that.
            var ask = TacSimGroundFrames.Trial("ask");
            ask.Rig()["ask"]["full"] = JsonNode.FromString("The hopper has less than 3 t of room: bring the rig in first (+tv/1 recover go).");
            Assert.AreEqual(("The hopper is full", "The hopper has less than 3 t of room: bring the rig in first (+tv/1 recover go)."), (Of(ask).Title, Of(ask).Lines[0].Words));
        }

        [Test]
        public void AtRest_ItSaysWhereItStands_WhatIsThere_AndWhenItComesHome()
        {
            var rest = Of(Rest, now: 94_372 - 86_400);
            Assert.AreEqual((TacSimGroundKind.OnReading, "On the ground\nAt M165, fair metals\nWith no order the rig comes home by itself in 1 h (1 game day), at 06:00 (13:00 UTC) today."), (rest.Kind, All(rest)));
            CollectionAssert.IsEmpty(rest.Ores, "one ore stands in the title");
            CollectionAssert.AreEqual(new[] { "metals", "carbon" }, Of(With(Rest, "ores", @"[""metals"", ""carbon""]")).Ores);
            Assert.AreEqual("At M165, worked out", Of(TacSimGroundFrames.Site("ended")).Title);

            var frame = With(Rest, "cell", "[110, 94]");
            frame.Rig()["ores"] = JsonNode.Null;
            foreach (var row in frame["site"]["readings"].AsArray()) row["m"] = JsonNode.FromLong(900);
            var elsewhere = Of(frame);
            Assert.AreEqual((TacSimGroundKind.Elsewhere, "At square (110, 94)", "No reading here. A core tells what the pocket has."), (elsewhere.Kind, elsewhere.Title, elsewhere.Lines[0].Words));
            frame.Rig()["ores"] = JsonNode.Parse("[]");
            Assert.AreEqual("Your reading of this pocket is barren.", Of(frame).Lines[0].Words);
            frame.Rig().RemoveKey("ores");
            StringAssert.DoesNotContain("No reading", All(Of(frame)), "an older server does not say it");
            frame["site"]["readings"].AsArray().Single(row => row.Str("target") == "M-SE")["m"] = JsonNode.FromLong(40);
            StringAssert.StartsWith("In field M-SE, ", Of(frame).Title);
            StringAssert.Contains(" metals (", Of(frame).Title);
        }

        /// <summary>The wait at an open question, and that a scan shortens it, stand there before the press.</summary>
        [Test]
        public void ARigThatAsks_SaysHowLongItWaits_AndWhatShortensIt()
        {
            var ask = Of(TacSimGroundFrames.Trial("ask"), now: 2_429_104 - 28 * 86_400);
            Assert.AreEqual((TacSimGroundKind.OnReading, "On the ground\nAt N241, strong metallic · drilled to 5 t\nIt waits for your answer until 09:00 (16:00 UTC) tomorrow, for 28 h (28 game days).\nA scan or a sounding shortens that to 1 h (1 game day)."), (ask.Kind, All(ask)));
            CollectionAssert.IsEmpty(ask.Ores);
            // After the scan it is that hour already.
            StringAssert.DoesNotContain("shortens", All(Of(TacSimGroundFrames.Trial("ask"), now: 2_429_104 - 86_400)));
        }

        [Test]
        public void AnOlderServer_SaysNoHour()
        {
            var site = Rest;
            site.Rig().RemoveKey("home_ic");
            StringAssert.EndsWith("With no order the rig comes home by itself after 1 h (1 game day).", All(Of(site)));
            var trial = TacSimGroundFrames.Trial("ask");
            trial.Rig().RemoveKey("home_ic");
            Assert.AreEqual(1, All(Of(trial)).Split('\n').Length - 1, "at the trial site it can be a day or 28");
            StringAssert.DoesNotContain("comes home", All(Of(With(Rest, "home_ic", "null"))), "a newer one says that it does not");
        }

        /// <summary>While the clock of the game stands nobody knows an hour, and nothing divides by it.</summary>
        [Test]
        public void WhileTheClockStands_NoTimeIsSaid()
        {
            var frame = With(Rest, "doing", Doing("drive"));
            frame["site"]["clock"] = JsonNode.Parse(@"{ ""now_ic"": 10000, ""rate"": 0 }");
            Assert.AreEqual("On the ground\nDriving", All(Of(frame)));
            Assert.AreEqual(24.0, TacSimIcRate.Now);
            Assert.AreEqual("On the ground\nAt M165, fair metals", All(Of(Rest)));
            StringAssert.DoesNotContain("until", All(Of(TacSimGroundFrames.Site("plan"))));
        }

        // ---- The order of those that can be true at once ----------------------------------------------------

        [Test]
        public void TheFirstThatIsTrue_Counts()
        {
            string live = PlanOf("live", "Plan 1: step 3 of 4, mine J45"), run = Doing("mine", 1, 4, "metal ore");
            JsonNode Full(JsonNode frame) => With(With(frame, "hopper_kg", "12000"), "ores", "null");
            Assert.AreEqual(TacSimGroundKind.Plan, Of(With(With(Rest, "plan", live), "doing", run)).Kind, "a plan over its run");
            Assert.AreEqual(TacSimGroundKind.Plan, Of(With(With(Rest, "plan", live), "doing", Doing("recover"))).Kind, "and over the way home");
            Assert.AreEqual(TacSimGroundKind.Plan, Of(With(With(Rest, "plan", live, 2), "queued", @"""next""", 2), slot: 2).Kind, "and over the bay");
            Assert.AreEqual(TacSimGroundKind.Away, Of(With(With(Rest, "plan", live), "cell", "null")).Kind, "but not over another site");
            Assert.AreEqual(TacSimGroundKind.ComingIn, Of(With(Rest, "doing", Doing("launch"), 2), slot: 2).Kind, "on the ramp over the bay");
            Assert.AreEqual(TacSimGroundKind.Run, Of(Full(With(Rest, "doing", run))).Kind, "a run over a full hopper");
            Assert.AreEqual(TacSimGroundKind.Stuck, Of(Full(Rest), then: board => board.ReadStatus(TacSimRigProgressTests.Status(1, "parked", "null", hull: 412)["rig"])).Kind, "parked over a full hopper");
            var both = Full(Rest);
            both["site"]["hold"] = JsonNode.Parse(@"{ ""room_t"": 0 }");
            Assert.AreEqual(TacSimGroundKind.HopperFull, Of(both).Kind, "the hopper over the hold");
        }

        /// <summary>A plan that has ended stays on its rig until the next one, so it must hide nothing.</summary>
        [Test]
        public void AnEndedPlan_StandsUnderTheState_AndIsNone()
        {
            string ended = PlanOf("ended", "Plan 1 ended: hold full", "[]");
            var rest = Of(With(With(Rest, "plan", ended), "ores", @"[""metals"", ""carbon""]"));
            Assert.AreEqual((TacSimGroundKind.OnReading, "Plan 1 ended: hold full", 2), (rest.Kind, rest.EndedPlan, rest.Ores.Count));
            CollectionAssert.Contains(rest.Acts, "plan:open");
            Assert.AreEqual((TacSimGroundKind.InBay, "Plan 1 ended: hold full"), (Of(With(Rest, "plan", ended, 2), slot: 2).Kind, Of(With(Rest, "plan", ended, 2), slot: 2).EndedPlan));
            Assert.AreEqual((TacSimGroundKind.HopperFull, "Plan 1 ended: hold full"), (Of(With(With(Rest, "plan", ended), "hopper_kg", "12000")).Kind, Of(With(With(Rest, "plan", ended), "hopper_kg", "12000")).EndedPlan));
            Assert.IsNull(Of(With(With(Rest, "plan", ended), "doing", Doing("drive"))).EndedPlan, "not while it does something else");
            Assert.IsNull(Of(TacSimGroundFrames.Site("plan")).EndedPlan);
        }

        /// <summary>A `tv.status` comes before the map, and what it says counts over the older map.</summary>
        [Test]
        public void TheNewerWord_Counts()
        {
            Assert.AreEqual(TacSimGroundKind.Busy, Of(Rest, then: board => board.ReadStatus(TacSimRigProgressTests.Status(1, "out", Doing("scan"), hull: 412)["rig"])).Kind);
            Assert.AreEqual(TacSimGroundKind.InBay, Of(Rest, then: board => board.ReadStatus(TacSimRigProgressTests.Status(1, "bay", "null", hull: 412)["rig"])).Kind);
            var run = Of(TacSimGroundFrames.Site("run"), then: board => board.ReadStatus(TacSimRigProgressTests.Status(1, "out", "null", hull: 412)["rig"]));
            Assert.AreEqual(TacSimGroundKind.OnReading, run.Kind, "the run is over");
        }

        [Test]
        public void TheRoomOfAnAct_IsThatOfTheServersOwnFigures()
        {
            Assert.AreEqual((3, 3), (TacSimGroundState.CoreT(true), TacSimGroundState.CoreT(false)));
            var site = TacSimSiteView.Read(Rest);
            var rig = site.RigOf(1);
            Assert.AreEqual(TacSimDrillAct.Cycle, TacSimGroundState.NextDrill(site, rig));
            rig.Ores = null;
            Assert.AreEqual(TacSimDrillAct.Core, TacSimGroundState.NextDrill(site, rig));
            foreach (var (kg, core, cycle) in new[] { (9_000, false, false), (9_001, true, false), (11_000, true, false), (11_001, true, true) })
            {
                rig.HopperKg = kg;
                Assert.AreEqual((core, cycle), (TacSimGroundState.RoomFor(TacSimDrillAct.Core, site, rig).IsHopperShort, TacSimGroundState.RoomFor(TacSimDrillAct.Cycle, site, rig).IsHopperShort), $"{kg} kg");
            }
        }
    }
}
