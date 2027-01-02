using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.World;

namespace TacSim.Tests
{
    public sealed class TacSimSiteViewTests
    {
        private static TacSimSiteView Read(JsonNode frame) => TacSimSiteView.Read(frame);

        [Test]
        public void TheTrialSite_IsReadWhole()
        {
            var view = Read(TacSimGroundFrames.Trial("ask"));
            Assert.AreEqual(("Ahuna Flank", "metals", true, false, 81, 1), (view.Site, view.Family, view.IsTrial, view.IsWhole, view.RoomT, view.Addressed));
            Assert.AreEqual(4, view.Families.Count);
            CollectionAssert.AreEqual(new[] { "I", "M", "N" }, view.ReadBlocks);
            var rig = view.RigOf(1);
            Assert.AreEqual(("OWP-TV-01", (66, 2), 90, 5_000L, 12_000L, 7, 855L), (rig.Mark, rig.Cell, rig.ChargePct, rig.HopperKg, rig.CapacityKg, rig.HopperRoomT, rig.WorthCr));
            Assert.IsTrue(rig.Run == null && rig.Plan == null && rig.Doing == null && rig.Queued == null);
            CollectionAssert.AreEqual(new[] { "metals" }, rig.Ores);
            Assert.AreEqual(2_429_104L, rig.HomeIc);
            Assert.AreEqual(("N241", "hot", 5, 82, false), (rig.Ask.Addr, rig.Ask.Heat, rig.Ask.DepthT, rig.Ask.CrushPct, rig.Ask.IsUpTo));
            Assert.AreEqual(("About the same below, if the core holds: 82 in 100 come up crushed.", (string)null, (string)null), (rig.Ask.Question, rig.Ask.Advice, rig.Ask.Full));
            Assert.AreEqual(2, rig.Find.Lines.Count);
            StringAssert.StartsWith("Rig 1 cored N241: SEALED CRATE", rig.Core.Line);
            Assert.AreEqual((true, false), (rig.Contents[0].IsFind, rig.Contents[0].IsPrize), "a find, and no prize");
            StringAssert.StartsWith("Rig 1 cored N241:", view.Log.Last().Text, "a row of the log is an object");
            Assert.IsNotNull(view.Log.Last().AtIc);
        }

        /// <summary>Distance and then the name alone. An odd echo and a strong one have no place of their own.</summary>
        [Test]
        public void TheRowsGoByDistanceAlone_AndBeginWithTheStrengthAsAWord()
        {
            var view = Read(TacSimGroundFrames.Trial("ask"));
            CollectionAssert.AreEqual(new[] { "N241", "N226", "M224", "N195", "M36", "M37", "M21", "M6" }, view.Rows.Select(row => row.Target));
            CollectionAssert.AreEqual(new[]
            {
                "strong metallic · drilled to 5 t", "faint metallic, deep", "faint metallic, shallow", "strong metallic, shallow", "faint metallic, deep", "faint heavy, deep", "odd, no match", "faint metallic",
            }, view.Rows.Select(row => row.Words));
            CollectionAssert.AreEqual(new[] { "N241" }, view.Rows.Where(row => row.IsHere).Select(row => row.Target));
        }

