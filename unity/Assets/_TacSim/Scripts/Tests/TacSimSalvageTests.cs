using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using static TacSim.Tests.JobsStage;
using static TacSim.Tests.MoneyStage;

namespace TacSim.Tests
{
    /// <summary>The salvage: the hulls that the player has a part in, the contest with its grounds, the hulls for sale, and the three forms.</summary>
    [TestFixture]
    internal sealed class TacSimSalvageTests
    {
        private const string Me = "#7";

        [SetUp]
        [TearDown]
        public void Forget() => TacSimIcRate.Clear();

        private static JsonNode Hull(string fields = "{}") => Like(RecordedPortServer.Sample("port_operations_salvage.json")["salvage"]["custody"]["rows"][0], fields);
        private static JsonNode Used(string fields = "{}") => Like(RecordedPortServer.Sample("port_operations_used_hulls.json")["used_hulls"]["rows"][0], fields);
        /// <summary>A claim of somebody else, which the player can contest.</summary>
        private const string Theirs = @"{""roles"":[""title""],""can_file"":null,""file_blocked_text"":null,""can_contest"":true,""contest_blocked_text"":null}";
        private const string Owed = @"{""claim_status"":""owed"",""claim_contract_id"":null,""claim_window_ends_utc"":null,""claim_window_paused"":null,""claim_contest_count"":null,""can_file"":true,""file_blocked_text"":null}";

        /// <summary>The clock of the sample: second 473.</summary>
        private static TacSimJobsLook At(double passed = 0d) => new TacSimJobsLook { Frame = JsonNode.Parse(@"{""now_utc"":473,""now_ic"":299190}"), Passed = passed };
        private static List<TacSimKitTableRow> Of(JsonNode hull, double passed = 0d, TacSimSalvageRows.Contests contests = null) => TacSimSalvageRows.Of(BookFeed.List(hull), BookFeed.List(Used()), At(passed), contests ?? new TacSimSalvageRows.Contests());
        private static TacSimKitTableRow Row(string fields, double passed = 0d) => Of(Hull(fields), passed).Single(row => row.Key == "hull:#896");
        private static string Says(TacSimKitTableRow row) => MoneyStage.Says(row).Replace('\u00a0', ' ');

        // ---- What a row says --------------------------------------------------------------------------------------------

        [Test]
        public void AClaimOfThePlayer_HasItsTime_AndTheWholeReasonOfTheServer() => Assert.AreEqual(
            "Belt Raider | in tow of the Salt Moth, in space · you hold it | claim filed | can be contested for 19 min more | 0 contests | Read the black box | File claim: The claim on the Belt Raider is filed already (contract #12).", Says(Row("{}")));

        [Test]
        public void AHullWithoutAClaim_CanBeFiledFor()
        {
            var row = Row(Owed);
            Assert.AreEqual(("no claim filed yet", true), (row.Cells[1].Words, row.Cells[2] == null));
            Assert.AreEqual("files your claim on the Belt Raider. It can be contested for a time.", row.Acts.Single(act => act.Label == "File claim").Names);
        }

        [TestCase(169_200L, "false", "can be contested for 1 d 23 h more")]
        [TestCase(1_200L, "false", "can be contested for 20 min more")]
        [TestCase(0L, "false", "the time to contest it is over")]
        [TestCase(1_200L, "true", "the time to contest it is paused")]
        [TestCase(null, "false", "the time to contest it is over")]
        [TestCase(1_200L, "null", "how long it can be contested is unknown")]
        public void EachWindow_HasItsWords(long? left, string paused, string words)
        {
            string says = Says(Row($@"{{""claim_window_ends_utc"":{(left == null ? "null" : (473 + left).ToString())},""claim_window_paused"":{paused}}}"));
            StringAssert.Contains($"| {words} | 0 contests", says);
            StringAssert.DoesNotContain("yours", says);
        }

        [Test]
        public void TheWindow_RunsOnTheRealClock()
        {
            StringAssert.Contains("for 9 min more", Says(Row("{}", 600d)));
            StringAssert.Contains("is over", Says(Row("{}", 1_200d)));
            StringAssert.DoesNotContain("game", Says(Row("{}")));
        }

