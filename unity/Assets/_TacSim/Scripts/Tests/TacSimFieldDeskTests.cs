using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The words of the posture, the captives, the pilot's condition, the claims, the loans of a rig and the grades (doc 53 unit
    /// CL.38b). `field_desk_words.json` is read by the tests of the web, of Unity and, for the loans and the grades, of the
    /// terminal. The twin of `fieldDesk.test.ts`.
    /// </summary>
    [TestFixture]
    public sealed class TacSimFieldDeskTests
    {
        private static IEnumerable<string> Words(params TacSimBayGroup[] groups) => groups.SelectMany(group => group.Lines
            .SelectMany(line => TacSimBayDeskTests.WordsOf(line.Warn ? $"! {line.Text}" : line.Text, line.Act)).Prepend($"== {group.Title}"));

        private static IEnumerable<string> Said(JsonNode of)
        {
            var frame = HullsFeed.Sampled(of.Str("sample"), of["set"], of["drop"]).Frame;
            long? now = TacSimBayDesk.Number(frame, "now_ic");
            switch (of.Str("desk"))
            {
                case "condition": return Words(TacSimFieldDesk.Condition(frame["crew_status"], now).ToArray());
                case "posture": return Words(TacSimFieldDesk.Posture(frame["hulls"], frame));
                case "captives": return Words(TacSimFieldDesk.Captives(frame["captives"], now).ToArray());
                case "claims": return Words(TacSimFieldDesk.Claims(frame["claims"], now).ToArray());
                case "registry": return Words(TacSimFieldDesk.Registry(frame["claims"], now).ToArray());
                case "loans": return TacSimFeedWords.Rows(frame["rigs"]).Select(TacSimSquadFeeds.LoansLine);
                default: return frame["site"]["readings"].AsArray().Select(row => TacSimFieldDesk.GradeWords(row.Str("grade"), row.Str("grade_low")));
            }
        }

        [Test]
        public void TheDesks_SayTheSameAsTheOtherClients()
        {
            var cases = RecordedPortServer.Sample("../field_desk_words.json")["cases"].AsArray();
            Assert.AreEqual(7, cases.Select(of => of.Str("desk")).Distinct().Count());
            foreach (var of in cases) CollectionAssert.AreEqual(of["words"].AsArray().ConvertAll(text => text.AsString()), Said(of).ToList(), of.Str("name"));
        }

        [Test]
        public void ACaptive_IsAskedForAgain_WhenTheyMayAskForExtraction_ByTheirOwnClock()
        {
            var frame = JsonNode.Parse(@"{ ""now_ic"": 1000 }");
            JsonNode From(long ic) => JsonNode.Parse($@"{{ ""location"": {{ ""kind"": ""captured"", ""extract_from_ic"": {ic} }} }}");
            double secs = TacSimFieldDesk.ExtractsIn(From(1000 + 24 * 60), frame).Value;
            Assert.That(secs, Is.InRange(60.0, 62.0));
            Assert.IsNull(TacSimFieldDesk.ExtractsIn(From(900), frame));
            Assert.IsNull(TacSimFieldDesk.ExtractsIn(JsonNode.Parse("{}"), frame));
        }

        [Test]
        public void TheCards_ReadTheTonnesOfAClaim_AndCountOneThatDoesNotRead()
        {
            var dark = ClaimsFeed.Own("ahuna", "Ahuna Flank", "D", 1, 2);
            dark["claim"].AsObject().Remove("worked_t");
            var facts = ClaimsFeed.Facts(ClaimsFeed.Own("ahuna", "Ahuna Flank", "C", 40, 40), ClaimsFeed.Own("kerwan", "Kerwan Floor", "A", 15, 40), dark);
            CollectionAssert.AreEqual(new[] { ("ahuna", "C", 100, true), ("kerwan", "A", 38, false) }, facts.Claims.Select(claim => (claim.Venue, claim.Block, claim.WorkedPct, claim.CanRenew)));
            Assert.AreEqual((1, 3, 200_000L), (facts.Unread, facts.Held, facts.RenewFeeMinor));
            var ofAnOrganization = ClaimsFeed.Own("ahuna", "Ahuna Flank", "E", 1, 2);
            ofAnOrganization["claim"]["player_held"] = JsonNode.FromBool(false);
            Assert.IsEmpty(ClaimsFeed.Facts(ofAnOrganization).Claims, "the player does not renew it");
            Assert.IsNull(TacSimFieldDesk.ClaimFacts(null));
            Assert.IsNull(TacSimFieldDesk.RigFacts(null));
        }
    }
}