        [Test]
        public void AnOrdinarySite_HasGradesAndPlansAndWorkedOutPockets()
        {
            var rest = Read(TacSimGroundFrames.Site("rest"));
            Assert.IsFalse(rest.IsTrial);
            Assert.AreEqual(("M165", "fair", "fair", false, true), (rest.Rows[0].Target, rest.Rows[0].Words, rest.Rows[0].Grade, rest.Rows[0].IsField, rest.Rows[0].IsHere));
            var field = rest.Rows.First(row => row.IsField);
            StringAssert.IsMatch(@"^\S+ \(\d+–\d+ pockets\)$", field.Words, "the count of pockets stays");
            Assert.IsTrue(rest.Rows.All(row => !row.IsWorkedOut));
            Assert.AreEqual(("M165", true), (Read(TacSimGroundFrames.Site("ended")).Rows[0].Target, Read(TacSimGroundFrames.Site("ended")).Rows[0].IsWorkedOut));

            var plan = Read(TacSimGroundFrames.Site("plan")).RigOf(1).Plan;
            Assert.AreEqual(("live", 1, 1, 6, "mine M167", 1_051_984L), (plan.State, plan.No, plan.Step, plan.Steps, plan.Next[0], plan.DeadlineIc));
            Assert.AreEqual("Plan 1: step 1 of 6, mine M167", plan.Text);
            var bay = rest.RigOf(2);
            Assert.AreEqual(((int, int)?)null, bay.Cell);
            Assert.IsTrue(bay.TellsOres && bay.Ores == null && bay.HomeIc == null);
            Assert.AreEqual((1, 4, "mine"), (Read(TacSimGroundFrames.Site("run")).RigOf(1).Doing.Cycle, Read(TacSimGroundFrames.Site("run")).RigOf(1).Doing.Cycles, Read(TacSimGroundFrames.Site("run")).RigOf(1).Doing.Kind));
        }

        /// <summary>The server drills the pocket from each of its 16 cells, and from some of them its own cell is 20 m away.</summary>
        [Test]
        public void ARigStandsOnItsPocket_OnEachOfTheSixteenCells()
        {
            for (int x = -2; x <= 1; x++)
                for (int y = -2; y <= 1; y++)
                    Assert.IsTrue(TacSimSiteView.IsOn((110 + x, 94 + y), (110, 94)), $"{x}, {y}");
            foreach (var (x, y) in new[] { (-3, 0), (2, 0), (0, -3), (0, 2) }) Assert.IsFalse(TacSimSiteView.IsOn((110 + x, 94 + y), (110, 94)), $"{x}, {y}");

            var frame = TacSimGroundFrames.Site("rest");
            frame.Rig()["cell"] = JsonNode.Parse("[16, 20]");
            frame["site"]["readings"].AsArray().Single(row => row.Str("target") == "M165")["m"] = JsonNode.FromLong(20);
            Assert.AreEqual("M165", Read(frame).Here?.Target, "two cells off in both directions");
            frame.Rig()["cell"] = JsonNode.Parse("[15, 22]");
            Assert.IsNull(Read(frame).Here);
        }

        [Test]
        public void TheWholeSite_StandsOnNoReading()
        {
            var whole = Read(TacSimGroundFrames.Site("whole"));
            Assert.IsTrue(whole.IsWhole);
            Assert.IsNull(whole.Here, "its distances are from the pad");
        }

        [Test]
        public void ARefusal_IsItsTitle()
        {
            var view = Read(TacSimGroundFrames.Refused);
            StringAssert.StartsWith("Your Dray-P is not settled", view.Refused);
            CollectionAssert.IsEmpty(view.Rigs);
            Assert.IsNull(Read(TacSimGroundFrames.Site("rest")).Refused);
            Assert.IsNull(Read(JsonNode.Null));
        }

        /// <summary>A key that is missing and one that is null are unknown, each alone. There is no 0, no 100 and no 86.</summary>
        [Test]
        public void WhatNobodyTold_IsNull()
        {
            foreach (string key in new[] { "charge_pct", "hopper_kg", "hopper_capacity_kg", "home_ic", "contents", "hopper_worth_cr", "cell" })
                foreach (bool isNull in new[] { true, false })
                {
                    var frame = TacSimGroundFrames.Trial("ask");
                    if (isNull) frame.Rig()[key] = JsonNode.Null;
                    else frame.Rig().RemoveKey(key);
                    var rig = Read(frame).RigOf(1);
                    object said = key switch
                    {
                        "charge_pct" => rig.ChargePct, "hopper_kg" => rig.HopperKg ?? (object)rig.HopperRoomT, "hopper_capacity_kg" => rig.CapacityKg ?? (object)rig.HopperRoomT,
                        "home_ic" => rig.HomeIc, "contents" => rig.Contents, "hopper_worth_cr" => rig.WorthCr, _ => rig.Cell,
                    };
                    Assert.IsNull(said, $"{key}, null {isNull}");
                }
            var site = TacSimGroundFrames.Trial("ask");
            site["site"]["hold"] = JsonNode.Null;
            Assert.IsNull(Read(site).RoomT);
            site["site"].RemoveKey("read_blocks");
            Assert.IsNull(Read(site).ReadBlocks, "an older server does not say it");
        }