        [TestCase(@"{""roles"":[""title""]}", "in tow of the Salt Moth, in space · you answer for its title")]
        [TestCase(@"{""roles"":[""landholder"",""evidence""]}", "in tow of the Salt Moth, in space · it lay on your block, you hold evidence of the recovery")]
        [TestCase(@"{""roles"":[]}", "in tow of the Salt Moth, in space · you were told of the claim")]
        [TestCase(@"{""roles"":null}", "in tow of the Salt Moth, in space")]
        [TestCase(@"{""in_space"":false,""port_name"":""Ceres Freeport"",""roles"":null}", "brought to Ceres Freeport by the Salt Moth")]
        public void WhereItIs_AndThePartOfThePlayer(string fields, string words) => Assert.AreEqual(words, Row(fields).Cells[0].Second);

        [Test]
        public void EachHull_HasItsBlackBox_AndOneOfTheTwoGates()
        {
            CollectionAssert.AreEqual(new[] { "Read the black box", "File claim" }, Row("{}").Acts.Select(act => act.Label));
            CollectionAssert.AreEqual(new[] { "Read the black box", "Contest" }, Row(Theirs).Acts.Select(act => act.Label));
        }

        // ---- A contest --------------------------------------------------------------------------------------------------

        [TestCase("", "+salvage/contest #896 go", "Contest", "on your title alone. A title alone never defeats a lawful claim")]
        [TestCase("recovery", "+salvage/contest #896=recovery go", "Contest: recovery", "on its unlawful recovery")]
        [TestCase("procedure", "+salvage/contest #896=procedure go", "Contest: procedure", "on its procedure")]
        [TestCase("right", "+salvage/contest #896=right go", "Contest: right", "on your own right")]
        public void EachGround_IsAnActOfItsOwn(string word, string command, string label, string on)
        {
            var act = Of(Hull(Theirs), contests: new TacSimSalvageRows.Contests { Open = "#896", Ground = word }).Single(row => row.Key == "hull:#896").Acts[1];
            Assert.AreEqual((command, label, $"contests the claim on the Belt Raider {on}."), (act.Command, act.Label, act.Names));
        }

        [Test]
        public void WithoutAPick_NothingCanBeSent()
        {
            var act = Of(Hull(Theirs), contests: new TacSimSalvageRows.Contests { Open = "#896" }).Single(row => row.Key == "hull:#896").Acts[1];
            Assert.AreEqual((false, TacSimSalvageRows.PickGround), (act.IsOn, act.Reason));
            Assert.IsNull(Row(Theirs).Acts[1].Command, "the closed one opens the grounds");
        }

        /// <summary>While the window runs the flag is for the one without a ground alone. For the others the server answers. This is a landholder who has no evidence.</summary>
        [Test]
        public void TheFlagOfTheServer_IsForTheOneWithoutAGround()
        {
            const string why = "You hold neither evidence of how the Belt Raider was recovered nor its title.";
            var contests = new TacSimSalvageRows.Contests { Open = "#896", Ground = string.Empty };
            var rows = Of(Hull($@"{{""roles"":[""landholder""],""can_file"":null,""can_contest"":false,""contest_blocked_text"":""{why}""}}"), contests: contests);
            Assert.AreEqual((true, why, true), (rows.Single(row => row.Key == "hull:#896:ground:").Radio == null, rows.Single(row => row.Key == "hull:#896:ground:").Cells[2].Words, rows.Single(row => row.Key == "hull:#896:ground:").Open == null));
            Assert.AreEqual(3, rows.Count(row => row.Key.Contains(":ground:") && row.Radio == false && row.Open != null));
            Assert.IsNull(rows.Single(row => row.Key == "hull:#896").Acts[1].Command, "a pick that the server closed sends nothing");
        }

