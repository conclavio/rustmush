using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The declared operations as a section of the works, in a whole client beside the recorded server. Numbers and names come from the sample, which is written anew.</summary>
    [TestFixture]
    internal sealed class TacSimOperationsViewTests
    {
        private static void With(Action<ScreenStage> check, Action<ScreenStage> before = null)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "operations", Before = before });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.OpenWorks(TacSimWorksSection.Operations);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Commands.Clear();
            check(stage);
        }

        private static TacSimOperationsView Page(ScreenStage stage) => stage.Hud.OperationsPage;
        private static JsonNode Campaign(ScreenStage stage) => stage.Server.Frames["campaign"];
        private static List<JsonNode> Rows(ScreenStage stage) => Campaign(stage)["operations"]["rows"].AsArray();
        private static JsonNode Own(ScreenStage stage) => Rows(stage).First(row => row["terms"].IsObject && row["units"].AsArray().Count > 0);
        private static JsonNode In(ScreenStage stage, string state) => Rows(stage).First(row => row.Str("state") == state && row["terms"].IsObject);
        private static string Id(JsonNode row) => row.Long("id").ToString();
        private static string RowOf(ScreenStage stage, string starts) => Page(stage).List.Table.Shown.Concat(Page(stage).Parts.Table.Shown).FirstOrDefault(row => row.StartsWith(starts, StringComparison.Ordinal));

        private static void Open(ScreenStage stage, JsonNode row)
        {
            Wait();
            Page(stage).List.Table.OpenOf($"op:{Id(row)}").onClick.Invoke();
            stage.Pass(600);
        }

        /// <summary>A desk takes no press for a moment after its rows moved.</summary>
        internal static void Wait()
        {
            ScreenStage.AMoment();
            Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;
        }

        private static void Press(ScreenStage stage, string id)
        {
            Wait();
            stage.PressAct(id);
            stage.Pass(50);
        }

        private static TacSimOperationsLook Look(JsonNode row, JsonNode frame, JsonNode hulls = null) => new TacSimOperationsLook { Operations = BookFeed.List(row), Frame = frame, Hulls = hulls ?? JsonNode.Null, Open = Id(row) };
        private static TacSimKitTableRow InList(JsonNode row, JsonNode frame) => TacSimOperationsDesk.ListOf(Look(row, frame)).Single();
        private static void Units(ScreenStage stage) => stage.PressNamed($"{TacSimOperationCard.SegmentsName}_{TacSimOperationCard.OfUnits}");
        private static string StateActs(ScreenStage stage) => string.Join(",", new[] { "activate", "concede", "drop" }.Where(act => Rows(stage).Exists(row => Page(stage).ButtonOf($"op:{Id(row)}:{act}") != null)));
        private static List<TacSimKitTableRow> Parts(JsonNode row, JsonNode frame, JsonNode hulls = null) => TacSimOperationsDesk.PartsOf(Look(row, frame, hulls));

        private static JsonNode Sample => RecordedPortServer.Sample("campaign.json");
        private static JsonNode SampleRow(string state) => Sample["operations"]["rows"].AsArray().First(row => row.Str("state") == state && row["terms"].IsObject).Clone();
        private static void Put(JsonNode row, string key, string json) => row[key] = JsonNode.Parse(json);

        // ---- The list ---------------------------------------------------------------------------------------------------

        [Test]
        public void TheListHasEachOperationInTheOrderOfTheServer_AndNoneIsOpen() => With(stage =>
        {
            CollectionAssert.AreEqual(Rows(stage).Select(row => $"op:{Id(row)}"), Page(stage).List.Table.Standing.Select(row => row.Key));
            Assert.AreEqual($"{Campaign(stage).Long("live_count")} of {Campaign(stage).Long("max_live")} of your own that may be open", ((ITacSimDeskPage)Page(stage)).Line);
            Assert.IsNull(Page(stage).ButtonOf(TacSimOperationsDesk.TermId));
            StringAssert.DoesNotContain("Activate", Page(stage).Words);
            StringAssert.Contains("yours first, then those whose plan you read, then notices", stage.Words.ToLowerInvariant());
        });

        [Test]
        public void StaffHaveNoLimit_AndNothingIsCountedThatNobodySaid()
        {
            Assert.AreEqual("1 of your own is open", TacSimOperationsDesk.HowMany(JsonNode.Parse(@"{""live_count"":1,""max_live"":null}")));
            Assert.AreEqual("3 of your own are open", TacSimOperationsDesk.HowMany(JsonNode.Parse(@"{""live_count"":3,""max_live"":null}")));
            foreach (string frame in new[] { "{}", @"{""live_count"":3}", @"{""max_live"":32}" }) Assert.IsNull(TacSimOperationsDesk.HowMany(JsonNode.Parse(frame)), frame);
            Assert.IsNull(TacSimOperationsDesk.HowMany(null));
        }

        [Test]
        public void OneThatIsDeclared_HasNoCountdown()
        {
            var row = SampleRow("declared");
            long notice = row.Long("opens_ic") - row.Long("notice_ic");
            Assert.AreEqual(28 * 86_400, notice);
            string Says(double passed) => TacSimOperationsDesk.TimesOf(row, Sample, passed);
            string Short(double passed) => TacSimOperationsDesk.ShortTimesOf(row, Sample, passed);
            Assert.AreEqual("Once it is activated, the window opens after 1 d 4 h (28 game days) and stays open for 1 h 00 min (24 game hours).", Says(0));
            Assert.AreEqual(Says(0), Says(86_400), "the time that runs is none of its");
            Assert.AreEqual(("not activated", "not activated"), (Short(0), Short(86_400)));
        }

        [Test]
        public void FromTheActivationOn_TheTimesRun()
        {
            var row = SampleRow("activated");
            string Says(double passed) => TacSimOperationsDesk.TimesOf(row, Sample, passed);
            string Short(double passed) => TacSimOperationsDesk.ShortTimesOf(row, Sample, passed);
            Assert.AreEqual("The window opens in 1 d 4 h (28.0 game days) and closes in 1 d 5 h (29.0 game days).", Says(0));
            Assert.AreEqual("opens in 1 d 4 h (28.0 game days)", Short(0));
            Assert.AreEqual("The window opens in 1 d 3 h (27.0 game days) and closes in 1 d 4 h (28.0 game days).", Says(86_400));
            Put(row, "state", @"""running""");
            Assert.AreEqual("The window closes in 1 h 00 min (1.0 game days).", Says(28 * 86_400));
            Assert.AreEqual("closes in 1 h 00 min (1.0 game days)", Short(28 * 86_400));
            Assert.AreEqual("the time of its window is over", Short(30 * 86_400));
            Assert.AreEqual("The time of the window is over.", Says(30 * 86_400));
            Put(row, "state", @"""aborted""");
            Assert.IsNull(Says(0));
            Assert.IsNull(Short(0));
            Put(row, "state", @"""resolved""");
            Assert.AreEqual("The window was set to close before now.", Says(30 * 86_400));
            Assert.AreEqual(("set to open in 1 d 4 h (28.0 game days)", "set to close in 1 h 00 min (1.0 game days)", "was set to close before now"), (Short(0), Short(28 * 86_400), Short(30 * 86_400)), "nobody says that it still does");
            Put(row, "opens_ic", "null");
            Assert.AreEqual(("When the window opens and closes is unknown.", "its times are unknown"), (Says(0), Short(0)));
        }

        [TestCase("declared", "declared", TacSimKitTone.Plain)]
        [TestCase("activated", "notice runs", TacSimKitTone.Plain)]
        [TestCase("running", "window open", TacSimKitTone.Live)]
        [TestCase("resolving", "being settled", TacSimKitTone.Plain)]
        [TestCase("resolved", "over", TacSimKitTone.Plain)]
        [TestCase("aborted", "called off", TacSimKitTone.Plain)]
        [TestCase("new word", "unknown", TacSimKitTone.Open)]
        public void EachStateHasItsPill(string state, string word, TacSimKitTone tone)
        {
            var row = SampleRow("declared");
            Put(row, "state", $"\"{state}\"");
            Assert.AreEqual((word, tone), TacSimOperationsDesk.StateOf(row));
            Assert.AreEqual((word, tone), InList(row, Sample).Body.Last().Tag);
        }

        [Test]
        public void ANotice_HasNoState_AndSaysWhatItDoesNotTell() => With(stage =>
        {
            var hidden = Rows(stage).First(row => row.Str("lens") == "notice" && row["declarer"].IsNull);
            Open(stage, hidden);
            StringAssert.Contains("Who declared it is not disclosed.", RowOf(stage, "A notice | Operation " + Id(hidden)));
            StringAssert.Contains("The window is set to open in ", Page(stage).Words);
            StringAssert.Contains("You read its notice alone, which does not say whether it has begun, was called off or is over.", Page(stage).Words);
            Assert.AreEqual(((string, TacSimKitTone)?)null, TacSimOperationsDesk.StateOf(hidden));
            Assert.IsFalse(InList(hidden, Campaign(stage)).Body.Any(cell => cell.Tag != null));
            Assert.AreEqual(1, Parts(hidden, Campaign(stage)).Count);
            Assert.IsFalse(Page(stage).Card.Root.gameObject.activeSelf);
            Assert.IsEmpty(StateActs(stage));
            Assert.IsNull(Page(stage).ButtonOf(TacSimOperationsDesk.AddId));
        });

        [Test]
        public void AStoppedOneSaysSo_WithTheServersWordsWhole()
        {
            var row = SampleRow("activated");
            Put(row, "paused_text", @"""unfunded: the account is closed""");
            Assert.AreEqual("It has stopped, and staff know of it: unfunded: the account is closed", TacSimOperationsDesk.StoppedWords(row));
            CollectionAssert.IsSubsetOf(new[] { "It has stopped" }, InList(row, Sample).Body.Select(cell => cell.Words));
            Assert.AreEqual("notice runs", TacSimOperationsDesk.StateOf(row).Value.Word);
            row.AsObject().Remove("paused_text");
            Assert.AreEqual("Whether it has stopped is unknown.", TacSimOperationsDesk.StoppedWords(row));
        }

        // ---- The open one -----------------------------------------------------------------------------------------------

        [Test]
        public void TheOpenOneHasItsTenTerms_ItsUnitsAndItsActs_AndAnotherPressClosesIt() => With(stage =>
        {
            var own = Own(stage);
            string key = $"op:{Id(own)}";
            Open(stage, own);
            CollectionAssert.AreEqual(new[] { "objective", "kind", "targets", "stakes", "bond", "sides", "defenders", "readers", "notice", "window" }.Select(term => $"{key}:{term}"),
                Page(stage).Parts.Table.Standing.Select(row => row.Key).Take(10));
            Assert.AreEqual("Notice | 1 d 4 h (28 game days)", RowOf(stage, "Notice |"));
            Assert.AreEqual("Window | 1 h 00 min (24 game hours)", RowOf(stage, "Window |"));
            var bond = own["terms"]["bond"];
            Assert.AreEqual($"Bond | {bond.Str("amount_text")} on account #{bond.Long("account_id")}, not reserved yet; it goes to Dan ({bond["forfeit_to"].Str("id")}), account #{bond.Long("forfeit_account_id")}, if the operation fails", RowOf(stage, "Bond |"));
            StringAssert.Contains("2 in it, 2 of them yours", RowOf(stage, "Units |"));
            foreach (var unit in own["units"].AsArray()) Assert.AreEqual($"Yours | {unit.Str("name")} ({unit.Str("id")}) | Take out", RowOf(stage, $"Yours | {unit.Str("name")}"));
            Open(stage, own);
            Assert.AreEqual(Rows(stage).Count, Page(stage).List.Table.Shown.Count);
            Assert.IsFalse(Page(stage).Parts.Table.Shown.Count > 0 && Page(stage).Words.Contains("Legal targets"));
        });

        [TestCase("declared", "true", "Activate,Drop", true, true)]
        [TestCase("activated", "false", "Concede", false, true)]
        [TestCase("running", "true", "Concede,Drop", false, true)]
        [TestCase("resolving", "false", "", false, false)]
        [TestCase("resolved", "true", "", false, false)]
        [TestCase("aborted", "true", "", false, false)]
        [TestCase("new word", "true", "Activate,Concede,Drop", true, true)]
        public void EachStateHasItsActs(string state, string canDrop, string acts, bool takesTerms, bool takesUnits)
        {
            var row = SampleRow("declared");
            Put(row, "state", $"\"{state}\"");
            Put(row, "can_drop", canDrop);
            Put(row, "can_amend", "false");
            Assert.AreEqual((acts, takesTerms, takesUnits), (string.Join(",", TacSimOperationsDesk.StateActsOf(row).Select(act => act.Label)), TacSimOperationsDesk.TakesTerms(row), TacSimOperationsDesk.TakesUnits(row)));
        }

        [Test]
        public void EachActSaysWhatBecomesOfTheBond()
        {
            var row = SampleRow("declared");
            string Names(int act) => TacSimOperationsDesk.StateActsOf(row)[act].Names;
            Assert.AreEqual(@"activates ""hold the refinery"" and freezes its terms. 400 on account #1 is reserved as its bond, and it goes to Dan (#4), account #2, if the operation fails. If the account needs a signature, this only asks for it, and the operation stays declared.", Names(0));
            Assert.AreEqual(@"drops ""hold the refinery"" for good. Nothing is reserved yet.", Names(1));
            Put(row["terms"], "bond", "null");
            Put(row, "bond_state", @"""none""");
            Assert.AreEqual(@"activates ""hold the refinery"" and freezes its terms. It has no bond, so nothing is reserved.", Names(0));
            Assert.AreEqual(@"drops ""hold the refinery"" for good.", Names(1));
            row = SampleRow("activated");
            Assert.AreEqual(@"concedes ""hold the refinery"" as failed. Its bond is 250 on account #1, and it comes back also when the operation fails.", Names(0));
            Put(row, "can_drop", "true");
            Assert.AreEqual(@"drops ""hold the refinery"" for good. Its bond comes back.", Names(1));
            Put(row["terms"]["bond"], "hold_id", "null");
            Assert.AreEqual(@"drops ""hold the refinery"" for good. Its bond is not held any more.", Names(1));
        }

        [Test]
        public void NobodyAgreesToABondThatTheServerDidNotTellWhole()
        {
            foreach (string key in new[] { "amount_text", "account_id", "forfeit_account_id" })
            {
                var row = SampleRow("declared");
                row["terms"]["bond"].AsObject().Remove(key);
                var acts = TacSimOperationsDesk.StateActsOf(row);
                Assert.AreEqual(("The server did not say all of its terms.", false, true), (acts[0].Reason, acts[0].IsOn, acts[1].IsOn), key);
            }
        }

        [Test]
        public void DroppingTakesASecondPress_WhichIsForThisOneAlone() => With(stage =>
        {
            var own = Own(stage);
            Open(stage, own);
            string drop = $"op:{Id(own)}:drop";
            Press(stage, drop);
            CollectionAssert.IsEmpty(stage.Server.Commands);
            StringAssert.Contains(@"Press again to send: drops ""hold the refinery"" for good. Nothing is reserved yet.", Page(stage).Words);
            StringAssert.Contains("Confirm drop", Page(stage).Words);
            Press(stage, drop);
            CollectionAssert.AreEqual(new[] { $"@op/resolve op{Id(own)}=abort" }, stage.Server.Commands);
        });

        [Test]
        public void ATurnToAnotherOneDropsAFirstPress() => With(stage =>
        {
            var own = Own(stage);
            Open(stage, own);
            Press(stage, $"op:{Id(own)}:drop");
            Open(stage, In(stage, "activated"));
            Open(stage, own);
            Press(stage, $"op:{Id(own)}:drop");
            CollectionAssert.IsEmpty(stage.Server.Commands);
        });

        [Test]
        public void AUnitIsTakenOutOnTheSecondPress() => With(stage =>
        {
            var own = Own(stage);
            Open(stage, own);
            var unit = own["units"][0];
            string id = $"op:{Id(own)}:out:{unit.Str("id")}";
            Press(stage, id);
            StringAssert.Contains($@"Press again to send: takes {unit.Str("name")} out of ""hold the refinery"".", Page(stage).Words);
            Press(stage, id);
            CollectionAssert.AreEqual(new[] { $"@op/withdraw op{Id(own)}={unit.Str("id")}" }, stage.Server.Commands);
        });

        [Test]
        public void TheShipIsAddedByItsName_AndTheButtonIsGoneWhenItIsInOrHasNoCaptain()
        {
            var row = SampleRow("activated");
            JsonNode Hulls(string captain) => JsonNode.Parse($@"{{""rows"":[{{""hull_id"":""#200"",""hull_name"":""Salt Moth"",""is_commanded"":true,""is_captain"":{captain}}}]}}");
            TacSimKitTableRow Units(JsonNode hulls) => Parts(row, Sample, hulls).Single(one => one.Key.EndsWith(":units"));
            var add = Units(Hulls("true")).Acts.Single();
            Assert.AreEqual(("Add the Salt Moth", $"@op/join op{Id(row)}=#200", true), (add.Label, add.Command, add.Names == null));
            var none = Units(Hulls("false"));
            Assert.AreEqual((0, "The Salt Moth has no captain now. File a passage for the ship, and you can add it until it docks."), (none.Acts.Length, none.Under));
            Put(row, "units", @"[{""id"":""#200"",""name"":""Salt Moth""}]");
            Assert.AreEqual((0, true), (Units(Hulls("true")).Acts.Length, Units(Hulls("true")).Under == null));
        }

        [Test]
        public void SomebodyElsesPlan_HasNoActs_AndSaysWhoReadsTheRest()
        {
            var row = Sample["operations"]["rows"].AsArray().First(one => one.Str("lens") == "plan" && one["terms"].IsNull);
            var table = Parts(row, Sample);
            CollectionAssert.IsEmpty(table.SelectMany(one => one.Acts ?? new TacSimAct[0]));
            Assert.IsTrue(table.Exists(one => one.Says == "Only its declarer and staff read its other terms."));
            Assert.IsNull(TacSimOperationsDesk.ChangeableIn(BookFeed.List(row), Id(row)));
        }

        // ---- The forms --------------------------------------------------------------------------------------------------

        [Test]
        public void TheObjectiveGoesOutOnce_AndItsBoxIsEmptyWhenTheListHasIt() => With(stage =>
        {
            var page = Page(stage);
            Assert.AreEqual(TacSimKitState.Off, page.ButtonOf(TacSimOperationsDesk.DeclareId).State);
            page.Objective.Input.text = "a = b";
            StringAssert.Contains(TacSimOperationsDesk.NoEqualSign, page.Words);
            page.Objective.Input.text = "Secure the relay";
            Press(stage, TacSimOperationsDesk.DeclareId);
            Assert.Throws<InvalidOperationException>(() => Press(stage, TacSimOperationsDesk.DeclareId));
            CollectionAssert.AreEqual(new[] { "@op/declare Secure the relay" }, stage.Server.Commands);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("Secure the relay", page.Objective.Input.text, "the server took nothing");
            Press(stage, TacSimOperationsDesk.DeclareId);
            var taken = Own(stage).Clone();
            Put(taken, "id", "77");
            Put(taken, "objective", @"""Secure the relay""");
            Campaign(stage)["operations"]["rows"].Add(taken);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(string.Empty, page.Objective.Input.text);
        });

        [Test]
        public void ARefusalOfTheServer_StandsUnderTheField() => With(stage =>
        {
            Page(stage).Objective.Input.text = "Secure the relay";
            Press(stage, TacSimOperationsDesk.DeclareId);
            stage.Hud.Works.Hear(TacSimLogLine.OfServer("error", "Wait before you declare another.", "Wait before you declare another."));
            StringAssert.Contains("Wait before you declare another.", Page(stage).Words);
            Page(stage).Objective.Input.text = "Secure the yard";
            StringAssert.DoesNotContain("Wait before you declare another.", Page(stage).Words, "it was said of other words");
        });

        /// <summary>What the server has against a change of one operation is not about the next one, nor about another term or another unit.</summary>
        [Test]
        public void ARefusedChange_IsNotSaidOfAnotherOne() => With(stage =>
        {
            const string why = "Those terms are frozen.";
            var page = Page(stage);
            var own = Own(stage);
            void Refused(string act, string words, TacSimKitField field)
            {
                field.Input.text = words;
                Press(stage, act);
                stage.Hud.Works.Hear(TacSimLogLine.OfServer("error", why, why));
                StringAssert.Contains(why, page.Words);
            }
            Open(stage, own);
            page.PickTerm("bond");
            page.PickWho(TacSimOperationPicks.ByNumber);
            Refused(TacSimOperationsDesk.TermId, "1:500", page.Value);
            page.PickTerm("bond");
            StringAssert.Contains(why, page.Words, "the same one");
            page.PickWho("43");
            StringAssert.DoesNotContain(why, page.Words);
            page.PickTerm("notice");
            StringAssert.DoesNotContain(why, page.Words);
            stage.Pass(ScreenStage.SettleMs);
            Refused(TacSimOperationsDesk.TermId, "30", page.Value);
            stage.PressNamed($"{TacSimOperationsView.HoursName}_game");
            StringAssert.DoesNotContain(why, page.Words);
            stage.Pass(ScreenStage.SettleMs);
            Units(stage);
            Refused(TacSimOperationsDesk.AddId, "77", page.Unit);
            page.Unit.Input.text = "78";
            StringAssert.DoesNotContain(why, page.Words);
            stage.Pass(ScreenStage.SettleMs);
            Refused(TacSimOperationsDesk.AddId, "77", page.Unit);
            page.Turn(Id(own));
            page.Turn(Id(own));
            StringAssert.DoesNotContain(why, page.Words);
        });

        [Test]
        public void TheSixteenEntriesStand_AndOneThatClearsHasNoBox() => With(stage =>
        {
            var page = Page(stage);
            var own = Own(stage);
            Open(stage, own);
            Assert.AreEqual(16, TacSimOperationsDesk.TermPicks().Count);
            Assert.IsFalse(page.Value.Root.gameObject.activeSelf);
            page.PickTerm("bond");
            Assert.IsFalse(page.Value.Root.gameObject.activeSelf, "a box first");
            page.PickWho(TacSimOperationPicks.ByNumber);
            StringAssert.Contains("It takes: <your account number>:<amount in the smallest unit>, or none.", page.Words);
            page.Value.Input.text = "1:500";
            page.PickTerm("defender");
            page.PickWho(TacSimOperationPicks.ByNumber);
            Assert.AreEqual(string.Empty, page.Value.Input.text, "the words for one term do not go to another");
            page.PickTerm("defenders");
            Assert.IsFalse(page.Value.Root.gameObject.activeSelf);
            Press(stage, TacSimOperationsDesk.TermId);
            stage.Pass(ScreenStage.SettleMs);
            page.PickTerm("bond");
            page.PickWho(TacSimOperationPicks.ByNumber);
            page.Value.Input.text = "1:500";
            Press(stage, TacSimOperationsDesk.TermId);
            CollectionAssert.AreEqual(new[] { $"@op/terms op{Id(own)}/defenders=none", $"@op/terms op{Id(own)}/bond=1:500" }, stage.Server.Commands);
        });

        [Test]
        public void TheRowOfTheTermIsMarked() => With(stage =>
        {
            var own = Own(stage);
            Open(stage, own);
            string Marked() => string.Join(",", TacSimOperationsDesk.PartsOf(new TacSimOperationsLook { Operations = Campaign(stage)["operations"], Frame = Campaign(stage), Open = Id(own), Term = Page(stage).Card.Field }).Where(row => row.IsPicked).Select(row => row.Key));
            Assert.AreEqual(string.Empty, Marked());
            Page(stage).PickTerm("bond.forfeit");
            Assert.AreEqual($"op:{Id(own)}:bond", Marked());
            Units(stage);
            Assert.AreEqual(string.Empty, Marked(), "the units are no term");
            Wait();
            Page(stage).Parts.Table.OpenOf($"op:{Id(own)}:sides").onClick.Invoke();
            Assert.AreEqual(("side", $"op:{Id(own)}:sides"), (Page(stage).Card.Field, Marked()), "its first entry, in the other half of the card");
        });

        [Test]
        public void ATimeIsTypedInRealHoursOrGameDays_AndGoesOutInGameHours() => With(stage =>
        {
            var page = Page(stage);
            var own = Own(stage);
            Open(stage, own);
            page.PickTerm("notice");
            StringAssert.Contains("1 d 4 h to 3 d 12 h (28 to 84 game days)", page.Words);
            page.Value.Input.text = "30";
            StringAssert.Contains("1 d 6 h (30 game days).", page.Words, "real hours, until the player picks game days");
            Press(stage, TacSimOperationsDesk.TermId);
            stage.Pass(ScreenStage.SettleMs);
            page.PickTerm("window");
            stage.PressNamed($"{TacSimOperationsView.HoursName}_game");
            page.Value.Input.text = "1.5";
            StringAssert.Contains("1 h 30 min (36 game hours).", page.Words);
            Press(stage, TacSimOperationsDesk.TermId);
            CollectionAssert.AreEqual(new[] { $"@op/terms op{Id(own)}/notice=720", $"@op/terms op{Id(own)}/window=36" }, stage.Server.Commands);
        });

        [TestCase("1", true, 24L)]
        [TestCase("0.5", true, 12L)]
        [TestCase("2", false, 48L)]
        [TestCase("0.01", true, null)]
        [TestCase("0", false, null)]
        [TestCase("-3", false, null)]
        [TestCase("a day", false, null)]
        [TestCase("", false, null)]
        public void OnlyWholeGameHoursAreATime(string typed, bool isReal, long? hours) => Assert.AreEqual(hours, TacSimOperationsDesk.GameHours(typed, isReal));

        [Test]
        public void TheBoundsOfTheNotice_AreThoseOfTheServer()
        {
            string rust = ShippedLane.Rust("mush-campaign/src/record.rs");
            long Of(string name) => Regex.Match(rust, $@"pub const {name}: \w+ = ([^;]+);").Groups[1].Value.Split('*').Aggregate(1L, (product, one) => product * long.Parse(one.Replace("_", string.Empty).Trim()));
            Assert.AreEqual((TacSimOperationsDesk.LeastNoticeHours * 3_600L, TacSimOperationsDesk.MostNoticeHours * 3_600L, (long)TacSimOperationsDesk.MostLetters),
                (Of("OPERATION_NOTICE_MIN"), Of("OPERATION_NOTICE_MAX"), Of("MAX_OBJECTIVE_BYTES")));
        }

        [Test]
        public void AUnitIsMovedByItsNumber_OrByAShipOfTheList() => With(stage =>
        {
            var page = Page(stage);
            var own = Own(stage);
            Open(stage, own);
            Units(stage);
            Assert.AreEqual((TacSimKitState.Off, TacSimKitState.Off), (page.ButtonOf(TacSimOperationsDesk.AddId).State, page.ButtonOf(TacSimOperationsDesk.TakeId).State));
            stage.PressNamed($"{TacSimOperationsView.ShipList}_Box");
            Assert.IsTrue(page.Ships.IsOpen);
            string ship = stage.Server.Frames["port.fleet"]["hulls"]["rows"][0].Str("hull_id");
            stage.PressNamed($"{TacSimOperationsView.ShipList}_{ship}");
            Assert.AreEqual(ship, page.Unit.Input.text);
            Press(stage, TacSimOperationsDesk.AddId);
            stage.Pass(ScreenStage.SettleMs);
            page.Unit.Input.text = "88";
            Press(stage, TacSimOperationsDesk.TakeId);
            Assert.AreEqual(1, stage.Server.Commands.Count);
            StringAssert.Contains(@"Press again to send: takes unit #88 out of ""hold the refinery"".", page.Words);
            Press(stage, TacSimOperationsDesk.TakeId);
            CollectionAssert.AreEqual(new[] { $"@op/join op{Id(own)}={ship}", $"@op/withdraw op{Id(own)}=#88" }, stage.Server.Commands);
        });

        [Test]
        public void TheTermsOfOneThatIsActivatedAreFrozen_AndItsUnitsAreNot() => With(stage =>
        {
            Open(stage, In(stage, "activated"));
            Assert.IsNull(Page(stage).ButtonOf(TacSimOperationsDesk.TermId));
            Assert.IsNotNull(Page(stage).ButtonOf(TacSimOperationsDesk.AddId));
            Open(stage, In(stage, "resolving"));
            Assert.IsNull(Page(stage).ButtonOf(TacSimOperationsDesk.AddId));
            Assert.IsNull(Page(stage).ButtonOf(TacSimOperationsDesk.TakeId), "the server allows nobody to take one out now");
            StringAssert.Contains("Still to be settled | 3 parts of it", string.Join("\n", Page(stage).Parts.Table.Shown));
        });

        // ---- The page ---------------------------------------------------------------------------------------------------

        [Test]
        public void EscClosesTheList_AndAnotherSectionClosesTheFeeds() => With(stage =>
        {
            Open(stage, Own(stage));
            stage.PressNamed($"{TacSimOperationsView.TermList}_Box");
            Assert.IsTrue(Page(stage).Terms.IsOpen);
            Assert.IsTrue(stage.Hud.Works.Leaves());
            Assert.IsFalse(Page(stage).Terms.IsOpen);
            stage.Hud.OpenWorks(TacSimWorksSection.Refining);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Asked.Clear();
            stage.Server.Change("campaign/operations");
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.IsEmpty(stage.Server.Asked.Where(ask => ask.StartsWith("campaign")));
        });

        [Test]
        public void AnotherCharacterFindsNothingOfTheLastOne() => With(stage =>
        {
            Page(stage).Objective.Input.text = "Secure the relay";
            Open(stage, Own(stage));
            Page(stage).PickTerm("objective");
            Page(stage).Value.Input.text = "of the last one";
            Units(stage);
            Page(stage).Unit.Input.text = "#88";
            stage.Hud.Works.Reset();
            stage.Hud.Works.Turn(TacSimWorksSection.Operations);
            stage.Hud.Works.Draw();
            Assert.AreEqual((string.Empty, string.Empty, string.Empty, (string)null), (Page(stage).Objective.Input.text, Page(stage).Unit.Input.text, Page(stage).Value.Input.text, Page(stage).Card.Field));
            Assert.IsNull(Page(stage).ButtonOf(TacSimOperationsDesk.TermId));
        });

        [Test]
        public void TheOperationsAreReadAgainWhenTheShipOrTheMoneyHasChanged() => With(stage =>
        {
            stage.Server.Asked.Clear();
            stage.Server.Change("port.fleet/hulls");
            stage.Hud.Works.Follow();
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Follow();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(1, stage.Server.Asked.Count(ask => ask.StartsWith("campaign")));
        });

        /// <summary>Without the engine a part has its place either as its corners or as the point that it hangs from.</summary>
        private static (float Left, float Top, float Right, float Foot) PlaceOf(RectTransform part) => part.offsetMax.x > 0f ? (part.offsetMin.x, -part.offsetMax.y, part.offsetMax.x, -part.offsetMin.y) :
            (part.anchoredPosition.x, -part.anchoredPosition.y, part.anchoredPosition.x + part.sizeDelta.x, part.sizeDelta.y - part.anchoredPosition.y);

        /// <summary>The size of the page at 1600x900 with the band of the quest.</summary>
        private static void DrawAt575(ScreenStage stage) => Page(stage).Draw(new Vector2(850f, 575f));

        [Test]
        public void TheHeadOfTheOpenOneStands_WhileItsTermsScroll() => With(stage =>
        {
            Open(stage, Own(stage));
            var page = Page(stage);
            DrawAt575(stage);
            var head = page.List.Table.Standing.First();
            page.Parts.Show($"op:{Id(Own(stage))}:unit:#8");
            Assert.Greater(page.Parts.Down, 0f);
            DrawAt575(stage);
            Assert.Greater(page.Parts.Down, 0f);
            Assert.AreEqual(0f, page.List.Down);
            Assert.AreEqual(head, page.List.Table.Standing.First());
            StringAssert.Contains("Once it is activated, the window opens after", page.Words);
            // The title is no part of what scrolls.
            var title = stage.Hud.Terminal.Root.GetComponentsInChildren<UnityEngine.UI.Text>().Single(text => text.fontSize == 20 && text.text == "hold the refinery");
            Assert.AreEqual(0f, title.rectTransform.anchoredPosition.y);
        });

        /// <summary>The list gets shorter with the button under it, and the player has just pressed the last row.</summary>
        [Test]
        public void TheRowOfTheOpenOne_StaysInSight() => With(stage =>
        {
            DrawAt575(stage);
            Page(stage).Turn("5");
            Page(stage).List.ToTop();
            Page(stage).Turn("5");
            Page(stage).Turn("5");
            DrawAt575(stage);
            var last = Page(stage).List.Table.Standing.Last();
            Assert.AreEqual("op:5", last.Key);
            Assert.Greater(last.Top + last.Height, 575f - 42f, "else this proves nothing");
            Assert.Greater(Page(stage).List.Down, 0f);
        });

        /// <summary>The state stands under the time, with a little air between them, and the row has that height too.</summary>
        [Test]
        public void TheStateInTheList_HasAirOverIt() => With(stage =>
        {
            var row = stage.Hud.Terminal.Root.GetComponentsInChildren<RectTransform>().First(part => part.name == $"op:{Id(Own(stage))}");
            var words = row.GetComponentsInChildren<UnityEngine.UI.Text>().First(text => text.text == "Not activated").rectTransform;
            var tag = row.GetComponentsInChildren<RectTransform>().First(part => part.name == "Tag");
            // Without an engine only the one of the two is set by which a part was put in its place.
            float Top(RectTransform part) => -(part.offsetMin != part.offsetMax ? part.offsetMax.y : part.anchoredPosition.y);
            Assert.AreSame(words.parent, tag.parent);
            Assert.AreEqual(4f, Top(tag) - Top(words) - 16f);
            var stands = Page(stage).List.Table.Standing.First(one => one.Key == row.name);
            Assert.AreEqual(9f, stands.Height - Top(tag) - TacSimKitTag.Height, "the row has that height too");
        });

        [Test]
        public void Concede_GoesOutOnTheSecondPress() => With(stage =>
        {
            var own = Own(stage);
            string id = $"op:{Id(own)}:concede";
            Open(stage, own);
            Press(stage, id);
            CollectionAssert.IsEmpty(stage.Server.Commands);
            StringAssert.Contains("Press again to send: concedes", Page(stage).Words);
            Press(stage, id);
            stage.Pass(1d);
            CollectionAssert.AreEqual(new[] { $"@op/resolve op{Id(own)}=failure" }, stage.Server.Commands);
        }, stage =>
        {
            var own = Own(stage);
            Put(own, "state", "\"activated\"");
            (own["can_concede"], own["concede_blocked_text"]) = (JsonNode.FromBool(true), JsonNode.Null);
        });

        /// <summary>An answer that may be out of date is said once. The open operation stays, to read, to pick and to type go on, and nothing goes out until there is news.</summary>
        [Test]
        public void AnOldAnswerIsSaidOnce_TheOpenOneStays_AndNoActGoesOut() => With(stage =>
        {
            var own = Own(stage);
            Open(stage, own);
            string[] foot = { $"op:{Id(own)}:activate", $"op:{Id(own)}:drop" };
            void Read(string refusal)
            {
                stage.Server.Refusal = refusal;
                Page(stage).Ask();
                stage.Pass(ScreenStage.SettleMs);
                stage.Hud.Works.Draw();
            }
            void Are(TacSimKitState state)
            {
                Page(stage).PickTerm("window");
                Page(stage).Value.Input.text = "3";
                foreach (string id in foot.Append(TacSimOperationsDesk.TermId)) Assert.AreEqual(state, Page(stage).ButtonOf(id).State, id);
                Units(stage);
                Page(stage).Unit.Input.text = "88";
                foreach (string id in new[] { TacSimOperationsDesk.AddId, TacSimOperationsDesk.TakeId }) Assert.AreEqual(state, Page(stage).ButtonOf(id).State, id);
            }
            Are(TacSimKitState.Rest);
            Read("Wait a moment.");
            Assert.AreEqual(1, Regex.Matches(Page(stage).Words, "This may be out of date").Count, Page(stage).Words);
            Assert.AreEqual(1, Regex.Matches(Page(stage).Words, TacSimKitList.TryAgain).Count, Page(stage).Words);
            Are(TacSimKitState.Off);
            // The form for a new one comes back, and its words wait too.
            Press(stage, TacSimOperationsView.NewId);
            Page(stage).Objective.Input.text = "hold the ice";
            Assert.AreEqual(TacSimKitState.Off, Page(stage).ButtonOf(TacSimOperationsDesk.DeclareId).State);
            Read(null);
            Assert.AreEqual(TacSimKitState.Rest, Page(stage).ButtonOf(TacSimOperationsDesk.DeclareId).State);
            Open(stage, Own(stage));
            Are(TacSimKitState.Rest);
        });

        [Test]
        public void TheRowOfAPickedTerm_ComesIntoView() => With(stage =>
        {
            Open(stage, Own(stage));
            DrawAt575(stage);
            Page(stage).PickTerm("window");
            Assert.Greater(Page(stage).Parts.Down, 0f);
            // With a field more the card is higher, and the terms have less room.
            Page(stage).PickTerm("bond");
            Page(stage).PickWho("43");
            Page(stage).Parts.ToTop();
            Page(stage).PickWho(TacSimOperationPicks.ByNumber);
            Assert.Greater(Page(stage).Parts.Down, 0f);
        });

        [TestCase("declared", "activate,drop", "both")]
        [TestCase("activated", "concede", "units")]
        [TestCase("running", "concede", "units")]
        [TestCase("resolving", "", "")]
        [TestCase("resolved", "", "")]
        [TestCase("aborted", "", "")]
        [TestCase("new word", "activate,concede,drop", "both")]
        public void EachStateHasItsFootAndItsCard(string state, string acts, string card) => With(stage =>
        {
            var own = Own(stage);
            Open(stage, own);
            var page = Page(stage);
            Assert.AreEqual(acts, StateActs(stage));
            bool on = page.Card.Root.gameObject.activeSelf;
            bool segments = stage.Hud.Terminal.Root.GetComponentsInChildren<RectTransform>().Any(part => part.name == TacSimOperationCard.SegmentsName);
            Assert.AreEqual(card, !on ? string.Empty : segments ? "both" : page.ButtonOf(TacSimOperationsDesk.AddId) != null ? "units" : "terms");
        }, stage =>
        {
            var row = Own(stage);
            Put(row, "state", $"\"{state}\"");
            Put(row, "can_drop", state == "declared" || state == "new word" ? "true" : "false");
            Put(row, "can_amend", state == "declared" ? "true" : "false");
            Put(row, "can_withdraw", state == "resolving" ? "false" : "true");
            Put(row, "pending_count", state == "resolving" ? "2" : "null");
        });

        /// <summary>The server can still allow it, and then the card is there for that alone.</summary>
        [Test]
        public void WhileItIsSettled_AUnitCanBeTakenOutWhenTheServerSaysSo() => With(stage =>
        {
            Open(stage, Own(stage));
            Assert.AreEqual((false, true), (Page(stage).ButtonOf(TacSimOperationsDesk.AddId) != null, Page(stage).ButtonOf(TacSimOperationsDesk.TakeId) != null));
        }, stage =>
        {
            Put(Own(stage), "state", @"""resolving""");
            Put(Own(stage), "can_amend", "false");
        });

        [Test]
        public void TheActsThatEndOne_StandAtTheRight_AndTheButtonsDoNotMoveAtThePress() => With(stage =>
        {
            string id = Id(Own(stage));
            Open(stage, Own(stage));
            DrawAt575(stage);
            var page = Page(stage);
            RectTransform Of(string act) => page.ButtonOf($"op:{id}:{act}").Root;
            Assert.AreEqual((TacSimOperationsView.DetailAt, 850f), (PlaceOf(Of("activate")).Left, PlaceOf(Of("drop")).Right));
            Assert.AreEqual(TacSimKitKind.Destructive, page.ButtonOf($"op:{id}:drop").Kind);
            var (activate, drop) = (PlaceOf(Of("activate")), PlaceOf(Of("drop")));
            Wait();
            stage.PressAct($"op:{id}:activate");
            DrawAt575(stage);
            Assert.AreEqual(TacSimKitState.Armed, page.ButtonOf($"op:{id}:activate").State);
            Assert.AreEqual((activate, drop), (PlaceOf(Of("activate")), PlaceOf(Of("drop"))));
            StringAssert.Contains("it goes to Dan (#4), account #2, if the operation fails. If the account needs a signature, this only asks for it, and the operation stays declared.", page.Words);
        });

        /// <summary>A very long name makes a long sentence. The card gives way then, and comes back as it was.</summary>
        [Test]
        public void ALongSentenceOfTheFoot_TakesTheRoomOfTheCard_AndGivesItBack() => With(stage =>
        {
            string id = Id(Own(stage));
            Open(stage, Own(stage));
            var page = Page(stage);
            page.PickTerm("side");
            page.Value.Input.text = "ally";
            DrawAt575(stage);
            Assert.IsTrue(page.Card.Root.gameObject.activeSelf);
            Wait();
            stage.PressAct($"op:{id}:activate");
            DrawAt575(stage);
            Assert.IsFalse(page.Card.Root.gameObject.activeSelf);
            Assert.GreaterOrEqual(PlaceOf(page.ButtonOf($"op:{id}:activate").Root).Foot, 500f);
            TacSimSecondPress.DropWaiting();
            DrawAt575(stage);
            Assert.AreEqual((true, "ally", "side"), (page.Card.Root.gameObject.activeSelf, page.Value.Input.text, page.Card.Field));
        }, stage => Put(Own(stage), "objective", "\"" + string.Concat(Enumerable.Repeat("hold it ", 30)).Trim() + "\""));

        [Test]
        public void ALongName_TakesTwoLinesOfTheHead_AndStandsWholeInTheList() => With(stage =>
        {
            Open(stage, Own(stage));
            DrawAt575(stage);
            var title = stage.Hud.Terminal.Root.GetComponentsInChildren<UnityEngine.UI.Text>().Single(text => text.fontSize == 20 && text.text.StartsWith("hold it"));
            Assert.AreEqual((2, true, 52f), (title.text.Split('\n').Length, title.text.EndsWith("…"), title.rectTransform.sizeDelta.y));
            string name = Own(stage).Str("objective");
            StringAssert.StartsWith(name, RowOf(stage, "hold it"));
            StringAssert.Contains(name, RowOf(stage, "Objective |"));
        }, stage => Put(Own(stage), "objective", "\"" + string.Concat(Enumerable.Repeat("hold it ", 30)).Trim() + "\""));

        [Test]
        public void TheFormForANewOne_IsThereWhileNoneIsOpen() => With(stage =>
        {
            var page = Page(stage);
            StringAssert.Contains("Its terms can be changed until you activate it.", page.Words);
            Assert.IsNull(page.ButtonOf(TacSimOperationsView.NewId));
            page.Objective.Input.text = "Secure the relay";
            Open(stage, Own(stage));
            Assert.IsNull(page.ButtonOf(TacSimOperationsDesk.DeclareId));
            Press(stage, TacSimOperationsView.NewId);
            Assert.AreEqual((TacSimKitState.Rest, "Secure the relay"), (page.ButtonOf(TacSimOperationsDesk.DeclareId).State, page.Objective.Input.text));
            Assert.IsFalse(page.Card.Root.gameObject.activeSelf);
            CollectionAssert.IsEmpty(stage.Server.Commands);
        });

        [Test]
        public void WhoMayDeclareNone_ReadsWhy() => With(stage =>
        {
            var page = Page(stage);
            Assert.AreEqual((TacSimKitState.Off, false), (page.ButtonOf(TacSimOperationsDesk.DeclareId).State, page.Objective.Input.interactable));
            StringAssert.Contains("You have 32 operations open.", page.Words);
        }, stage =>
        {
            Put(Campaign(stage), "can_declare", "false");
            Put(Campaign(stage), "declare_blocked_text", @"""You have 32 operations open.""");
        });

        [Test]
        public void KnowingOfNone_LeavesTheFormBesideTheWords() => With(stage =>
        {
            StringAssert.Contains(TacSimOperationsDesk.NoOperations, Page(stage).Words);
            Assert.IsNotNull(Page(stage).ButtonOf(TacSimOperationsDesk.DeclareId));
            StringAssert.DoesNotContain(TacSimOperationsDesk.Order, Page(stage).Words);
        }, stage => Campaign(stage)["operations"] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false}"));

        [TestCase("loading")]
        [TestCase("no answer")]
        [TestCase("refused")]
        public void BeforeTheFirstAnswer_OneListSpeaksForTheWholePage(string what)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "operations" });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            if (what == "refused") stage.Server.Refusal = "Wait a moment.";
            else stage.Server.Silent = true;
            stage.Hud.OpenWorks(TacSimWorksSection.Operations);
            stage.Pass(what == "no answer" ? 12_000 : ScreenStage.SettleMs);
            var page = Page(stage);
            Assert.AreEqual(what == "loading" ? 0 : 1, stage.Hud.Terminal.Root.GetComponentsInChildren<TacSimKitTouch>().Count(touch => touch.On?.Label == TacSimKitList.TryAgain), page.Words);
            Assert.AreEqual(1, Regex.Matches(page.Words, what == "loading" ? "Loading" : what == "refused" ? "Wait a moment" : TacSimKitList.TryAgain).Count);
            Assert.IsNull(page.ButtonOf(TacSimOperationsDesk.DeclareId));
            Assert.IsNull(page.ButtonOf(TacSimOperationsView.NewId));
            Assert.IsFalse(page.Objective.Root.gameObject.activeInHierarchy);
            var list = stage.Hud.Terminal.Root.GetComponentsInChildren<RectTransform>().Single(part => part.name == "OperationsList");
            Assert.AreEqual((0f, 0f, stage.Hud.Works.Host.Size.x, stage.Hud.Works.Host.Size.y), PlaceOf(list));
        }

        [Test]
        public void ALostConnection_IsSaidOnce_AndEveryActThatSendsIsOff() => With(stage =>
        {
            Open(stage, Own(stage));
            var page = Page(stage);
            page.PickTerm("sides");
            stage.SetConnection(MushWsConnectionState.Reconnecting, 5d);
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Draw();
            string why = stage.Hud.WhyNothingGoes;
            Assert.IsNotNull(why);
            Assert.AreEqual(1, Regex.Matches(page.Words, Regex.Escape(why)).Count, page.Words);
            foreach (string id in new[] { TacSimOperationsDesk.TermId, $"op:{Id(Own(stage))}:activate", $"op:{Id(Own(stage))}:drop" }) Assert.AreEqual(TacSimKitState.Off, page.ButtonOf(id).State, id);
            Assert.AreEqual(TacSimKitState.Rest, page.ButtonOf(TacSimOperationsView.NewId).State, "that one sends nothing");
        });

        [Test]
        public void OneThatIsNoLongerSent_Closes() => With(stage =>
        {
            Open(stage, Own(stage));
            Page(stage).PickTerm("objective");
            Page(stage).Value.Input.text = "of that one";
            var rows = Campaign(stage)["operations"]["rows"].AsArray();
            var gone = Own(stage);
            void Changed()
            {
                stage.Server.Change("campaign/operations");
                stage.Pass(ScreenStage.SettleMs);
                stage.Hud.Works.Draw();
            }
            rows.Remove(gone);
            Changed();
            Assert.IsNotNull(Page(stage).ButtonOf(TacSimOperationsDesk.DeclareId));
            rows.Add(gone);
            Changed();
            Assert.IsNotNull(Page(stage).ButtonOf(TacSimOperationsDesk.DeclareId), "it does not open again by itself");
            Open(stage, In(stage, "activated"));
            Assert.IsNull(Page(stage).Card.Field);
        });

        // ---- The picks --------------------------------------------------------------------------------------------------

        [Test]
        public void ThePartiesAreAskedFor_WhenSomebodyIsToBePicked() => With(stage =>
        {
            int Asked() => stage.Server.Asked.Count(ask => ask.StartsWith("party"));
            stage.Server.Asked.Clear();
            Open(stage, Own(stage));
            Page(stage).PickTerm("bond");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(0, Asked());
            Page(stage).PickTerm("defender");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(@"party {""sections"":[""parties""]}", string.Join("\n", stage.Server.Asked.Where(ask => ask.StartsWith("party"))), string.Join("\n", stage.Server.Asked));
            stage.PressNamed($"{TacSimOperationsView.WhoList}_Box");
            string shown = Page(stage).Card.Who.Shown;
            foreach (string name in new[] { "Dee", "Sid", "Dan", "Dock Union", TacSimOperationPicks.TypeWords }) Assert.AreEqual(1, Regex.Matches(shown, name).Count, name);
            stage.PressNamed($"{TacSimOperationsView.WhoList}_#4");
            Press(stage, TacSimOperationsDesk.TermId);
            CollectionAssert.AreEqual(new[] { $"@op/terms op{Id(Own(stage))}/defender=#4" }, stage.Server.Commands);
            stage.Hud.OpenWorks(TacSimWorksSection.Refining);
            stage.Server.Asked.Clear();
            stage.Server.Change("party/parties");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(0, Asked(), "closed with the page");
        });

        /// <summary>It was activated while the form stood open. Nothing that was typed waits for its terms to be free again.</summary>
        [Test]
        public void OnceItsTermsAreFrozen_NothingWaitsInTheForm() => With(stage =>
        {
            Open(stage, Own(stage));
            Page(stage).PickTerm("objective");
            Page(stage).Value.Input.text = "another one";
            void Now(string state, string can)
            {
                Put(Own(stage), "state", state);
                Put(Own(stage), "can_amend", can);
                stage.Server.Change("campaign/operations");
                stage.Pass(ScreenStage.SettleMs);
                stage.Hud.Works.Draw();
            }
            Now(@"""activated""", "false");
            Assert.IsNull(Page(stage).ButtonOf(TacSimOperationsDesk.TermId));
            Now(@"""declared""", "true");
            Assert.AreEqual((true, (string)null), (Page(stage).ButtonOf(TacSimOperationsDesk.TermId) != null, Page(stage).Card.Field));
        });

        /// <summary>The server takes the same entry twice, and one of two cannot be taken out again (`apply_field`). So the card is empty once the list has the entry.</summary>
        [TestCase("target", null, "vehicle", "legal_targets", @"""vehicle""")]
        [TestCase("stake.front", null, "3:held", "stakes", @"{""kind"":""front"",""region_id"":3,""control"":""held""}")]
        [TestCase("stake.outcome", null, "7:won", "stakes", @"{""kind"":""outcome"",""contract_id"":7,""outcome"":""won""}")]
        [TestCase("side", "#4", "ally", "sides", @"{""name"":""ally"",""principal"":{""id"":""#4"",""kind"":""object"",""name"":""Dan""}}")]
        [TestCase("defender", "#4", null, "defenders", @"{""id"":""#4"",""kind"":""object"",""name"":""Dan""}")]
        [TestCase("defender", TacSimOperationPicks.ByNumber, "#4", "defenders", @"{""id"":""#4"",""kind"":""object"",""name"":""Dan""}")]
        public void AnEntryThatIsInTheList_LeavesTheCardEmpty(string field, string pick, string typed, string list, string entry) => With(stage =>
        {
            Open(stage, Own(stage));
            var page = Page(stage);
            void Fill()
            {
                page.PickTerm(field);
                if (pick != null) page.PickWho(pick);
                if (typed != null) page.Value.Input.text = typed;
            }
            string command = null;
            void Send()
            {
                stage.Server.Commands.Clear();
                Press(stage, TacSimOperationsDesk.TermId);
                command = stage.Server.Commands.Single();
                stage.Pass(ScreenStage.SettleMs);
            }
            void Comes()
            {
                var of = list == "legal_targets" ? Own(stage) : Own(stage)["terms"];
                of[list].Add(JsonNode.Parse(entry));
                stage.Server.Change("campaign/operations");
                stage.Pass(ScreenStage.SettleMs);
            }
            bool IsOn() => page.ButtonOf(TacSimOperationsDesk.TermId).State == TacSimKitState.Rest;
            Fill();
            Send();
            StringAssert.StartsWith($"@op/terms op{Id(Own(stage))}/{field}=", command);
            Assert.IsTrue(IsOn(), "the server took nothing so far, and the player can press again");
            Comes();
            Assert.IsFalse(IsOn(), "it is done");
            Assert.AreEqual(field, page.Card.Field, "another one can be added");
            if (typed != null && pick != TacSimOperationPicks.ByNumber) Assert.AreEqual(string.Empty, page.Value.Input.text);
            // An entry of somebody else, or what the player has filled in since, is no reason to empty it.
            Fill();
            Comes();
            Assert.IsTrue(IsOn());
        });

        /// <summary>A field that sets a term keeps what was typed, and what was typed after the press stays too.</summary>
        [Test]
        public void WhatIsTypedSinceThePress_Stays() => With(stage =>
        {
            Open(stage, Own(stage));
            var page = Page(stage);
            page.PickTerm("target");
            page.Value.Input.text = "vehicle";
            Press(stage, TacSimOperationsDesk.TermId);
            page.Value.Input.text = "ship";
            Own(stage)["legal_targets"].Add(JsonNode.FromString("vehicle"));
            stage.Server.Change("campaign/operations");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("ship", page.Value.Input.text);
            page.PickTerm("objective");
            page.Value.Input.text = "Hold the yard";
            Press(stage, TacSimOperationsDesk.TermId);
            Put(Own(stage), "objective", @"""Hold the yard""");
            stage.Server.Change("campaign/operations");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("Hold the yard", page.Value.Input.text);
        });

        [Test]
        public void ANumberTypedForOne_DoesNotGoToAnother() => With(stage =>
        {
            Open(stage, Own(stage));
            var page = Page(stage);
            page.PickTerm("bond.forfeit");
            page.PickWho("#4");
            page.Value.Input.text = "12";
            page.PickWho("#3");
            Assert.AreEqual(string.Empty, page.Value.Input.text);
            page.PickTerm("side");
            page.Value.Input.text = "ally";
            page.PickWho("#4");
            Assert.AreEqual("ally", page.Value.Input.text, "a side keeps its name");
            page.PickWho(TacSimOperationPicks.ByNumber);
            Assert.AreEqual(string.Empty, page.Value.Input.text);
        });

        [Test]
        public void AFirstPressDoesNotLiveOnInTheOtherHalf() => With(stage =>
        {
            Open(stage, Own(stage));
            Units(stage);
            Page(stage).Unit.Input.text = "88";
            Press(stage, TacSimOperationsDesk.TakeId);
            stage.PressNamed($"{TacSimOperationCard.SegmentsName}_{TacSimOperationCard.OfTerms}");
            Units(stage);
            Press(stage, TacSimOperationsDesk.TakeId);
            CollectionAssert.IsEmpty(stage.Server.Commands);
        });

        /// <summary>The row of a second press in the card has its room before the press.</summary>
        [Test]
        public void NothingInTheCardMovesAtThePress() => With(stage =>
        {
            Open(stage, Own(stage));
            Units(stage);
            Page(stage).Unit.Input.text = "88";
            DrawAt575(stage);
            var (card, take, high) = (PlaceOf(Page(stage).Card.Root), PlaceOf(Page(stage).ButtonOf(TacSimOperationsDesk.TakeId).Root), Page(stage).Parts.Needs);
            Wait();
            stage.PressAct(TacSimOperationsDesk.TakeId);
            DrawAt575(stage);
            Assert.AreEqual(TacSimKitState.Armed, Page(stage).ButtonOf(TacSimOperationsDesk.TakeId).State);
            Assert.AreEqual((card, take, high), (PlaceOf(Page(stage).Card.Root), PlaceOf(Page(stage).ButtonOf(TacSimOperationsDesk.TakeId).Root), Page(stage).Parts.Needs));
        });

        /// <summary>A letter of a test is wider than one of the real fonts, so what fits here fits there.</summary>
        [Test]
        public void NoControlGoesOverTheEdgeOfTheCard() => With(stage =>
        {
            Open(stage, Own(stage));
            var page = Page(stage);
            void Look(string what)
            {
                DrawAt575(stage);
                Assert.AreEqual((286f, 850f), (PlaceOf(page.Card.Root).Left, PlaceOf(page.Card.Root).Right), what);
                float lowest = PlaceOf(page.Card.Root).Foot - PlaceOf(page.Card.Root).Top;
                var parts = new List<(float Left, float Top, float Right, float Foot, string Name)>();
                foreach (Transform child in page.Card.Root)
                {
                    if (!child.gameObject.activeSelf || child.name == "Frame") continue;
                    var place = PlaceOf((RectTransform)child);
                    Assert.LessOrEqual(place.Right, 564f - TacSimKitBlock.Pad, $"{what}: {child.name}");
                    Assert.LessOrEqual(place.Foot, lowest, $"{what}: {child.name}");
                    if (child.GetComponentsInChildren<UnityEngine.UI.Selectable>().Length > 0) parts.Add((place.Left, place.Top, place.Right, place.Foot, child.name));
                }
                foreach (var one in parts)
                    foreach (var other in parts.Where(two => string.CompareOrdinal(one.Name, two.Name) < 0))
                        Assert.IsFalse(one.Left < other.Right && other.Left < one.Right && one.Top < other.Foot && other.Top < one.Foot, $"{what}: {one.Name} lies over {other.Name}");
                Assert.Greater(parts.Count, 1, what);
                Assert.GreaterOrEqual(PlaceOf(page.Card.Root).Top, 180f, $"{what}: the terms keep some room");
            }
            foreach (string field in TacSimOperationsDesk.TermPicks().Select(pick => pick.Id))
            {
                page.PickTerm(field);
                Look(field);
                if (!TacSimOperationPicks.HasBox(field)) continue;
                foreach (string pick in TacSimOperationPicks.Groups(field, Own(stage), new TacSimOperationKnown { Operations = Campaign(stage)["operations"], Accounts = stage.Server.Frames["port.finance"]["accounts"] }).SelectMany(group => group.Rows).Select(one => one.Id))
                {
                    page.PickWho(pick);
                    Look($"{field} {pick}");
                }
            }
            Units(stage);
            Look("units");
            page.Unit.Input.text = "88";
            Look("units with a number");
        });

        [Test]
        public void TheButtonThatSets_StaysWhereItIs_WhileThePicksChange() => With(stage =>
        {
            Open(stage, Own(stage));
            var page = Page(stage);
            var places = new HashSet<(float, float)>();
            foreach (var (field, pick) in new[] { ("bond", null), ("bond", "43"), ("bond", TacSimOperationPicks.ByNumber), ("sides", null), ("side", "#4"), ("notice", null), ("defender", "#4"), ("objective", null) })
            {
                page.PickTerm(field);
                if (pick != null) page.PickWho(pick);
                DrawAt575(stage);
                var at = PlaceOf(page.ButtonOf(TacSimOperationsDesk.TermId).Root);
                places.Add((at.Right, at.Top + PlaceOf(page.Card.Root).Top));
            }
            Assert.AreEqual(1, places.Count, string.Join(" ", places));
        });

        [Test]
        public void StaffAddAShipWithoutACaptain()
        {
            var row = SampleRow("activated");
            var hulls = JsonNode.Parse(@"{""rows"":[{""hull_id"":""#200"",""hull_name"":""Salt Moth"",""is_commanded"":true,""is_captain"":false}]}");
            var frame = Sample;
            Put(frame, "max_live", "null");
            Assert.AreEqual("Add the Salt Moth", Parts(row, frame, hulls).Single(one => one.Key.EndsWith(":units")).Acts.Single().Label);
        }

        [Test]
        public void NoWordOfThisDeskIsHerOrIc() => With(stage =>
        {
            void Look()
            {
                string words = Page(stage).Words;
                Assert.IsFalse(Regex.IsMatch(words, @"\b(her|she|his|he|IC|best|weapons?)\b", RegexOptions.IgnoreCase), words);
            }
            Look();
            foreach (var row in Rows(stage))
            {
                Open(stage, row);
                Look();
                if (!Page(stage).Card.Root.gameObject.activeSelf || !TacSimOperationsDesk.TakesTerms(row)) continue;
                foreach (string field in TacSimOperationsDesk.TermPicks().Select(pick => pick.Id))
                {
                    Page(stage).PickTerm(field);
                    Look();
                    if (!TacSimOperationPicks.HasBox(field)) continue;
                    stage.PressNamed($"{TacSimOperationsView.WhoList}_Box");
                    Look();
                    stage.Hud.Works.Leaves();
                }
            }
        });
    }
}