        /// <summary>Three answers: no such key, no reading, and a pocket that was read and has nothing.</summary>
        [Test]
        public void TheOresOfAPocket_AreMissingUnreadOrBarren()
        {
            (bool, int?) Ores(string told)
            {
                var frame = TacSimGroundFrames.Site("rest");
                if (told == null) frame.Rig().RemoveKey("ores");
                else frame.Rig()["ores"] = JsonNode.Parse(told);
                var rig = Read(frame).RigOf(1);
                return (rig.TellsOres, rig.Ores?.Count);
            }
            Assert.AreEqual((false, (int?)null), Ores(null));
            Assert.AreEqual((true, (int?)null), Ores("null"));
            Assert.AreEqual((true, 0), Ores("[]"));
            Assert.AreEqual((true, 2), Ores(@"[""metals"", ""carbon""]"));
        }

        /// <summary>An older server has neither the parts of the question nor the last core: the text stands whole, and the core is in the log.</summary>
        [Test]
        public void AnOlderServer_HasTheQuestionInOneText_AndTheCoreInTheLog()
        {
            var frame = TacSimGroundFrames.Trial("ask");
            foreach (string key in new[] { "question", "advice", "full", "depth_t" }) frame.Rig()["ask"].RemoveKey(key);
            frame.Rig().RemoveKey("core");
            var view = Read(frame);
            var rig = view.RigOf(1);
            Assert.AreEqual((rig.Ask.Text, (int?)null), (rig.Ask.Question, rig.Ask.DepthT));
            StringAssert.StartsWith("Rig 1 cored N241: SEALED CRATE", view.CoreOf(rig, rig.Ask).Line);
            Assert.IsNull(view.CoreOf(rig, null), "no question, so the line of the log can be an old one");
            frame.Rig()["ask"]["addr"] = JsonNode.FromString("N24");
            Assert.IsNull(Read(frame).CoreOf(Read(frame).RigOf(1), Read(frame).RigOf(1).Ask), "another hole");
        }

        [Test]
        public void WhatLiesThere_HasItsNumber_AndSaysWhatIsRemembered()
        {
            var frame = TacSimGroundFrames.Site("rest");
            frame["site"]["ground"] = JsonNode.Parse(@"[{ ""what"": ""remains"", ""m"": 10, ""dir"": ""N"", ""number"": 4 }, { ""what"": ""cargo"", ""m"": 0, ""dir"": """", ""number"": null, ""remembered"": true }]");
            frame["site"]["claims"] = JsonNode.Parse(@"[{ ""letter"": ""J"", ""state"": ""held"", ""holder"": ""Aster"", ""yours"": false }]");
            var view = Read(frame);
            Assert.AreEqual(("remains", 10, 4, false), (view.OnGround[0].What, view.OnGround[0].M, view.OnGround[0].Number, view.OnGround[0].IsRemembered));
            Assert.AreEqual(("cargo", (int?)null, true), (view.OnGround[1].What, view.OnGround[1].Number, view.OnGround[1].IsRemembered));
            Assert.AreEqual(("J", "held", "Aster", false), (view.Claims[0].Letter, view.Claims[0].State, view.Claims[0].Holder, view.Claims[0].IsYours));
        }
    }
}
