using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// A sailing plan that is filed whole (doc 53 unit CL.34). The same file of cases and words is read by the web's
    /// `planDraft.test.ts`.
    /// </summary>
    public sealed class TacSimPlanDraftTests
    {
        private static readonly JsonNode File = TacSimPassageTests.Words("plan_draft.json");
        private static readonly string[] Run = { "+ship/order buy metals 20 max=210 short=hold", "+ship/order depart stickney", "+ship/order sell metals all min=250" };

        private List<string> _sent;
        private float _now;
        private TacSimPlanDraft _draft;

        [SetUp]
        public void SetUp()
        {
            _sent = new List<string>();
            _now = 0f;
            _draft = new TacSimPlanDraft(_sent.Add, () => _now, () => { });
        }

        private void AddAndCheck(string label, IReadOnlyList<string> commands)
        {
            _draft.Add(label, commands);
            _draft.Check();
        }

        /// <summary>What the server answers to the last command, with the orders that were sent.</summary>
        /// <param name="ship">The ship that it is for, or null for an answer that does not say.</param>
        internal static JsonNode AnswerTo(string line, string actKind = "spending", string from = "stickney", int refused = -1, long rev = 4, string ship = null)
        {
            var words = line.Split(' ').ToList();
            string act = words[1];
            words.RemoveRange(0, 2);
            words.RemoveAll(word => word.StartsWith("rev=") || word.StartsWith("from="));
            var frame = RecordedPortServer.Sample("port_plan.json");
            var orders = JsonNode.NewArray();
            string[] typed = string.Join(" ", words).Split(new[] { "; " }, System.StringSplitOptions.None);
            for (int i = 0; i < typed.Length; i++)
            {
                string why = i == refused ? @"""No passage leaves for that port.""" : "null";
                orders.Add(JsonNode.Parse($@"{{ ""number"": {i + 1}, ""typed_text"": ""{typed[i]}"", ""summary"": null, ""refused_text"": {why}, ""forecast"": null }}"));
            }
            frame["act"] = JsonNode.FromString(act);
            frame["filed"] = JsonNode.Parse(act == "file" ? "true" : "false");
            frame["rev"] = JsonNode.FromLong(rev);
            frame["refused_count"] = JsonNode.FromLong(refused < 0 ? 0 : 1);
            frame["act_kind"] = JsonNode.FromString(actKind);
            frame["from"] = JsonNode.Parse(from == null ? @"{ ""venue"": null }" : $@"{{ ""venue"": ""{from}"" }}");
            frame["orders"] = orders;
            frame["hull_id"] = ship == null ? JsonNode.Null : JsonNode.FromString(ship);
            return frame;
        }

        [Test]
        public void SaysTheWordsThatEveryClientSays()
        {
            foreach (var one in File["orders"].AsArray())
            {
                var (command, text, word, limit) = (one.AsArray()[0].AsString(), one.AsArray()[1].AsString(), one.AsArray()[2].AsString(), one.AsArray()[3].AsString());
                var order = TacSimDraftOrder.Of(command);
                Assert.AreEqual((text, word, limit), (order.Text, order.LimitWord, order.Limit));
                CollectionAssert.AreEquivalent(command.Split(' ').Skip(1), order.Typed.Split(' '));
            }
            Assert.IsTrue(File["limits"]["good"].AsArray().All(limit => TacSimDraftOrder.IsGoodLimit(limit.AsString())));
            Assert.IsFalse(File["limits"]["bad"].AsArray().Any(limit => TacSimDraftOrder.IsGoodLimit(limit.AsString())));
            foreach (var one in File["cases"].AsArray())
            {
                string name = one.Str("name");
                var says = one["says"];
                var it = TacSimPlanAnswer.Read(TacSimPassageTests.Sampled(one));
                Assert.AreEqual((says.Bool("good"), says.Bool("spends"), says.Bool("filed")), (it.Good, it.Spends, it.Filed), name);
                Assert.AreEqual((says.Bool("asks"), says.Bool("departs")), (it.Asks, it.Departs), name);
                var leaves = says["leaves"];
                Assert.AreEqual(leaves.IsNull, it.Leaves == null, name);
                if (it.Leaves != null)
                {
                    Assert.AreEqual((leaves.Str("to"), leaves["via"].IsNull ? null : leaves.Str("via"), leaves["throttle"].IsNull ? 1000 : leaves.Int("throttle")), (it.Leaves.To, it.Leaves.Via, it.Leaves.Throttle), name);
                    Assert.AreEqual((leaves.Bool("hasHour"), leaves.Bool("filed"), leaves.Str("name"), leaves.Bool("first")), (it.Leaves.HasHour, it.Leaves.Filed, it.Leaves.Name, it.Leaves.First), name);
                }
                Assert.AreEqual((says.Long("rev"), says.Str("from")), (it.Rev, it.From), name);
                Assert.AreEqual(says.Str("summary"), it.Summary, name);
                if (says["rows"].IsArray)
                    CollectionAssert.AreEqual(says["rows"].AsArray().Select(row => (row.AsArray()[0].AsString(), row.AsArray()[1].AsString())), it.Rows.Select(row => (row.Head, row.Note)), name);
            }
        }

        [Test]
        public void AsksFirstWhatAPlanWouldSpend_AndFilesAllOfItOnTheSecondPress()
        {
            AddAndCheck("Metals", Run);
            CollectionAssert.AreEqual(new[] { "+ship/order check buy metals 20 short=hold max=210; depart stickney; sell metals all min=250" }, _sent);
            _draft.File();
            Assert.AreEqual(1, _sent.Count);
            _draft.Observe(AnswerTo(_sent[0]));
            Assert.IsTrue(_draft.CanFile);
            Assert.AreEqual("The buys spend 1000.00cr at most.", _draft.Words);
            _draft.File();
            _draft.File();
            Assert.AreEqual(2, _sent.Count);
            Assert.AreEqual("+ship/order file rev=4 from=stickney buy metals 20 short=hold max=210; depart stickney; sell metals all min=250", _sent[1]);
            _draft.Observe(AnswerTo(_sent[1]));
            Assert.AreEqual((TacSimPlanDraft.Stage.Filed, "Filed on the sailing plan.", false), (_draft.State, _draft.Words, _draft.CanFile));
        }

        [Test]
        public void FilesAPlanThatNeitherBuysNorDeparts_OnAPressAsWell()
        {
            AddAndCheck("Stop", new[] { "+ship/order stop" });
            _draft.Observe(AnswerTo(_sent[0], "plain", null));
            Assert.AreEqual((1, true), (_sent.Count, _draft.CanFile));
            _draft.File();
            CollectionAssert.AreEqual(new[] { "+ship/order check stop", "+ship/order file rev=4 stop" }, _sent);
        }

        [Test]
        public void HoldsADepartureThatCostsNothing_UntilTheSecondPress()
        {
            AddAndCheck("Leave", new[] { "+ship/order depart ceres" });
            _draft.Observe(AnswerTo(_sent[0], "ending"));
            Assert.AreEqual(1, _sent.Count);
            Assert.AreEqual((true, "She leaves by herself when it is due, also while you are logged off."), (_draft.CanFile, _draft.Words));
            Assert.AreEqual("Confirm Departure", _draft.Cards(string.Empty)[0].Acts[0].Label);
            _draft.File();
            _draft.File();
            CollectionAssert.AreEqual(new[] { "+ship/order file rev=4 from=stickney depart ceres" }, _sent.Skip(1));
        }

        [Test]
        public void LeavesNothingBehindWhenTheTenthOrderIsRefused_AndSaysWhichItIs()
        {
            AddAndCheck("Ten", Enumerable.Range(1, 10).Select(n => n == 10 ? "+ship/order depart titan" : "+ship/order stop").ToList());
            _draft.Observe(AnswerTo(_sent[0], "plain", "stickney", refused: 9));
            Assert.AreEqual(1, _sent.Count);
            Assert.IsFalse(_draft.CanFile);
            Assert.AreEqual("1 of 10 orders are refused, so none is filed.", _draft.Words);
            Assert.AreEqual(("10. depart titan", "No passage leaves for that port.", true), _draft.Answer.Rows[9]);
        }

        [Test]
        public void SendsThePlayersOwnLimit_AndAsksAgainWhatThePlanSpendsWithIt()
        {
            AddAndCheck("Metals", Run);
            _draft.Observe(AnswerTo(_sent[0]));
            _draft.SetLimit(0, "180");
            Assert.AreEqual((false, "Nothing is filed yet."), (_draft.CanFile, _draft.Words));
            _draft.SetLimit(2, "ten");
            _draft.Check();
            Assert.AreEqual(1, _sent.Count);
            Assert.AreEqual("A price limit is a whole number of credits, or nothing.", _draft.Words);
            _draft.SetLimit(2, "");
            _draft.Check();
            Assert.AreEqual("+ship/order check buy metals 20 short=hold max=180; depart stickney; sell metals all", _sent[1]);
        }

        private void NoAnswerComes()
        {
            _now += TacSimPlanDraft.AnswerSecs;
            _draft.Tick();
            Assert.AreEqual(TacSimPlanDraft.Stage.NoAnswer, _draft.State);
        }

        [Test]
        public void SaysThatAPlanMayBeFiled_WhenTheAnswerToItWasLost()
        {
            string mayBeFiled = File.Str("may_be_filed");
            AddAndCheck("Loop", new[] { "+ship/order stop" });
            _draft.Observe(AnswerTo(_sent.Last(), "plain"));
            _draft.File();
            NoAnswerComes();
            for (int i = 0; i < 2; i++)
            {
                _draft.Check();
                _draft.Observe(AnswerTo(_sent.Last(), "plain", rev: 5));
                Assert.AreEqual(1, _sent.Count(line => line.Contains(" file ")));
                Assert.AreEqual((true, mayBeFiled + " It buys nothing."), (_draft.CanFile, _draft.Words));
            }
            _draft.File();
            Assert.AreEqual("+ship/order file rev=5 from=stickney stop", _sent.Last());
            _draft.Observe(AnswerTo(_sent.Last(), rev: 6));
            Assert.AreEqual("Filed on the sailing plan.", _draft.Words);
        }

        [TestCase("the answer was lost")]
        [TestCase("the run was dropped")]
        public void WarnsWhenARunIsPutThereAgain(string when)
        {
            const string spends = "The buys spend 1000.00cr at most.";
            void Again(long rev, string actKind = "spending")
            {
                _now += TacSimPlanDraft.AnswerSecs;
                _draft.Tick();
                if (when == "the run was dropped") _draft.Close();
                AddAndCheck("Again", Run);
                _draft.Observe(AnswerTo(_sent.Last(), actKind, rev: rev));
            }
            AddAndCheck("Metals", Run);
            _draft.Observe(AnswerTo(_sent.Last()));
            _draft.File();
            Again(5);
            Assert.AreEqual((true, File.Str("may_be_filed") + " " + spends), (_draft.CanFile, _draft.Words));
            Again(5, "plain");
            Assert.AreEqual(1, _sent.Count(line => line.Contains(" file ")));
            // The plan is still the one that it was filed for, so nothing was filed.
            Again(4);
            Assert.AreEqual(spends, _draft.Words);
        }

        [Test]
        public void HoldsNoLostAnswerAgainstAnotherCharacter()
        {
            AddAndCheck("Metals", Run);
            _draft.Observe(AnswerTo(_sent.Last()));
            _draft.File();
            _draft.Forget();
            AddAndCheck("Metals", Run);
            _draft.Observe(AnswerTo(_sent.Last(), rev: 5));
            Assert.AreEqual("The buys spend 1000.00cr at most.", _draft.Words);
        }

        [Test]
        public void FilesItOnTheNextPress_WhenThePlanIsStillTheOneThatItWasMadeFor()
        {
            AddAndCheck("Loop", new[] { "+ship/order stop" });
            _draft.Observe(AnswerTo(_sent.Last(), "plain"));
            _draft.File();
            NoAnswerComes();
            _draft.Check();
            _draft.Observe(AnswerTo(_sent.Last(), "plain"));
            Assert.AreEqual((true, "It buys nothing."), (_draft.CanFile, _draft.Words));
            _draft.File();
            Assert.AreEqual((TacSimPlanDraft.Stage.Filing, "+ship/order file rev=4 from=stickney stop"), (_draft.State, _sent.Last()));
        }

        [Test]
        public void TakesALateAnswerToAPlanThatWasFiled_AndNoneToACheck()
        {
            AddAndCheck("Metals", Run);
            NoAnswerComes();
            _draft.Observe(AnswerTo(_sent.Last()));
            Assert.AreEqual(TacSimPlanDraft.Stage.NoAnswer, _draft.State);
            _draft.Check();
            _draft.Observe(AnswerTo(_sent.Last()));
            _draft.File();
            NoAnswerComes();
            _draft.Observe(AnswerTo(_sent.Last()));
            Assert.AreEqual((TacSimPlanDraft.Stage.Filed, "Filed on the sailing plan."), (_draft.State, _draft.Words));
        }

        [Test]
        public void TakesNoAnswerToAnotherPlan_AndSaysWhenNoneCame()
        {
            AddAndCheck("Metals", Run);
            _draft.Observe(RecordedPortServer.Sample("port_plan.json"));
            Assert.AreEqual(TacSimPlanDraft.Stage.Checking, _draft.State);
            _now = TacSimPlanDraft.AnswerSecs;
            _draft.Tick();
            Assert.AreEqual((false, "The game did not answer. The log has what it said."), (_draft.CanFile, _draft.Words));
            _draft.Check();
            _draft.Observe(AnswerTo(_sent[1]));
            _draft.Close();
            Assert.IsFalse(_draft.IsOpen);
        }

        [Test]
        public void TheDeskShowsABoxForEachLimit_AndTheAnswerOfTheServerReachesIt()
        {
            using var server = new RecordedPortServer();
            JsonNode came = null;
            server.Client.OnPlanAnswered += frame => came = frame;
            server.Panel("port.plan", "keyframe", RecordedPortServer.Sample("port_plan.json"));
            server.Pass(1);
            Assert.AreEqual("check", came?.Str("act"));

            var root = new UnityEngine.GameObject("PlanDraftDesk");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.OnCommandSubmitted += _sent.Add;
                hud.BuildHud();
                var trade = new TacSim.World.TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                TacSimSecondPressTests.ReadEmptyPlan(hud);
                hud.OpenTradeAndSailingModal("CERES", openSailingTab: true);
                _sent.Clear();
                hud.PlanDraft.Add("Metals", Run);
                CollectionAssert.IsEmpty(_sent, "the player presses Check");
                hud.SailingPlanRowsForTests.Buttons("Check").Single().onClick.Invoke();
                hud.PlanDraft.Observe(AnswerTo(_sent[0]));
                var boxes = hud.SailingPlanRowsForTests.Boxes;
                CollectionAssert.AreEqual(new[] { "210", "250" }, boxes.Select(box => box.text));
                boxes[0].text = "190";
                boxes[0].onEndEdit.Invoke("190");
                hud.SailingPlanRowsForTests.Buttons("Check").Single().onClick.Invoke();
                StringAssert.Contains("max=190", _sent.Last());
                hud.PlanDraft.Observe(AnswerTo(_sent.Last()));
                hud.SailingPlanRowsForTests.Buttons("File All 3").Single().onClick.Invoke();
                StringAssert.StartsWith("+ship/order file rev=4 from=stickney buy metals 20 short=hold max=190;", _sent.Last());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
