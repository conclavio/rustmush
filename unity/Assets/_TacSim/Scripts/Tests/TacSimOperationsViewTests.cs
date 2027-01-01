using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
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
        private static JsonNode Own(ScreenStage stage) => Rows(stage).First(row => row.Str("state") == "declared" && row["terms"].IsObject);
        private static JsonNode In(ScreenStage stage, string state) => Rows(stage).First(row => row.Str("state") == state && row["terms"].IsObject);
        private static string Id(JsonNode row) => row.Long("id").ToString();
        private static string RowOf(ScreenStage stage, string starts) => Page(stage).List.Table.Shown.FirstOrDefault(row => row.StartsWith(starts, StringComparison.Ordinal));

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

        private static List<TacSimKitTableRow> Table(JsonNode row, JsonNode frame, string open = null, JsonNode hulls = null, double passed = 0) =>
            TacSimOperationsDesk.TableOf(new TacSimOperationsLook { Operations = BookFeed.List(row), Frame = frame, Hulls = hulls ?? JsonNode.Null, Open = open, PassedIcSecs = passed });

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
            string Says(double passed) => Table(row, Sample, passed: passed)[0].Second;
            Assert.AreEqual("Once it is activated, the window opens after 1 d 4 h (28 game days) and stays open for 1 h 00 min (24 game hours).", Says(0));
            Assert.AreEqual(Says(0), Says(86_400), "the time that runs is none of its");
        }

        [Test]
        public void FromTheActivationOn_TheTimesRun()
        {
            var row = SampleRow("activated");
            string Says(double passed) => Table(row, Sample, passed: passed)[0].Second;
            Assert.AreEqual("The window opens in 1 d 4 h (28.0 game days) and closes in 1 d 5 h (29.0 game days).", Says(0));
            Assert.AreEqual("The window opens in 1 d 3 h (27.0 game days) and closes in 1 d 4 h (28.0 game days).", Says(86_400));
            Put(row, "state", @"""running""");
            Assert.AreEqual("The window closes in 1 h 00 min (1.0 game days).", Says(28 * 86_400));
            Assert.AreEqual("The time of the window is over.", Says(30 * 86_400));
            Put(row, "state", @"""aborted""");
            Assert.IsNull(Says(0));
            Put(row, "state", @"""resolved""");
            Assert.AreEqual("The window was set to close before now.", Says(30 * 86_400));
            Put(row, "opens_ic", "null");
            Assert.AreEqual("When the window opens and closes is unknown.", Says(0));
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
            Assert.AreEqual((word, tone), Table(row, Sample)[0].Cells[1].Tag);
        }

        [Test]
        public void ANotice_HasNoState_AndSaysWhatItDoesNotTell() => With(stage =>
        {
            var hidden = Rows(stage).First(row => row.Str("lens") == "notice" && row["declarer"].IsNull);
            Open(stage, hidden);
            string row = RowOf(stage, "A notice | Operation " + Id(hidden));
            StringAssert.Contains("Who declared it is not disclosed. | The window is set to open in ", row);
            StringAssert.Contains("You read its notice alone, which does not say whether it has begun, was called off or is over.", Page(stage).Words);
            var table = Table(hidden, Campaign(stage), Id(hidden));
            Assert.AreEqual((2, true), (table.Count, table[0].Cells[1] == null));
            CollectionAssert.IsEmpty(table[0].Acts);
            Assert.IsNull(Page(stage).ButtonOf(TacSimOperationsDesk.AddId));
        });

        [Test]
        public void AStoppedOneSaysSo_WithTheServersWordsWhole()
        {
            var row = SampleRow("activated");
            Put(row, "paused_text", @"""unfunded: the account is closed""");
            var top = Table(row, Sample)[0];
            Assert.AreEqual(("It has stopped, and staff know of it: unfunded: the account is closed", true, "notice runs"), (top.Under, top.IsRefused, top.Cells[1].Tag.Value.Words));
        }

        // ---- The open one -----------------------------------------------------------------------------------------------

        [Test]
        public void TheOpenOneHasItsTenTerms_ItsUnitsAndItsActs_AndAnotherPressClosesIt() => With(stage =>
        {
            var own = Own(stage);
            string key = $"op:{Id(own)}";
            Open(stage, own);
            CollectionAssert.AreEqual(new[] { "objective", "kind", "targets", "stakes", "bond", "sides", "defenders", "readers", "notice", "window" }.Select(term => $"{key}:{term}"),
                Page(stage).List.Table.Standing.Select(row => row.Key).Where(one => one.StartsWith($"{key}:")).Take(10));
            Assert.AreEqual("Notice | 1 d 4 h (28 game days)", RowOf(stage, "Notice |"));
            Assert.AreEqual("Window | 1 h 00 min (24 game hours)", RowOf(stage, "Window |"));
            var bond = own["terms"]["bond"];
            Assert.AreEqual($"Bond | {bond.Str("amount_text")} on account #{bond.Long("account_id")}, not reserved yet; it goes to Dan ({bond["forfeit_to"].Str("id")}), account #{bond.Long("forfeit_account_id")}, if the operation fails", RowOf(stage, "Bond |"));
            StringAssert.Contains("2 in it, 2 of them yours", RowOf(stage, "Units |"));
            foreach (var unit in own["units"].AsArray()) Assert.AreEqual($"Yours | {unit.Str("name")} ({unit.Str("id")}) | Take out", RowOf(stage, $"Yours | {unit.Str("name")}"));
            Open(stage, own);
            Assert.AreEqual(Rows(stage).Count, Page(stage).List.Table.Shown.Count);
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
            Assert.AreEqual(@"activates ""hold the refinery"" and freezes its terms. 400 on account #1 is reserved as its bond, and it goes to Dan (#4), account #2, if the operation fails.", Names(0));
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
            TacSimKitTableRow Units(JsonNode hulls) => Table(row, Sample, Id(row), hulls).Single(one => one.Key.EndsWith(":units"));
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
            var table = Table(row, Sample, Id(row));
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
            Refused(TacSimOperationsDesk.TermId, "1:500", page.Value);
            page.PickTerm("bond");
            StringAssert.Contains(why, page.Words, "the same one");
            page.PickTerm("notice");
            StringAssert.DoesNotContain(why, page.Words);
            stage.Pass(ScreenStage.SettleMs);
            Refused(TacSimOperationsDesk.TermId, "30", page.Value);
            stage.PressNamed($"{TacSimOperationsView.HoursName}_game");
            StringAssert.DoesNotContain(why, page.Words);
            stage.Pass(ScreenStage.SettleMs);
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
            StringAssert.Contains("It takes: <your account number>:<amount in the smallest unit>, or none.", page.Words);
            page.Value.Input.text = "1:500";
            page.PickTerm("defender");
            Assert.AreEqual(string.Empty, page.Value.Input.text, "the words for one term do not go to another");
            page.PickTerm("defenders");
            Assert.IsFalse(page.Value.Root.gameObject.activeSelf);
            Press(stage, TacSimOperationsDesk.TermId);
            stage.Pass(ScreenStage.SettleMs);
            page.PickTerm("bond");
            page.Value.Input.text = "1:500";
            Press(stage, TacSimOperationsDesk.TermId);
            CollectionAssert.AreEqual(new[] { $"@op/terms op{Id(own)}/defenders=none", $"@op/terms op{Id(own)}/bond=1:500" }, stage.Server.Commands);
        });

        [Test]
        public void TheRowOfTheTermIsMarked() => With(stage =>
        {
            var own = Own(stage);
            Open(stage, own);
            var rows = TacSimOperationsDesk.TableOf(new TacSimOperationsLook { Operations = Campaign(stage)["operations"], Frame = Campaign(stage), Open = Id(own), Term = "bond.forfeit" });
            CollectionAssert.AreEqual(new[] { $"op:{Id(own)}", $"op:{Id(own)}:bond" }, rows.Where(row => row.IsPicked).Select(row => row.Key));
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
            StringAssert.Contains("1 d 6 h (30 game days). 1 d 4 h to 3 d 12 h (28 to 84 game days)", page.Words, "real hours, until the player picks game days");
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
            StringAssert.Contains("Still to be settled | 3 parts of it", string.Join("\n", Page(stage).List.Table.Shown));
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
            Open(stage, Own(stage));
            Page(stage).Objective.Input.text = "Secure the relay";
            Page(stage).Unit.Input.text = "#88";
            stage.Hud.Works.Reset();
            stage.Hud.Works.Turn(TacSimWorksSection.Operations);
            stage.Hud.Works.Draw();
            Assert.AreEqual((string.Empty, string.Empty), (Page(stage).Objective.Input.text, Page(stage).Unit.Input.text));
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

        [Test]
        public void NoWordOfThisDeskIsHerOrIc() => With(stage =>
        {
            foreach (var row in Rows(stage))
            {
                Open(stage, row);
                string words = Page(stage).Words;
                Assert.IsFalse(Regex.IsMatch(words, @"\b(her|she|his|he|IC|best)\b"), words);
            }
        });
    }
}