        /// <summary>The command looks at no ground before the claim is filed, while its window is paused, and after it: then there is none to open.</summary>
        [TestCase("owed", "null", "null", "No claim on the Belt Raider has been filed yet.", 0d, null)]
        [TestCase("owed", "null", "null", null, 0d, TacSimSalvageRows.NotFiled)]
        [TestCase("filed", "null", "true", "The registry's books are closed while the world clock is stopped; the Belt Raider's contest window is paused.", 0d, null)]
        [TestCase("filed", "null", "true", null, 0d, TacSimSalvageRows.IsPaused)]
        [TestCase("filed", "400", "false", "The contest window on the Belt Raider has closed.", 0d, null)]
        [TestCase("filed", "null", "false", "The contest window on the Belt Raider has closed.", 0d, null)]
        [TestCase("filed", "1673", "false", null, 1_200d, TacSimSalvageRows.WindowOver)]
        [TestCase("filed", "1673", "false", "You hold neither evidence of how the Belt Raider was recovered nor its title.", 1_200d, TacSimSalvageRows.WindowOver)]
        public void WithoutAnOpenWindow_NoGroundIsOffered(string status, string ends, string paused, string blocked, double passed, string own)
        {
            string fields = $@"{{""roles"":[""title"",""evidence""],""can_file"":null,""file_blocked_text"":null,""claim_status"":""{status}"",""claim_window_ends_utc"":{ends},""claim_window_paused"":{paused},""can_contest"":{(blocked == null ? "true" : "false")},""contest_blocked_text"":{(blocked == null ? "null" : $@"""{blocked}""")}}}";
            foreach (string open in new[] { null, "#896" })
            {
                var rows = Of(Hull(fields), passed, new TacSimSalvageRows.Contests { Open = open, Ground = open == null ? null : "procedure" });
                var act = rows.Single(row => row.Key == "hull:#896").Acts.Single(one => one.Label == "Contest");
                Assert.AreEqual((false, own ?? blocked), (act.IsOn, act.Reason));
                Assert.AreEqual(0, rows.Count(row => row.Key.Contains(":ground:")));
            }
        }

        [TestCase(@"[""title""]", TacSimSalvageRows.TitleAlone, "contests the claim on the Belt Raider on your title alone. A title alone never defeats a lawful claim.")]
        [TestCase(@"[""title"",""evidence""]", "the registry takes the strongest that you hold", "contests the claim on the Belt Raider on the strongest ground that you hold.")]
        [TestCase(@"[""evidence""]", "the registry takes the strongest that you hold", "contests the claim on the Belt Raider on the strongest ground that you hold.")]
        public void ATitleAlone_IsSaidToWinNothing(string roles, string rests, string names)
        {
            var rows = Of(Hull($@"{{""roles"":{roles},""can_file"":null,""can_contest"":true,""contest_blocked_text"":null}}"), contests: new TacSimSalvageRows.Contests { Open = "#896", Ground = string.Empty });
            Assert.AreEqual(rests, rows.Single(row => row.Key == "hull:#896:ground:").Cells[2].Words);
            Assert.AreEqual(names, rows.Single(row => row.Key == "hull:#896").Acts[1].Names);
        }

        // ---- For sale ---------------------------------------------------------------------------------------------------

        [Test]
        public void ARestoredHull_IsBoughtForItsPrice()
        {
            var row = Of(Hull()).Single(one => one.Key == "sale:#567");
            Assert.AreEqual("OWP-TV-02 | rig · at Ceres Freeport · from Tycho Mutual Assurance & Salvage | for sale | 21,415 cr | Buy", MoneyStage.Says(row));
            Assert.AreEqual(("+salvage/buy #567 go", "21,415 cr", "buys OWP-TV-02, a rig at Ceres Freeport, from Tycho Mutual Assurance & Salvage for 21,415 cr."), (row.Acts.Single().Command, row.Acts.Single().Price, row.Acts.Single().Names));
            var dear = TacSimSalvageRows.Of(BookFeed.List(), BookFeed.List(Used(@"{""price_minor"":null}")), At(), new TacSimSalvageRows.Contests()).Last();
            Assert.AreEqual((false, TacSimJobRows.NotAllTerms, "unknown"), (dear.Acts.Single().IsOn, dear.Acts.Single().Reason, dear.Cells[2].Words));
        }

        [Test]
        public void EmptyLists_SaySo() => CollectionAssert.AreEqual(new[] { "Your claims", TacSimSalvageRows.NoClaim, "Restored hulls for sale", TacSimSalvageRows.NoHull },
            TacSimSalvageRows.Of(BookFeed.List(), BookFeed.List(), At(), new TacSimSalvageRows.Contests()).Select(row => row.Group ?? row.Says));

        // ---- Which ships and rigs a form names --------------------------------------------------------------------------

        private static JsonNode Ship(string id, string name, string standing, bool commanded, string venue = "stickney") => JsonNode.Parse($@"{{""hull_id"":""{id}"",""hull_name"":""{name}"",""standing"":""{standing}"",""is_commanded"":{(commanded ? "true" : "false")},
            ""berth_state"":""{(venue == null ? "under_way" : "docked")}"",""venue"":{(venue == null ? "null" : $@"""{venue}""")},""port_name"":{(venue == null ? "null" : $@"""{TacSimReference.PortName(venue)}""")}}}");
        private static JsonNode Rig(string id, string name, bool ended = false) => JsonNode.Parse($@"{{""tv_id"":""{id}"",""tv_name"":""{name}"",""lease_ended"":{(ended ? "true" : "false")},""where"":{{""kind"":""ground"",""port_name"":""Ahuna Flank""}}}}");
        private static JsonNode Asset(string id, string name, string kind, string owner = Me) => JsonNode.Parse(owner == Me || owner.StartsWith("#")
            ? $@"{{""object_id"":""{id}"",""object_name"":""{name}"",""kind"":""{kind}"",""is_personal"":true,""owner"":{{""kind"":""object"",""id"":""{owner}"",""name"":""Somebody""}}}}"
            : $@"{{""object_id"":""{id}"",""object_name"":""{name}"",""kind"":""{kind}"",""is_personal"":false,""owner"":{{""kind"":""organization"",""id"":{owner},""name"":""Larkline""}}}}");

        internal static List<TacSimFormHull> Fleet => TacSimFormHulls.Of(
            BookFeed.List(Ship("#1", "Charter Moth", "charter", true), Ship("#2", "Own Moth", "title", false, "ceres"), Ship("#3", "Lark Moth", "title", false), Ship("#4", "Flown Moth", "title", true), Ship("#5", "Other Moth", "crew", false), Ship("#6", "Far Moth", "charter", false, null)),
            BookFeed.List(Rig("#11", "Leased rig"), Rig("#12", "Given back rig", ended: true)),
            BookFeed.List(Asset("#2", "Own Moth", "ship"), Asset("#3", "Lark Moth", "ship", "30"), Asset("#13", "Own rig", "rig"), Asset("#14", "Lark rig", "rig", "30"), Asset("#15", "Lent rig", "rig", "#99"), Asset("#16", "Lamp", "other")), Me);
        private static string Names(IEnumerable<TacSimFormHull> hulls) => string.Join(", ", hulls.Select(hull => hull.Name));

        [Test]
        public void EachForm_OffersWhatItsCommandTakes()
        {
            Assert.AreEqual("Charter Moth, Far Moth, Flown Moth, Lark Moth, Lark rig, Leased rig, Own Moth, Own rig", Names(TacSimFormHulls.ToAuthorize(Fleet)), "the lent one is for who holds the title");
            Assert.AreEqual("Charter Moth, Far Moth, Own Moth, Own rig", Names(TacSimFormHulls.ToBringIn(Fleet, _ => false)), "no leased rig and no lent one");
            Assert.AreEqual("Charter Moth, Far Moth, Lark Moth, Lark rig, Own Moth, Own rig", Names(TacSimFormHulls.ToBringIn(Fleet, organization => organization == "30")));
            Assert.AreEqual("Charter Moth, Flown Moth, Own Moth", Names(TacSimFormHulls.ToGuardOnPassage(Fleet, null)), "only docked ones");
            Assert.AreEqual("Lark Moth", Names(TacSimFormHulls.ToGuardOnPassage(Fleet, "30")));
            Assert.AreEqual("Charter Moth, Far Moth, Flown Moth, Leased rig, Own Moth, Own rig", Names(TacSimFormHulls.ToGuardInField(Fleet, null)));
            Assert.AreEqual("Lark Moth, Lark rig", Names(TacSimFormHulls.ToGuardInField(Fleet, "30")));
            Assert.AreEqual("Lark Moth, Lark rig", Names(TacSimFormHulls.ToGuardInField(Fleet, "larkline")), "one that was typed by its name");
            Assert.AreEqual(string.Empty, Names(TacSimFormHulls.ToGuardInField(Fleet, string.Empty)), "one that no word names has none");
        }

        /// <summary>What an organization lends to somebody who is none of its own is not theirs to let go. A charter and a lease make them answer all the same, and so does a seat in the organization.</summary>
        [Test]
        public void WhatIsOnlyLent_IsNotThePlayersToAuthorize()
        {
            JsonNode Lent(string id, string name, string kind, string owner, bool mayAssign) => Like(Asset(id, name, kind, owner), $@"{{""assignment"":{{""to"":{{""kind"":""object"",""id"":""{Me}"",""name"":""Ann""}},""purpose"":""work"",""until_utc"":null}},""can_assign"":{(mayAssign ? "true" : "false")}}}");
            var all = TacSimFormHulls.Of(BookFeed.List(Ship("#1", "Charter Moth", "charter", true), Ship("#21", "Mate's Moth", "title", true)), BookFeed.List(Rig("#11", "Leased rig")), BookFeed.List(
                Lent("#1", "Charter Moth", "ship", "30", false), Lent("#11", "Leased rig", "rig", "30", false), Lent("#21", "Mate's Moth", "ship", "#4", false), Lent("#22", "Lark's rig", "rig", "30", false), Lent("#23", "Officer's rig", "rig", "30", true)), Me);
            Assert.AreEqual("Charter Moth, Leased rig, Officer's rig", Names(TacSimFormHulls.ToAuthorize(all)));
            Assert.AreEqual("Charter Moth, Leased rig, Mate's Moth", Names(TacSimFormHulls.ToGuardInField(all, null)), "whoever commands it can have it guarded");
        }

        // ---- The acts of the forms --------------------------------------------------------------------------------------

        private static TacSimFormHull One(string id) => Fleet.Single(hull => hull.Id == id);

        [Test]
        public void SomebodyIsAuthorized_ByNumber_ForAHullOrABlock()
        {
            var hull = TacSimSalvageActs.Authorize(One("#11"), "Leased rig", false, null, "#4", "Mate");
            Assert.AreEqual(("+salvage/authorize #11=#4 go", "lets Mate recover Leased rig and load it. A claim that they file on it afterwards fails by your right."), (hull.Command, hull.Names));
            var block = TacSimSalvageActs.Authorize(null, null, true, " ahuna_port/C ", "#4", null);
            Assert.AreEqual("+salvage/authorize ahuna_port/C=#4 go", block.Command);
            StringAssert.StartsWith("lets #4 recover hulls off your block ahuna_port/C", block.Names);
            foreach (var (act, why) in new[]
            {
                (TacSimSalvageActs.Authorize(null, null, false, null, "#4", "Mate"), TacSimSalvageActs.PickWhatAndWho), (TacSimSalvageActs.Authorize(One("#1"), "x", false, null, null, null), TacSimSalvageActs.PickWhatAndWho),
                (TacSimSalvageActs.Authorize(null, null, true, "", "#4", "Mate"), TacSimSalvageActs.PickWhatAndWho), (TacSimSalvageActs.Authorize(null, null, true, "Ahuna Flank/C", "#4", "Mate"), TacSimSalvageActs.NoBlock),
            }) Assert.AreEqual((false, why), (act.IsOn, act.Reason));
        }

        [Test]
        public void ARetrieval_NeedsATypedFee_AndTheQuoteHasNone()
        {
            var post = TacSimSalvageActs.Retrieve(One("#13"), "Own rig", "ceres", "Ceres Freeport", "20000", 2_000_000L);
            Assert.AreEqual(("+salvage/retrieve #13=ceres fee=20000 go", "posts a job to bring Own rig to Ceres Freeport. The fee of 20,000 cr is held now, and the job cannot be withdrawn.", "20,000 cr"), (post.Command, post.Names, post.Price));
            foreach (string fee in new[] { "", "0", "0.5", "cr" }) Assert.AreEqual((false, TacSimSalvageActs.NoFee), (TacSimSalvageActs.Retrieve(One("#13"), "Own rig", "ceres", "Ceres Freeport", fee, null).IsOn, TacSimSalvageActs.Retrieve(One("#13"), "Own rig", "ceres", "Ceres Freeport", fee, null).Reason), fee);
            Assert.AreEqual("Short 120 cr.", TacSimSalvageActs.Retrieve(One("#13"), "Own rig", "ceres", "Ceres Freeport", "20000", 1_988_000L).Reason);
            Assert.AreEqual(TacSimSalvageActs.PickHullAndPort, TacSimSalvageActs.Retrieve(One("#13"), "Own rig", null, null, "20000", null).Reason);
            var quote = TacSimSalvageActs.Quote(One("#13"), "ceres");
            Assert.AreEqual(("+salvage/retrieve #13=ceres", (string)null, true), (quote.Command, quote.Names, quote.GoesOnce));
            Assert.IsFalse(TacSimSalvageActs.Quote(One("#13"), null).IsOn);
        }

        [Test]
        public void AHullOfAnOrganization_AsksForNoMoneyOfThePlayer()
        {
            var act = TacSimSalvageActs.Retrieve(One("#14"), "Lark rig", "ceres", "Ceres Freeport", "20000", 0L);
            Assert.IsTrue(act.IsOn);
            StringAssert.Contains("The fee of 20,000 cr from the account of Larkline is held now", act.Names);
        }

        [Test]
        public void Evidence_GoesToAName_WithItsSpace()
        {
            var act = TacSimSalvageActs.Report("#896", "Belt Raider", " Mara Lindqvist ");
            Assert.AreEqual(("+salvage/report #896=Mara Lindqvist go", "hands your evidence of how the Belt Raider was recovered to Mara Lindqvist."), (act.Command, act.Names));
            Assert.AreEqual(TacSimSalvageActs.PickHullAndWho, TacSimSalvageActs.Report("#896", "Belt Raider", " ").Reason);
            Assert.AreEqual(TacSimSalvageActs.NoName, TacSimSalvageActs.Report("#896", "Belt Raider", "a=b").Reason);
        }

        /// <summary>The words of the client name these times, and no feed sends them.</summary>
        [Test]
        public void TheWaitOfARetrieval_IsThatOfTheServer()
        {
            string rust = RecordedPortServer.TextInRepository("crates/tacsim/src/surface/retrieval.rs");
            Assert.AreEqual(TacSimSalvageActs.WaitDays.ToString(), Regex.Match(rust, @"RETRIEVAL_WINDOW_IC_DAYS: i64 = (\d+);").Groups[1].Value);
            StringAssert.Contains("deadline_ic: now.saturating_add(window.saturating_mul(2)),", rust, "its contract runs twice that");
            Assert.AreEqual(2 * TacSimSalvageActs.WaitDays, TacSimSalvageActs.ContractDays);
            StringAssert.Contains("It waits 1 d 4 h (28 game days) for a taker, and it cannot be withdrawn.", TacSimSalvageActs.WaitWords);
            StringAssert.Contains("the fee comes back after 2 d 8 h (56 game days).", TacSimSalvageActs.WaitWords);
        }

        // ---- The page ---------------------------------------------------------------------------------------------------

        private static void On(Action<ScreenStage> check, params JsonNode[] hulls) => JobsStage.With(TacSimJobsSection.Salvage, check, stage =>
        {
            stage.Take("port.operations", "port_operations_salvage.json", "salvage");
            stage.Take("port.operations", "port_operations_used_hulls.json", "used_hulls");
            if (hulls.Length > 0) stage.Server.Frames["port.operations"]["salvage"]["custody"] = BookFeed.List(hulls);
            var assets = stage.Server.Frames["port.finance"]["assets"];
            assets["rows"].Add(Asset("#585", "OWP-TV-08", "rig"));
            assets["rows"].Add(Asset("#586", "OWP-TV-09", "rig", "30"));
            stage.Server.Frames["port.finance"]["accounts"]["rows"][1]["may_spend"] = JsonNode.FromBool(true);
        });

        private static void Form(ScreenStage stage, string id)
        {
            Press(stage, id);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Commands.Clear();
        }

        [Test]
        public void TheActsOfTheRows_GoOutByteForByte()
        {
            On(stage =>
            {
                Press(stage, "hull:#896:box");
                CollectionAssert.AreEqual(new[] { "+salvage/inspect #896" }, Sent(stage), "one press");
                PressTwice(stage, "hull:#567:buy", "buys OWP-TV-02, a rig at Ceres Freeport", "+salvage/buy #567 go");
            });
            On(stage => PressTwice(stage, "hull:#896:file", "files your claim on the Belt Raider. It can be contested for a time.", "+salvage/claim #896 go"), Hull(Owed));
        }

        [Test]
        public void Contest_OpensTheGrounds_AndAnotherGroundIsAnotherAct() => On(stage =>
        {
            var page = stage.Hud.JobsSalvage;
            Press(stage, "hull:#896:contest");
            CollectionAssert.IsEmpty(Sent(stage));
            StringAssert.Contains("your own record of an unlawful recovery", JobsStage.Page(stage));
            StringAssert.Contains(TacSimSalvageRows.PickGround, JobsStage.Page(stage));
            Assert.IsFalse(ActButton(stage, "hull:#896:contest").Button.interactable, "without a pick it sends nothing");
            page.PickGround("procedure");
            Press(stage, "hull:#896:contest");
            page.PickGround("right");
            StringAssert.DoesNotContain("Press again", JobsStage.Page(stage), "the first press was for another ground");
            page.PickGround("procedure");
            StringAssert.DoesNotContain("Press again", JobsStage.Page(stage), "and it does not come back with it");
            page.PickGround("right");
            PressTwice(stage, "hull:#896:contest", "contests the claim on the Belt Raider on your own right.", "+salvage/contest #896=right go");
            Assert.IsTrue(stage.Hud.Jobs.Leaves(), "Esc closes the grounds");
            StringAssert.DoesNotContain("unlawful recovery", JobsStage.Page(stage));
            Assert.IsFalse(stage.Hud.Jobs.Leaves());
        }, Hull(Theirs));

        [Test]
        public void TheFormForEvidence_IsThereOnlyWithEvidence()
        {
            On(stage => Assert.IsNull(ActButton(stage, "form:evidence")));
            On(stage =>
            {
                Form(stage, "form:evidence");
                var card = stage.Hud.JobsSalvage.Card;
                card.What.Pick("#896");
                Assert.IsNull(card.What.Picked, "the player holds none of that one");
                card.What.Pick("#897");
                card.Who.Pick("#3");
                PressTwice(stage, "salvage:report", "hands your evidence of how the Dust Mule was recovered to Bob.", "+salvage/report #897=Bob go");
                card.Who.Pick(TacSimAccountPicks.ByNumber);
                card.Who.Field.Input.text = "Mara Lindqvist";
                CollectionAssert.Contains(JobsStage.Page(stage).Split('\n'), "NAME");
                PressTwice(stage, "salvage:report", "hands your evidence of how the Dust Mule was recovered to Mara Lindqvist.", "+salvage/report #897=Mara Lindqvist go");
            }, Hull(), Hull(@"{""hull_id"":""#897"",""hull_name"":""Dust Mule"",""roles"":[""evidence""],""can_file"":null,""can_contest"":true}"));
        }

        [Test]
        public void TheFormToAuthorize_HasTheLeasedRig_AndThatOfTheRetrievalHasNot() => On(stage =>
        {
            Form(stage, "form:authorize");
            var card = stage.Hud.JobsSalvage.Card;
            card.What.Pick("#564");
            card.Who.Pick("#3");
            StringAssert.Contains(TacSimSalvageActs.OverHull, JobsStage.Page(stage));
            PressTwice(stage, "salvage:authorize", "lets Bob recover OWP-TV-01 and load it.", "+salvage/authorize #564=#3 go");
            // Nobody tells when it is done, so the button is free again after a while.
            After(stage, 6f);
            card.What.Pick(TacSimAccountPicks.ByNumber);
            card.What.Field.Input.text = "ahuna_port/C";
            StringAssert.Contains(TacSimSalvageActs.OverBlock, JobsStage.Page(stage));
            PressTwice(stage, "salvage:authorize", "lets Bob recover hulls off your block ahuna_port/C", "+salvage/authorize ahuna_port/C=#3 go");

            Form(stage, "form:retrieval");
            Assert.IsNull(card.What.Id, "what stood in the last form does not go to this one");
            card.What.Pick("#564");
            Assert.IsNull(card.What.Picked, "a leased rig is brought in by its owner");
            card.What.Pick("#449");
            Assert.AreEqual("Passenger Moth", card.What.Picked.Words, "a charter of the Co-op");
        });

        [Test]
        public void TheFormForARetrieval_SaysTheWait_AsksForTheQuote_AndPosts() => On(stage =>
        {
            Form(stage, "form:retrieval");
            var card = stage.Hud.JobsSalvage.Card;
            StringAssert.Contains(TacSimSalvageActs.WaitWords, JobsStage.Page(stage));
            card.What.Pick("#585");
            card.Port.Pick("ceres");
            StringAssert.Contains(TacSimSalvageActs.NoFee, JobsStage.Page(stage));
            Assert.IsFalse(ActButton(stage, "salvage:retrieve").Button.interactable, "no fee is filled in");
            Press(stage, "salvage:quote");
            CollectionAssert.AreEqual(new[] { "+salvage/retrieve #585=ceres" }, Sent(stage));
            card.Fee.Input.text = "300";
            PressTwice(stage, "salvage:retrieve", "posts a job to bring OWP-TV-08 to Ceres Freeport. The fee of 300 cr is held now", "+salvage/retrieve #585=ceres fee=300 go");
            Assert.AreEqual("300", card.Fee.Input.text);
            Frame(stage)["work"]["rows"].Add(Job("work", "#564", @"{""job"":""#585"",""roles"":[""poster""]}"));
            Changed(stage, "work");
            Assert.AreEqual(string.Empty, card.Fee.Input.text, "it is posted, and is not posted again with the next two presses");
            card.What.Pick("#586");
            StringAssert.Contains("The fee comes from the account of Larkline.", JobsStage.Page(stage));
            card.Fee.Input.text = "90000";
            StringAssert.DoesNotContain("Short", JobsStage.Page(stage));
            card.What.Pick("#585");
            StringAssert.Contains("Short 66,507 cr.", JobsStage.Page(stage));
        });

        /// <summary>Before the first answer there is one list over the whole page, and no form and no button under it.</summary>
        [Test]
        public void ARefusedAnswer_IsNoEmptyList() => JobsStage.With(TacSimJobsSection.Board, stage =>
        {
            stage.Server.Refusal = "Too many requests.";
            stage.Hud.OpenJobs(TacSimJobsSection.Salvage);
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("Too many requests.", JobsStage.Page(stage));
            StringAssert.DoesNotContain(TacSimSalvageRows.NoClaim, JobsStage.Page(stage));
            Assert.IsNull(ActButton(stage, "form:authorize"));
            stage.Hud.OpenJobs(TacSimJobsSection.Crew);
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("Too many requests.", JobsStage.Page(stage));
            StringAssert.DoesNotContain(TacSimCrewRows.NobodyHired, JobsStage.Page(stage));
        });

        [Test]
        public void TheSameButton_ClosesItsForm_AndEscDoes() => On(stage =>
        {
            Form(stage, "form:authorize");
            Assert.AreEqual(TacSimJobsForm.Authorize, stage.Hud.JobsState.Form);
            Form(stage, "form:authorize");
            Assert.AreEqual(TacSimJobsForm.None, stage.Hud.JobsState.Form);
            Form(stage, "form:retrieval");
            Assert.IsTrue(stage.Hud.Jobs.Leaves());
            Assert.AreEqual(TacSimJobsForm.None, stage.Hud.JobsState.Form);
            Form(stage, "form:retrieval");
            stage.Hud.OpenJobs(TacSimJobsSection.Post);
            Assert.AreEqual(TacSimJobsForm.Haul, stage.Hud.JobsState.Form);
            stage.Hud.OpenJobs(TacSimJobsSection.Salvage);
            Assert.AreEqual(TacSimJobsForm.None, stage.Hud.JobsState.Form, "a form closes when the player turns away");
        });
    }
}
