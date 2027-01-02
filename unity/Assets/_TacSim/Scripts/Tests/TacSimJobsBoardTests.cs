using System;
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
    /// <summary>The job board in the client: whose board it is, the kinds with their counts, the tick, the picks of an escort, and each press.</summary>
    [TestFixture]
    internal sealed class TacSimJobsBoardTests
    {
        private const string Take19 = "job:haul:19:take", Take17 = "job:escort:17:take";

        private static void On(Action<ScreenStage> check, Action<ScreenStage> before = null) => JobsStage.With(TacSimJobsSection.Board, check, before);
        private static string Page(ScreenStage stage) => JobsStage.Page(stage);
        /// <summary>The words of the row with the pills.</summary>
        private static string Pills(ScreenStage stage) => TacSimPlanView.WordsOn((UnityEngine.RectTransform)Root(stage).Find(TacSimJobsBoardView.PillsName)).Replace("\n", " | ");
        private static UnityEngine.Transform Root(ScreenStage stage) => stage.Hud.Jobs.Host.Into.Find(TacSimJobsBoardView.PageName);
        private static bool Seen(ScreenStage stage, string part) => Root(stage).Find(part).gameObject.activeSelf;
        private static string[] Keys(ScreenStage stage) => stage.Hud.JobsBoard.List.Table.Standing.Select(row => row.Key).ToArray();
        private static void Kind(ScreenStage stage, string kind) => stage.PressNamed($"{TacSimJobsBoardView.PillsName}_{kind}");
        private static void Tick(ScreenStage stage) => stage.PressNamed(TacSimJobsBoardView.OnlyMineName);
        private static void Port(ScreenStage stage, string id)
        {
            stage.PressNamed(TacSimJobsBoardView.BoxName);
            stage.PressNamed($"{TacSimJobsBoardView.MenuName}_{id}");
        }

        // ---- The rows ---------------------------------------------------------------------------------------------------

        [Test]
        public void TheBoard_IsInTheOrderOfTheFeed_AlsoWhenALaterOnePaysMore() => On(stage =>
        {
            CollectionAssert.AreEqual(new[] { "job:haul:19", "job:retrieval:#585", "job:escort:20", "job:escort:17", "job:crew:#836", "job:survey:kerwan-f", "job:survey:juling-k", "job:survey:occator-p", "job:passage:#805" },
                Keys(stage).Where(key => key.StartsWith("job:") && !key.Contains(":with:")));
            StringAssert.StartsWith("Job board\n", Page(stage));
            StringAssert.Contains("9 of 9 shown", Page(stage));
            Assert.AreEqual(1, Board(stage).Count(row => row.Contains("It holds up the 3 jobs under it.")));
        });

        [Test]
        public void AHaul_NamesItsPayAndItsBond_AndIsTakenOnce_AndTheBoardIsReadAgain() => On(stage =>
        {
            PressTwice(stage, Take19, "takes the haul of 3 t of metal concentrate to Stickney Yards for 200 cr, and leaves a bond of 150 cr.", "+haul/accept 19 go");
            string asked = string.Join("\n", Asked(stage));
            StringAssert.Contains("board", asked);
            StringAssert.Contains("work", asked);
        });

        [Test]
        public void AFare_IsAskedForOnOnePress() => On(stage =>
        {
            Press(stage, "job:passage:#805:ask");
            CollectionAssert.AreEqual(new[] { "+passage/offer #805" }, Sent(stage));
        }, stage => Set(Frame(stage)["board"]["rows"].AsArray().Single(row => row.Str("kind") == "passage"), @"{""can_take"":true,""take_blocked_text"":null}"));

        /// <summary>A player who offers to work is written to, and the terminal stands over the line for that.</summary>
        [Test]
        public void WriteTo_SendsNothing_AndBeginsAPage() => On(stage =>
        {
            Press(stage, "job:crew:#836:write");
            CollectionAssert.IsEmpty(Sent(stage));
            CollectionAssert.IsEmpty(Asked(stage), "nothing has changed on the board");
            Assert.AreEqual(("page Hand=", false), (stage.Hud.CurrentChatInputTextForTests, stage.Hud.IsTradePanelOpen));
        });

        [Test]
        public void ARefusal_StandsUnderItsRow_UntilThePlayerTurnsToAnotherBoard() => On(stage =>
        {
            void Refused()
            {
                Press(stage, Take19);
                ScreenStage.AMoment();
                stage.PressAct(Take19);
                stage.Hud.Jobs.Hear(TacSimLogLine.OfServer("error", "The hold is full.", "The hold is full."));
            }
            Refused();
            StringAssert.Contains("The hold is full.", Board(stage).Single(row => row.StartsWith("Haul")));
            Kind(stage, "haul");
            StringAssert.DoesNotContain("The hold is full.", Page(stage));
        });

        [Test]
        public void AnotherKind_Port_OrSection_DropsTheFirstPress()
        {
            foreach (var turn in new Action<ScreenStage>[] { stage => Kind(stage, "haul"), stage => Port(stage, "ceres"), stage => { stage.PressNamed("Side_InHand"); stage.PressNamed("Side_Board"); }, Tick, stage => stage.Hud.OpenJobs(TacSimJobsSection.Board, "haul") })
                On(stage =>
                {
                    Press(stage, Take19);
                    StringAssert.Contains("Press again to send", Page(stage));
                    turn(stage);
                    stage.Pass(ScreenStage.SettleMs);
                    StringAssert.DoesNotContain("Press again to send", Page(stage));
                    Press(stage, Take19);
                    CollectionAssert.IsEmpty(Sent(stage), "it is a first press again");
                });
        }

        /// <summary>Nobody confirms what they could not read.</summary>
        [Test]
        public void TheSentenceOfTheLastRow_ComesIntoSight() => On(stage =>
        {
            var list = stage.Hud.JobsBoard.List;
            Assert.AreEqual(0f, list.Down);
            string last = Keys(stage).Last();
            var at = list.Table.PlaceOf(last).Value;
            Assert.Greater(at.Top + at.Height, 420f);
            Press(stage, $"{last}:take");
            Assert.IsNotNull(list.Deed);
            Assert.Greater(list.Down, 0f);
            Assert.LessOrEqual(list.Deed.Value.Needs, stage.Hud.Jobs.Host.Size.y - TacSimKitBox.Height - TacSimKitPills.Height - 16f);
        }, stage => Rows(stage, "board", Enumerable.Range(0, 12).Select(i => Job("board", "19", $@"{{""job"":""{i + 50}""}}")).ToArray()));

        // ---- The picks of an escort -------------------------------------------------------------------------------------

        [Test]
        public void TheShipOfAnEscort_IsPicked_AndAnotherPickIsAnotherAct() => On(stage =>
        {
            Assert.IsFalse(ActButton(stage, Take17).Button.interactable);
            StringAssert.Contains(TacSimJobRows.PickGuard, Page(stage));
            void Pick(string hull)
            {
                ScreenStage.AMoment();
                stage.Hud.JobsBoard.List.Table.OpenOf($"job:escort:17:with:{hull}").onClick.Invoke();
            }
            Pick("#468");
            Press(stage, Take17);
            StringAssert.Contains("with the Sentry for 100 cr", Page(stage));
            Pick("#567");
            Pick("#468");
            StringAssert.DoesNotContain("Press again", Page(stage));
            Pick("#567");
            PressTwice(stage, Take17, "takes the escort of Poster Moth at Ahuna Flank with the OWP-TV-02 for 100 cr.", "+escort/accept 17 with=#567 go");
        });

        [Test]
        public void ThePick_IsGone_WhenThatShipCanGoNoLonger() => On(stage =>
        {
            stage.Hud.JobsBoard.PickGuard("escort:17", "#567");
            Assert.IsTrue(ActButton(stage, Take17).Button.interactable);
            var with = Frame(stage)["board"]["rows"].AsArray().Single(row => row.Str("job") == "17")["escort"]["with"];
            with.Add(JsonNode.Parse(@"{""hull_id"":""#600"",""hull_name"":""Wren"",""can_take"":true,""take_blocked_text"":null}"));
            Set(with[1], @"{""can_take"":false,""take_blocked_text"":""It is in the yard.""}");
            Changed(stage, "board");
            Assert.IsFalse(ActButton(stage, Take17).Button.interactable);
            StringAssert.Contains(TacSimJobRows.PickGuard, Page(stage));
        });

        // ---- The kinds and the tick -------------------------------------------------------------------------------------

        [Test]
        public void WhileAllJobsAreHere_EachKindHasItsCount_AndIsShownWithoutAQuestion() => On(stage =>
        {
            Assert.AreEqual("All 9 | Haul 1 | Escort 2 | Retrieval 1 | Survey 3 | Passage 1 | Crew 1", Pills(stage));
            Kind(stage, "survey");
            CollectionAssert.IsEmpty(Asked(stage));
            CollectionAssert.AreEqual(new[] { "job:survey:kerwan-f", "job:survey:juling-k", "job:survey:occator-p" }, Keys(stage).Where(key => key.StartsWith("job:")));
            StringAssert.Contains("3 of 9 shown", Page(stage));
            Kind(stage, "all");
            StringAssert.Contains("9 of 9 shown", Page(stage));
            CollectionAssert.IsEmpty(Asked(stage));
        });

        [Test]
        public void AKindThatNobodyPosted_StaysWithItsZero_AndSaysSo() => On(stage =>
        {
            StringAssert.Contains("Survey 0", Pills(stage));
            Kind(stage, "survey");
            StringAssert.Contains("No survey is posted here.", Page(stage));
            StringAssert.Contains("0 of 1 shown", Page(stage));
        }, stage => Rows(stage, "board", Job("board", "19")));

        /// <summary>32 rows of 41 tell nothing of how many there are of a kind, so then the server is asked.</summary>
        [Test]
        public void OfABoardThatWasCut_AKindIsAnotherQuestion_AndHasNoCount() => On(stage =>
        {
            Assert.AreEqual("All 41 | Haul | Escort | Retrieval | Survey | Passage | Crew", Pills(stage));
            StringAssert.Contains("9 of 41 shown", Page(stage));
            StringAssert.DoesNotContain("more not shown", Page(stage));
            stage.Server.FramesBy[Feed] = query =>
            {
                if (query.Str("kind") != "survey") return null;
                var frame = Frame(stage).Clone();
                frame["board"]["rows"] = ListOf(new[] { Job("board", "kerwan-f") });
                Set(frame["board"], @"{""total"":1,""more_posted"":false,""truncated"":false}");
                return frame;
            };
            Kind(stage, "survey");
            var asked = Asked(stage);
            Assert.AreEqual(1, asked.Length);
            StringAssert.Contains(@"""kind"":""survey""", asked[0]);
            StringAssert.Contains("1 of 1 shown", Page(stage));
            Assert.AreEqual("All 41 | Haul | Escort | Retrieval | Survey | Passage | Crew", Pills(stage));
            Assert.AreEqual(41, stage.Hud.JobsState.CountOf(TacSimJobsSection.Board));
        }, stage => Set(Frame(stage)["board"], @"{""total"":41,""more_posted"":true,""truncated"":true}"));

        [Test]
        public void TheTick_HidesWhatIsRefused_AndKeepsAPersonWhomNobodyJudges() => On(stage =>
        {
            Tick(stage);
            CollectionAssert.AreEqual(new[] { "job:haul:19", "job:retrieval:#585", "job:escort:20", "job:escort:17", "job:crew:#836" }, Keys(stage).Where(key => key.StartsWith("job:") && !key.Contains(":with:")));
            StringAssert.Contains("5 of 9 shown", Page(stage));
            StringAssert.Contains("Survey 3", Pills(stage), "the kinds count what is posted");
            Kind(stage, "survey");
            StringAssert.Contains(TacSimJobsBoardView.NoneToTake, Page(stage));
            CollectionAssert.IsEmpty(Asked(stage), "the server is not asked for it");
            Tick(stage);
            StringAssert.DoesNotContain(TacSimJobsBoardView.NoneToTake, Page(stage));
        });

        // ---- Whose board --------------------------------------------------------------------------------------------------

        [Test]
        public void TheBoardOfAnotherPort_IsAskedFor_AndHereIsThatOfThePlayer() => On(stage =>
        {
            Assert.AreEqual("Here: Ceres Freeport", stage.Hud.JobsBoard.Box.Shown);
            stage.PressNamed(TacSimJobsBoardView.BoxName);
            var ports = stage.Hud.JobsBoard.Menu.Shown.Split('\n');
            Assert.AreEqual("✓ Here: Ceres Freeport", ports[0]);
            CollectionAssert.AreEqual(ports.Skip(1).OrderBy(name => name, StringComparer.OrdinalIgnoreCase), ports.Skip(1));
            CollectionAssert.AreEquivalent(TacSimReference.MarketPortIds.Select(TacSimReference.PortName), ports.Skip(1));
            stage.PressNamed($"{TacSimJobsBoardView.MenuName}_stickney");
            var asked = Asked(stage);
            Assert.AreEqual(1, asked.Length);
            StringAssert.Contains(@"""venue"":""stickney""", asked[0]);
            StringAssert.DoesNotContain("kind", asked[0]);
            Assert.AreEqual("Stickney Yards", stage.Hud.JobsBoard.Box.Shown);
            Port(stage, "here");
            Assert.AreEqual(((string)null, "Here: Ceres Freeport"), (stage.Hud.JobsState.Venue, stage.Hud.JobsBoard.Box.Shown));
        });

        private static void AtNoMarket(ScreenStage stage)
        {
            Rows(stage, "board");
            Set(Frame(stage), @"{""venue"":null,""port"":null,""port_name"":null}");
            Set(Frame(stage)["board"], @"{""venue"":null,""port"":null,""port_name"":null}");
        }

        [Test]
        public void AwayFromAMarket_APortHasToBePicked_AndHereCannot() => On(stage =>
        {
            StringAssert.Contains(TacSimJobsBoardView.Away, Page(stage));
            StringAssert.DoesNotContain("No job is posted", Page(stage));
            Assert.AreEqual((false, false, "Pick a port"), (Seen(stage, TacSimJobsBoardView.PillsName), Seen(stage, TacSimJobsBoardView.OnlyMineName), stage.Hud.JobsBoard.Box.Shown));
            stage.PressNamed(TacSimJobsBoardView.BoxName);
            StringAssert.StartsWith($"Here | {TacSimJobsBoardView.NoMarket}\n", stage.Hud.JobsBoard.Menu.Shown, "without a check");
            Assert.Throws<InvalidOperationException>(() => stage.PressNamed($"{TacSimJobsBoardView.MenuName}_here"));
            stage.Server.FramesBy[Feed] = query =>
            {
                if (query.Str("venue") != "stickney") return null;
                var frame = Frame(stage).Clone();
                frame["board"] = RecordedPortServer.Sample("port_jobs_passage.json")["board"];
                return frame;
            };
            stage.PressNamed($"{TacSimJobsBoardView.MenuName}_stickney");
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("Leila Mensah", Page(stage));
            StringAssert.Contains("All 1", Pills(stage));
        }, AtNoMarket);

        // ---- The port of the plan ---------------------------------------------------------------------------------------

        [Test]
        public void TheWordsOfThePlan_StandForThePickedTrip() => On(stage =>
        {
            StringAssert.DoesNotContain(TacSimJobRows.PlanPort, Page(stage));
            stage.Hud.PickTripTo("stickney");
            stage.Hud.OpenJobs();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(3, Board(stage).Count(row => row.Contains(TacSimJobRows.PlanPort)));
            stage.Hud.PickTripTo("luna");
            stage.Hud.OpenJobs();
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.DoesNotContain(TacSimJobRows.PlanPort, Page(stage));
        }, stage => Commanded(stage)["orders_plan"] = JsonNode.Null);

        [Test]
        public void ThePortOfTheQuest_IsNoPortOfThePlan() => On(stage =>
        {
            Assert.AreEqual("stickney", stage.Hud.PortOfTheQuest);
            Assert.IsTrue(Board(stage).Any(row => row.Contains("to Stickney Yards")));
            StringAssert.DoesNotContain(TacSimJobRows.PlanPort, Page(stage));
        }, stage =>
        {
            Commanded(stage)["orders_plan"] = JsonNode.Null;
            string step = TradeCallStage.Step("trade", "metals", 60, @"""origin"":""ceres"",""destination"":""stickney""", @"{""have"":0,""need"":60,""stage"":""sell""}").Replace(@"""instructions"":""""", @"""instructions"":""+ship/plan stickney""");
            stage.Server.Frames["tacsim.quests"] = JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{TradeCallStage.Quest(step, title: "A run")}]}}");
        });

        private static JsonNode Commanded(ScreenStage stage) => stage.Server.Frames["port.fleet"]["hulls"]["rows"].AsArray().Single(row => row.Bool("is_commanded"));

        /// <summary>A plan can go over several ports, and each of them counts. Where only the quest goes on does not.</summary>
        [Test]
        public void TheWordsOfThePlan_StandForEachDepartureThatIsLeft() => On(stage =>
        {
            Assert.AreEqual("luna stickney", string.Join(" ", TacSimJobsBoardView.PlanPorts(stage.Hud).OrderBy(port => port)));
            Assert.AreEqual(3, Board(stage).Count(row => row.Contains(TacSimJobRows.PlanPort)));
        }, stage => Commanded(stage)["orders_plan"] = HullsFeed.Plan("running", 0, HullsFeed.Step(1, "depart for Aitken Highport", HullsFeed.Depart("luna")), HullsFeed.Step(2, "depart for Stickney Yards", HullsFeed.Depart("stickney"))));

        // ---- States ---------------------------------------------------------------------------------------------------------

        [Test]
        public void WithoutAnAnswer_OneListSaysWhy_AndNothingElseStandsThere()
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "jobs" });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            Fill(stage);
            stage.Hud.OpenJobs(TacSimJobsSection.Board);
            StringAssert.Contains("Loading...", Page(stage));
            void Alone() => Assert.IsFalse(Seen(stage, TacSimJobsBoardView.BoxName) || Seen(stage, TacSimJobsBoardView.PillsName) || Seen(stage, TacSimJobsBoardView.OnlyMineName));
            Alone();
            stage.Hud.CloseTradeTerminal();
            stage.Server.Refusal = "Too many requests. Wait a moment.";
            stage.Hud.OpenJobs(TacSimJobsSection.Board);
            stage.Pass(ScreenStage.SettleMs);
            Alone();
            StringAssert.Contains("Too many requests. Wait a moment.", Page(stage));
            StringAssert.Contains(TacSimKitList.TryAgain, Page(stage));
            StringAssert.DoesNotContain("No job", Page(stage));
        }

        [Test]
        public void AnOldAnswer_StaysInSight_AndNothingCanBeTaken() => On(stage =>
        {
            stage.Server.Refusal = "Too many requests. Wait a moment.";
            stage.Hud.Jobs.AskAgain();
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("This may be out of date. Too many requests. Wait a moment.", Page(stage));
            StringAssert.Contains("3 t of metal concentrate", Page(stage));
            Assert.IsFalse(ActButton(stage, Take19).Button.interactable);
            Assert.IsTrue(ActButton(stage, "job:crew:#836:write").Button.interactable, "it sends nothing");
        });

        [Test]
        public void AnEmptyBoard_AndOneThatCannotBeReadWhole()
        {
            On(stage => StringAssert.Contains("No job is posted here.", Page(stage)), stage => Rows(stage, "board"));
            On(stage =>
            {
                StringAssert.Contains(TacSimJobsPage.NotAllRead, Page(stage));
                StringAssert.Contains("9 shown", Page(stage));
                StringAssert.DoesNotContain("of 9", Page(stage));
                Assert.AreEqual("All | Haul | Escort | Retrieval | Survey | Passage | Crew", Pills(stage), "nobody knows how many there are");
            }, stage => Set(Frame(stage)["board"], @"{""record_unreadable"":true}"));
            On(stage =>
            {
                StringAssert.Contains(TacSimJobsPage.NotAllRead, Page(stage));
                StringAssert.DoesNotContain("No job", Page(stage));
            }, stage =>
            {
                Rows(stage, "board");
                Set(Frame(stage)["board"], @"{""record_unreadable"":true}");
            });
        }

        [Test]
        public void AnotherCharacter_FindsNoPickOfTheLastOne() => On(stage =>
        {
            stage.Hud.JobsBoard.PickGuard("escort:17", "#567");
            Kind(stage, "escort");
            Tick(stage);
            stage.Hud.ResetSessionState();
            stage.Hud.JobsState.Ask(null, null);
            Assert.AreEqual(((string)null, false), (stage.Hud.JobsState.Kind, stage.Hud.JobsState.OnlyMine));
            stage.Hud.OpenJobs(TacSimJobsSection.Board);
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsFalse(ActButton(stage, Take17).Button.interactable);
        });

        [Test]
        public void NoWordOfThePage_SaysWhatIsBest_AndNothingIsAmber() => On(stage =>
        {
            Assert.IsFalse(Regex.IsMatch(TacSimPlanView.WordsOn((UnityEngine.RectTransform)Root(stage)), @"\b(best|recommended|weapon|she|IC)\b", RegexOptions.IgnoreCase));
            Assert.IsFalse(Root(stage).GetComponentsInChildren<UnityEngine.UI.Graphic>().Any(one => one.color.Equals(TacSimPalette.Amber)));
        });
    }
}
