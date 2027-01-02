using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>What the dossier says of the player's own condition, from the fields of `crew_status` alone. Two of the rows are recorded, and the others are made of them.</summary>
    public sealed class TacSimConditionTests
    {
        private const long Hour = 3_600L, Day = 24L * Hour;
        private const string Ceres = @"""port"":""ceres_port"",""venue"":""ceres"",""port_name"":""Ceres Freeport""";
        private static readonly string Port = $@"{{""kind"":""port"",{Ceres}}}";
        private const string Unit = @"{""kind"":""unit"",""unit_id"":""#812"",""unit_name"":""Prospector""}";
        private const string Carrier = @"{""kind"":""carrier"",""hull_id"":""#411"",""hull_name"":""Red Moth""}";
        private const string Stranded = @"{""kind"":""stranded"",""unit_id"":""#812"",""unit_name"":""Prospector"",""port_name"":""Ahuna Flank""}";
        private const string Captured = @"{""kind"":""captured"",""carrier_id"":""#411"",""carrier_name"":""Red Moth"",""captor_id"":""#9"",""captor_name"":""Bob"",""since_ic"":0,""extract_from_ic"":9000}";
        private static readonly string Processing = $@"{{""kind"":""processing"",{Ceres},""release_due_ic"":{25 * Hour - 1_500},""charge_obligation_id"":4}}";

        private static readonly JsonNode Now = JsonNode.Parse(@"{""now_ic"":0}");

        private static JsonNode Row(string condition = "fit", string location = "null", string blocked = "Not for you.", string more = "{}")
        {
            var row = RecordedPortServer.Sample("port_fleet.json")["crew_status"].Clone();
            row["condition"] = JsonNode.FromString(condition);
            row["location"] = JsonNode.Parse(location);
            row["can_extract"] = JsonNode.FromBool(blocked == null);
            row["extract_blocked_text"] = blocked == null ? JsonNode.Null : JsonNode.FromString(blocked);
            foreach (var field in JsonNode.Parse(more).AsObject()) row[field.Key] = field.Value;
            return row;
        }

        private static TacSimConditionRows Of(JsonNode row, double passed = 0d) => TacSimConditionRows.Of(row, Now, passed);
        private static string[] Says(TacSimConditionRows rows) => rows.Lines.Select(line => line.Words).ToArray();

        private const string Fetches = "asks a recovery service to bring you to a port. Your unit, its cargo and its log stay where they are.", Talks = "asks a recovery service to negotiate your release.";

        [Test]
        public void SomebodyFitHasOneQuietLine_AndNoButton()
        {
            var recorded = TacSimConditionRows.Of(RecordedPortServer.Sample("port_fleet.json")["crew_status"], RecordedPortServer.Sample("port_fleet.json"), 0d);
            Assert.IsTrue(recorded.IsQuiet && !recorded.IsTrouble && recorded.Act == null);
            CollectionAssert.AreEqual(new[] { "You are fit." }, Says(recorded));
            foreach (string place in new[] { Port, Unit, Carrier }) Assert.IsTrue(Of(Row(location: place)).IsQuiet, place);
        }

        [Test]
        public void EachPlaceIsSaidWithoutANumber()
        {
            string At(string place) => Says(Of(Row("injured", place)))[1];
            Assert.AreEqual("You are aboard the Prospector.", At(Unit));
            Assert.AreEqual("You are aboard the Red Moth.", At(Carrier));
            Assert.AreEqual("You are stranded on Ahuna Flank in the Prospector.", At(Stranded));
            Assert.AreEqual("You are at Ceres Freeport.", At(Port));
            Assert.AreEqual("You are held aboard the Red Moth, in the custody of Bob.", At(Captured));
            Assert.AreEqual("You are in processing at Ceres Freeport, free in about 1 h 02 min (25 game hours).", At(Processing));
            Assert.AreEqual("Where you are is unknown.", At(@"{""kind"":""moon""}"));
            CollectionAssert.DoesNotContain(Says(Of(Row("injured"))), "Where you are is unknown.");
        }

        [Test]
        public void AllThreeConditionsHaveTheirWord_AndNoneIsFitByGuess()
        {
            Assert.AreEqual("You are injured.", Says(Of(Row("injured")))[0]);
            Assert.AreEqual("You are incapacitated.", Says(Of(Row("incapacitated")))[0]);
            Assert.AreEqual("You are out cold.", Says(Of(Row("out_cold")))[0]);
            var untold = Row();
            untold["condition"] = JsonNode.Null;
            Assert.AreEqual("Your condition is unknown.", Says(Of(untold))[0]);
            var dark = Row(more: @"{""record_unreadable"":true,""condition"":null,""in_custody"":null,""awaiting_pickup"":null}");
            CollectionAssert.AreEqual(new[] { "Your record cannot be read, so nobody knows your condition." }, Says(Of(dark)));
            foreach (var row in new[] { untold, dark, Row("injured") }) Assert.IsTrue(Of(row).IsTrouble && !Of(row).IsQuiet);
        }

        [Test]
        public void WhoIsHurtReadsWhatTheTreatmentDoes_AndThatItNeedsThePort()
        {
            CollectionAssert.Contains(Says(Of(Row("injured", Unit))), "Treatment begins at the next port that you stand in.");
            string Treated(bool medical, bool waits) => $@"{{""treatment"":{{{Ceres},""started_ic"":0,""due_ic"":{Day},""medical"":{(medical ? "true" : "false")},""waiting_for_bed"":{(waits ? "true" : "false")}}}}}";
            CollectionAssert.AreEqual(new[] { "You are injured.", "You are at Ceres Freeport.", "You are under treatment at Ceres Freeport, in its medical room: fit again in about 1 h (24 game hours), if you stay at the port." },
                Says(Of(Row("injured", Port, more: Treated(true, false)))));
            var waiting = Says(Of(Row("incapacitated", Port, more: Treated(false, true))));
            Assert.AreEqual("You are under treatment at Ceres Freeport: fit again in about 1 h (24 game hours), if you stay at the port.", waiting[2]);
            Assert.AreEqual("Every bed of its medical room is taken, and it is sooner when one is free.", waiting[3]);
        }

        [Test]
        public void TheRecordedOneWaitsForAPickupInProcessing_AndHasNoButton()
        {
            var frame = RecordedPortServer.Sample("port_fleet_held.json");
            var rows = TacSimConditionRows.Of(frame["crew_status"], frame, 0d);
            var says = Says(rows);
            Assert.AreEqual("You are injured.", says[0]);
            StringAssert.StartsWith("You are in processing at Ceres Freeport, free in about ", says[1]);
            Assert.AreEqual("The release fee is charged.", says[2]);
            Assert.AreEqual(1, rows.Lines.Count(line => line.IsOfDebt));
            Assert.AreEqual("You are waiting for your pickup.", says[3]);
            StringAssert.StartsWith("A pickup after your ejection takes you to Ceres Freeport in about ", says[4]);
            StringAssert.StartsWith("You are under treatment at Ceres Freeport, in its medical room: fit again in about ", says[5]);
            Assert.IsTrue(rows.IsTrouble);
            Assert.IsNull(rows.Act, "somebody is on the way");
        }

        [Test]
        public void OnceSomebodyIsOnTheWay_TheLineSaysItAndTheButtonGoes()
        {
            string coming = $@"{{""extraction"":{{{Ceres},""requested_ic"":0,""due_ic"":{Day},""forced"":false}}}}";
            var rows = Of(Row("fit", Stranded, "Your extraction to Ceres Freeport is already on its way, about 24 IC h out.", coming));
            CollectionAssert.Contains(Says(rows), "A recovery service takes you to Ceres Freeport in about 1 h (24 game hours).");
            Assert.IsNull(rows.Act);
            StringAssert.DoesNotContain("already on its way", string.Join("\n", Says(rows)));
            CollectionAssert.Contains(Says(Of(Row("fit", Stranded, more: coming), 1_800d)), "A recovery service takes you to Ceres Freeport in about 30 min (12 game hours).", "the time goes on by itself");
            CollectionAssert.Contains(Says(Of(Row("fit", Stranded, more: coming), 3_700d)), "A recovery service takes you to Ceres Freeport at any moment now.");
        }

        [TestCase("fit", "stranded", Fetches)]
        [TestCase("incapacitated", "unit", Fetches)]
        [TestCase("fit", "carrier", Talks)]
        [TestCase("injured", "captured", Talks)]
        public void TheSentenceOfTheExtractionGoesByWhereThePlayerIs(string condition, string place, string does)
        {
            var rows = Of(Row(condition, place == "stranded" ? Stranded : place == "unit" ? Unit : place == "carrier" ? Carrier : Captured, blocked: null));
            Assert.AreEqual(("+sortie/extract", does, "Request extraction"), (rows.Act.Command, rows.Act.Names, rows.Act.Label));
            Assert.IsFalse(rows.IsQuiet);
            Assert.AreEqual(condition != "fit" || place == "stranded", rows.IsTrouble, "a fit passenger is in no trouble");
        }

        [Test]
        public void TheButtonIsThereOnlyWhenItIsAboutThePlayer_AndTheServerSaysWhyItIsOff()
        {
            const string bound = "You are held aboard the Red Moth. In about 3 IC h a recovery service may negotiate your release: +sortie/extract then.";
            var held = Of(Row("fit", Captured, bound));
            Assert.AreEqual(((string)null, bound), (held.Act.Command, held.Act.Reason));
            Assert.IsFalse(Says(held).Any(line => line.Contains("negotiate")), "the client says nothing of it beside the server");
            Assert.AreEqual("World time is frozen.", Of(Row("fit", Stranded, "World time is frozen.")).Act.Reason);
            foreach (string place in new[] { Port, Unit, Carrier, Processing }) Assert.IsNull(Of(Row("injured", place)).Act, place);
        }

        [Test]
        public void WhatTheServerDidNotSayIsUnknown_AndNotNone()
        {
            var row = Row("injured", Port);
            foreach (string key in new[] { "treatment", "extraction", "location" }) row.RemoveKey(key);
            var says = Says(Of(row));
            CollectionAssert.IsSubsetOf(new[] { "Where you are is unknown.", "Whether somebody is on the way to you is unknown.", "Whether you are under treatment is unknown." }, says);
            CollectionAssert.DoesNotContain(says, "Treatment begins at the next port that you stand in.");
            var fit = Row();
            fit.RemoveKey("extraction");
            Assert.IsFalse(Of(fit).IsQuiet);
            Assert.AreEqual("in an unknown time", TacSimConditionRows.InAbout(JsonNode.Parse(@"{""due_ic"":5}"), "due_ic", JsonNode.Parse("{}"), 0d));
        }
    }
}
