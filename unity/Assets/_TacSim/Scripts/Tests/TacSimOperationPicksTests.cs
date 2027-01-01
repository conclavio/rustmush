using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>What the boxes of a term offer, and what goes out with a pick. The frames are made, out of the fields that `mush-campaign/src/panel.rs` and the feeds of the accounts and the parties send.</summary>
    [TestFixture]
    internal sealed class TacSimOperationPicksTests
    {
        private const string Coin = "tacsim.credit";

        private static string Account(long id, string more) => $@"{{""id"":{id},""name"":""Account {id}"",""available_minor"":2349300,""available_text"":""23493.00cr"",{more}}}";
        private static string Own(long id, string instrument = Coin, string status = "active") =>
            Account(id, $@"""is_personal"":true,""organization_id"":null,""organization_name"":null,""instrument"":""{instrument}"",""status"":""{status}""");
        private static string Of(string organization, long id, string instrument = Coin, string status = "active") =>
            Account(id, $@"""is_personal"":false,""organization_id"":{organization},""organization_name"":""Larkline"",""instrument"":""{instrument}"",""status"":""{status}""");
        private static JsonNode List(params string[] rows) => JsonNode.Parse($@"{{""rows"":[{string.Join(",", rows)}]}}");
        private static JsonNode Operation(string bond = @"{""account_id"":43,""forfeit_to"":null}", string more = "") =>
            JsonNode.Parse($@"{{""id"":1,""can_amend"":true,""lens"":""plan"",""state"":""declared"",""declarer"":{{""id"":""#2"",""kind"":""object"",""name"":""Ann""}},""terms"":{{""bond"":{bond},""defenders"":[],""sides"":[],""other_readers"":[]{more}}}}}");

        private static TacSimOperationKnown Known(JsonNode row, JsonNode accounts = null, JsonNode parties = null) => new TacSimOperationKnown { Operations = BookFeed.List(row), Accounts = accounts, Parties = parties };
        private static string[] Ids(string field, JsonNode row, TacSimOperationKnown known) => TacSimOperationPicks.Groups(field, row, known).SelectMany(group => group.Rows).Select(pick => pick.Id).ToArray();
        private static TacSimAct Act(string field, string pick, string typed, JsonNode row, TacSimOperationKnown known) => TacSimOperationsDesk.TermAct(row, new TacSimOperationTerm { Field = field, Pick = pick, Typed = typed }, known);

        [TestCase("visibility", "audience", "", "visibility=audience")]
        [TestCase("bond", "43", "100", "bond=43:10000")]
        [TestCase("bond", "none", "", "bond=none")]
        [TestCase("bond.forfeit", "#4", "2", "bond.forfeit=#4:2")]
        [TestCase("bond.forfeit", "#4", "#2", "bond.forfeit=#4:2")]
        [TestCase("bond.forfeit", "org:30:47", "", "bond.forfeit=org:30:47")]
        [TestCase("bond.forfeit", "org:0", "9", "bond.forfeit=org:0:9")]
        [TestCase("bond.forfeit", "none", "", "bond.forfeit=none")]
        [TestCase("side", "#3", " ally ", "side=ally:#3")]
        [TestCase("side", "org:30", "ally", "side=ally:org:30")]
        [TestCase("defender", "#4", "", "defender=#4")]
        [TestCase("defender", "org:0", "", "defender=org:0")]
        [TestCase("bond", "type", "43:10000", "bond=43:10000")]
        [TestCase("bond.forfeit", "type", "org:30:47", "bond.forfeit=org:30:47")]
        [TestCase("side", "type", "ally:#3", "side=ally:#3")]
        [TestCase("defender", "type", "org:30", "defender=org:30")]
        [TestCase("sides", null, "", "sides=none")]
        [TestCase("objective", null, "hold = the relay", "objective=hold = the relay")]
        public void APickGoesOutAsTheServerTakesIt(string field, string pick, string typed, string value)
        {
            var row = Operation(more: @",""defenders"":[{""id"":""#4"",""kind"":""object"",""name"":""Dan""},{""id"":0,""kind"":""organization"",""name"":""Dock Union""}],""sides"":[{""name"":""ally"",""principal"":{""id"":""#3"",""kind"":""object"",""name"":""Sid""}}]");
            Assert.AreEqual($"@op/terms op1/{value}", Act(field, pick, typed, row, Known(row, List(Own(43), Of("30", 47)))).Command);
        }

        [TestCase("100", 10_000L)]
        [TestCase("0.5", 50L)]
        [TestCase("0.50", 50L)]
        [TestCase("1.234", null)]
        [TestCase("0", null)]
        [TestCase("-5", null)]
        [TestCase("a lot", null)]
        [TestCase("", null)]
        public void CreditsAreTypedAsCredits(string typed, long? minor)
        {
            var row = Operation();
            var known = Known(row, List(Own(43)));
            var act = Act("bond", "43", typed, row, known);
            Assert.AreEqual(minor == null ? null : $"@op/terms op1/bond=43:{minor}", act.Command);
            Assert.AreEqual(minor == null ? TacSimOperationPicks.NoAmount : null, act.Reason);
            string note = TacSimOperationPicks.NoteOf(new TacSimOperationTerm { Field = "bond", Pick = "43", Typed = typed }, row, known);
            Assert.AreEqual(minor == null ? null : $"{TacSimKitWords.Credits(minor.Value)} on account #43, reserved when you activate it.", note);
        }

        [Test]
        public void AnotherCoinIsTypedWhole_AndThePageSaysSo()
        {
            var row = Operation();
            var known = Known(row, List(Own(43), Own(51, "scrip")));
            var term = new TacSimOperationTerm { Field = "bond", Pick = "51", Typed = "100" };
            Assert.AreEqual("@op/terms op1/bond=51:100", TacSimOperationsDesk.TermAct(row, term, known).Command);
            Assert.AreEqual(TacSimOperationPicks.NotWhole, TacSimOperationPicks.NoteOf(term, row, known));
            Assert.IsFalse(TacSimOperationPicks.IsInCredits(TacSimOperationPicks.FieldOf(term, row, known)));
            term.Typed = "0.5";
            Assert.AreEqual(((string)null, TacSimOperationPicks.NoWholeAmount), (TacSimOperationsDesk.TermAct(row, term, known).Command, TacSimOperationsDesk.TermAct(row, term, known).Reason));
        }

        [Test]
        public void ABondIsOnAnActiveAccountOfThePlayerAlone()
        {
            var row = Operation();
            var known = Known(row, List(Own(43), Own(44, status: "frozen"), Own(51, "scrip"), Of("30", 47)));
            CollectionAssert.AreEqual(new[] { "43", "51", "none", "type" }, Ids("bond", row, known));
            Assert.AreEqual("23,493 cr free", TacSimOperationPicks.Groups("bond", row, known)[0].Rows[0].Word);
            Assert.AreEqual("23493.00cr free", TacSimOperationPicks.Groups("bond", row, known)[0].Rows[1].Word, "the server's words for another coin");
            // One that is gone is no longer picked.
            Assert.AreEqual(((string)null, TacSimOperationPicks.NoAccount), (Act("bond", "44", "5", row, known).Command, Act("bond", "44", "5", row, known).Reason));
        }

        /// <summary>The server refuses the others, and tells nobody but staff why (`bond_accounts_refusal`).</summary>
        [Test]
        public void OfAnOrganization_OnlyAccountsThatCanTakeTheBondAreThere()
        {
            var row = Operation();
            var accounts = List(Own(43), Of("30", 47), Of("30", 48, status: "frozen"), Of("30", 49, "scrip"), Of("null", 50), Of("30", 52));
            CollectionAssert.AreEqual(new[] { "org:30:47", "org:30:52", "#2", "none", "type" }, Ids("bond.forfeit", row, Known(row, accounts)));
            // The bond is on an account of the same organization: that one is not for it.
            var own = Operation(@"{""account_id"":47,""forfeit_to"":null}");
            CollectionAssert.AreEqual(new[] { "org:30:52", "#2", "none", "type" }, Ids("bond.forfeit", own, Known(own, accounts)));
            // Nobody knows what the account of the bond holds: its account is typed.
            var other = Operation(@"{""account_id"":1,""forfeit_to"":null}");
            CollectionAssert.AreEqual(new[] { "org:30", "#2", "none", "type" }, Ids("bond.forfeit", other, Known(other, accounts)));
            Assert.AreEqual(TacSimOperationPicks.NoNumber, Act("bond.forfeit", "org:30", "", other, Known(other, accounts)).Reason);
            // For another term it is the organization itself, once.
            CollectionAssert.AreEqual(new[] { "org:30", "#2", "type" }, Ids("defender", row, Known(row, accounts)));
        }

        [Test]
        public void WithoutABond_NobodyCanGetIt()
        {
            var row = Operation("null");
            foreach (string pick in new[] { null, "none", "#2", "type" }) Assert.AreEqual(((string)null, TacSimOperationPicks.BondFirst), (Act("bond.forfeit", pick, "4", row, Known(row)).Command, Act("bond.forfeit", pick, "4", row, Known(row)).Reason));
            Assert.AreEqual(16, TacSimOperationsDesk.TermPicks().Count, "and the entry stays");
        }

        [Test]
        public void EverybodyStandsThereOnce_ByName_WithTheNameThatAnyAnswerHas()
        {
            var row = Operation(@"{""account_id"":43,""forfeit_to"":{""id"":""#9"",""kind"":""object"",""name"":null}}",
                @",""defenders"":[{""id"":""#4"",""kind"":""object"",""name"":null},{""id"":0,""kind"":""organization"",""name"":""Dock Union""},{""id"":null,""kind"":""system"",""name"":""the world""}],""sides"":[{""name"":""x"",""principal"":{""id"":""#3"",""kind"":""object"",""name"":""Sid""}}],""other_readers"":[{""id"":""#3"",""kind"":""object"",""name"":""Sid""}]");
            var parties = List(@"{""leader"":{""id"":""#2"",""name"":""Ann""},""members"":[{""id"":""#2"",""name"":""Ann""},{""id"":""#7"",""name"":""bob""}],""invited"":[{""id"":""#4"",""name"":""Cid""}]}");
            var groups = TacSimOperationPicks.Groups("defender", row, Known(row, null, parties));
            CollectionAssert.AreEqual(new[] { "Organizations", "People", "Other" }, groups.Select(group => group.Head));
            CollectionAssert.AreEqual(new[] { "org:0 Dock Union" }, groups[0].Rows.Select(pick => $"{pick.Id} {pick.Words}"));
            CollectionAssert.AreEqual(new[] { "#2 Ann", "#7 bob", "#4 Cid", "#3 Sid", "#9 #9" }, groups[1].Rows.Select(pick => $"{pick.Id} {pick.Words}"));
        }

        [TestCase("a:b")]
        [TestCase("a=b")]
        public void ASideHasNoSignInItsName(string name)
        {
            var row = Operation();
            Assert.AreEqual(((string)null, TacSimOperationPicks.NoSign), (Act("side", "#2", name, row, Known(row)).Command, Act("side", "#2", name, row, Known(row)).Reason));
        }

        [Test]
        public void ASideNeedsANameAndSomebody()
        {
            var row = Operation();
            Assert.AreEqual(TacSimOperationPicks.NoName, Act("side", "#2", " ", row, Known(row)).Reason);
            Assert.AreEqual(TacSimOperationPicks.NoOne, Act("side", null, "ally", row, Known(row)).Reason);
        }

        [Test]
        public void TheReadersAreTheWordsOfTheServer_AndNoTwoReadTheSame()
        {
            string rust = ShippedLane.Rust("mush-campaign/src/commands.rs");
            string arm = Regex.Match(rust, @"""visibility"" => \{.*?\n        \}", RegexOptions.Singleline).Value;
            string told = Regex.Match(arm, "\"(`public`[^\"]+)\"").Groups[1].Value;
            CollectionAssert.AreEquivalent(Regex.Matches(told, "`([a-z]+)`").Cast<Match>().Select(match => match.Groups[1].Value), TacSimOperationPicks.Readers.Select(one => one.Word));
            foreach (var (word, _) in TacSimOperationPicks.Readers) StringAssert.Contains($"\"{word}\"", arm);
            Assert.AreEqual(5, TacSimOperationPicks.Readers.Select(one => one.Means).Distinct().Count());
            // These two copy the defenders of the moment, and the others do not.
            Assert.AreEqual(2, Regex.Matches(arm, @"members: terms\.eligible_defenders\.members\.clone\(\)").Count);
            StringAssert.Contains("as audience", TacSimOperationPicks.Readers.Single(one => one.Word == "announce").Means);
            CollectionAssert.AreEqual(new[] { "audience" }, TacSimOperationPicks.Readers.Where(one => one.Means.Contains("who may defend now")).Select(one => one.Word));
        }

        [Test]
        public void TheReasonOfTheServerStandsBeforeThatOfTheClient()
        {
            var row = Operation();
            row["can_amend"] = JsonNode.FromBool(false);
            row["amend_blocked_text"] = JsonNode.FromString("Permission denied.");
            Assert.AreEqual("Permission denied.", Act("bond", null, "", row, Known(row)).Reason);
        }

        /// <summary>A field that is about something else is another field: the number of one account is none of the next.</summary>
        [Test]
        public void WhatTheFieldIsAbout_ChangesWithThePick()
        {
            var row = Operation(more: @",""defenders"":[{""id"":""#4"",""kind"":""object"",""name"":""Dan""}]");
            var known = Known(row, List(Own(43), Own(44), Own(51, "scrip"), Of("30", 47)));
            string About(string field, string pick) => TacSimOperationPicks.FieldOf(new TacSimOperationTerm { Field = field, Pick = pick }, row, known);
            Assert.AreEqual(About("bond", "43"), About("bond", "44"));
            Assert.AreNotEqual(About("bond", "43"), About("bond", "51"));
            Assert.AreNotEqual(About("bond.forfeit", "#4"), About("bond.forfeit", "#2"));
            Assert.AreEqual(About("side", "#4"), About("side", null));
            foreach (var (field, pick) in new[] { ("bond", "none"), ("bond", null), ("bond.forfeit", "org:30:47"), ("bond.forfeit", "none"), ("defender", "#4"), ("visibility", "public"), ("sides", null), (null, null) }) Assert.IsNull(About(field, pick), $"{field} {pick}");
        }
    }
}
