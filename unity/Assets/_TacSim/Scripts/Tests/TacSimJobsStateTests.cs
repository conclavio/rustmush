using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>What the tab Jobs &amp; crew asks the server for and when, what its sidebar counts, the band of the quest, and every way in. The pages are stand-ins.</summary>
    [TestFixture]
    internal sealed class TacSimJobsStateTests
    {
        /// <summary>The ships are for the filed plan: the board says which jobs end at a port of it.</summary>
        private const string Opening = "port.jobs board work | port.fleet passengers hulls", OneKind = "survey";
        private static readonly int? None = null;

        /// <summary>The client beside the recorded server, in the Exchange Hall, with the window closed.</summary>
        private static void With(Action<ScreenStage, TacSimJobsState> check, Action<RecordedPortServer> before = null, bool stands = true)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "jobs-state", Before = one => before?.Invoke(one.Server) });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            if (stands) DeskStandIn.Fill(stage.Hud.Jobs, TacSimMoneySections.Ids(TacSimJobsSection.Board));
            stage.Server.Asked.Clear();
            check(stage, stage.Hud.JobsState);
        }

        /// <summary>What was asked since the last time, without what the window asks for on every tab: `feed [parameters] sections`.</summary>
        private static string Asks(ScreenStage stage)
        {
            stage.Pass(ScreenStage.SettleMs);
            var said = new List<string>();
            foreach (string ask in stage.Server.Asked)
            {
                string feed = ask.Substring(0, ask.IndexOf(' '));
                var of = JsonNode.Parse(ask.Substring(feed.Length + 1));
                if (feed != "port.jobs" && feed != "port.fleet" && feed != "port.operations" && feed != "port.finance" && feed != "party") continue;
                string with = string.Concat(of.AsObject().Where(pair => pair.Key != "sections").OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value.AsString(pair.Value.ToJson())} "));
                said.Add($"{feed} {with}{string.Join(" ", of["sections"].AsArray().Select(one => one.AsString()))}");
            }
            stage.Server.Asked.Clear();
            return string.Join(" | ", said);
        }

        private static string Opens(ScreenStage stage, TacSimJobsSection section)
        {
            stage.Hud.OpenJobs(section);
            return Asks(stage);
        }

        private static JsonNode List(int? total, bool unreadable = false) => JsonNode.Parse($@"{{""rows"":[],""total"":{(total?.ToString() ?? "null")},""truncated"":false,""record_unreadable"":{(unreadable ? "true" : "false")}}}");

        // ---- What it asks for -------------------------------------------------------------------------------------------

        [Test]
        public void WhenTheTabOpens_ItAsksOnce_ForWhatTheSidebarCounts() => With((stage, _) =>
        {
            Assert.AreEqual(Opening, Opens(stage, TacSimJobsSection.Board));
            Assert.AreEqual(string.Empty, Asks(stage), "and not again");
            stage.Hud.CloseTradeTerminal();
            Assert.AreEqual(string.Empty, Asks(stage));
            stage.Hud.OpenJobs();
            Assert.AreEqual(Opening, Asks(stage), "no hint tells of the board, so it is read anew");
        });

        [Test]
        public void EachSection_AsksForItsOwn_OnlyWhileItIsOpen() => With((stage, _) =>
        {
            Opens(stage, TacSimJobsSection.Board);
            foreach (var (section, asks) in new[]
            {
                (TacSimJobsSection.InHand, string.Empty), (TacSimJobsSection.Crew, "port.jobs crew_for_hire crew"), (TacSimJobsSection.Passengers, string.Empty),
                (TacSimJobsSection.Salvage, "port.operations salvage used_hulls"), (TacSimJobsSection.Post, string.Empty),
            }) Assert.AreEqual(asks, Opens(stage, section), section.ToString());
            stage.Server.Change("port.jobs/crew", "port.operations/salvage");
            Assert.AreEqual(string.Empty, Asks(stage), "neither is on the screen");
        });

        [Test]
        public void TheFinishedPassages_AreASecondQuestion_AndTheOthersAreCounted() => With((stage, state) =>
        {
            Opens(stage, TacSimJobsSection.Passengers);
            state.ShowsFinished = true;
            Assert.AreEqual("port.fleet include_completed_passengers=true passengers", Asks(stage));
            Assert.AreEqual(string.Empty, Asks(stage));
            Assert.AreEqual((PortSectionState.Data, PortSectionState.Data), (state.Finished.State, state.Passengers.State));
            Assert.AreEqual(1, state.CountOf(TacSimJobsSection.Passengers));
            Assert.AreEqual("port.fleet hulls", Opens(stage, TacSimJobsSection.Board));
            stage.Server.Change("port.fleet/passengers");
            Assert.AreEqual("port.fleet passengers", Asks(stage), "the finished ones are not on the screen");
        });

        [TestCase("Haul", "port.finance accounts assets")]
        [TestCase("Escort", "port.fleet hulls | port.operations rigs | port.finance accounts assets")]
        [TestCase("Authorize", "port.fleet hulls | port.operations rigs | port.finance accounts assets | party parties")]
        [TestCase("Retrieval", "port.fleet hulls | port.finance accounts assets")]
        [TestCase("Evidence", "party parties")]
        public void TheListsOfAForm_AreAskedFor_OnlyWhileItLiesOpen(string name, string asks) => With((stage, state) =>
        {
            var form = (TacSimJobsForm)Enum.Parse(typeof(TacSimJobsForm), name);
            bool posts = form == TacSimJobsForm.Haul || form == TacSimJobsForm.Escort;
            var (its, other) = posts ? (TacSimJobsSection.Post, TacSimJobsSection.Salvage) : (TacSimJobsSection.Salvage, TacSimJobsSection.Post);
            state.Form = form;
            StringAssert.DoesNotContain("parties", Opens(stage, TacSimJobsSection.Board));
            Opens(stage, its);
            state.Form = TacSimJobsForm.None;
            Assert.AreEqual(string.Empty, Asks(stage));
            state.Form = form;
            Assert.AreEqual(asks, Asks(stage));
            Assert.AreEqual(string.Empty, Asks(stage), "once");
            Assert.AreEqual(posts ? "port.operations salvage used_hulls" : string.Empty, Opens(stage, other), "a form counts only in its own section");
        });

        [Test]
        public void Refresh_AsksAgain_ForAllThatIsOnTheScreen() => With((stage, _) =>
        {
            Opens(stage, TacSimJobsSection.Crew);
            stage.PressNamed(TacSimTerminal.RefreshName);
            Assert.AreEqual("port.jobs board work crew_for_hire crew | port.fleet passengers", Sorted(Asks(stage)));
        });

        /// <summary>The store asks in the order in which it first heard of each section, and the older desk of the tab asks for the same ones.</summary>
        private static string Sorted(string asks) => string.Join(" | ", asks.Split(new[] { " | " }, StringSplitOptions.None).OrderByDescending(ask => ask.StartsWith("port.jobs")));

        [Test]
        public void AnotherRoom_AsksAgain_ForWhatGoesByThePlace() => With((stage, _) =>
        {
            Opens(stage, TacSimJobsSection.Salvage);
            Walk(stage, "#911");
            string asked = Asks(stage);
            foreach (string one in new[] { "board", "salvage", "passengers" }) StringAssert.Contains(one, asked);
            StringAssert.DoesNotContain("work", asked);
            StringAssert.DoesNotContain("crew", asked);
        });

        private static void Walk(ScreenStage stage, string id)
        {
            var room = stage.Parts["rooms"]["exchange"].Clone();
            room["id"] = JsonNode.FromString(id);
            stage.Tell("room", room);
        }

        [Test]
        public void AfterAnAct_TheBoardAndItsOwnSectionAreReadAgain() => With((stage, state) =>
        {
            Opens(stage, TacSimJobsSection.Crew);
            var act = state.Wire(new TacSimAct { Id = "crew:#802:discharge", Label = "Discharge", Command = "+sortie/discharge #802" }, () => state.Crew, TacSimJobsSection.Crew);
            Assert.AreSame(state.Crew, act.Reads());
            act.After();
            Assert.AreEqual("port.jobs board crew_for_hire crew", Asks(stage));
            stage.Server.Refusal = "Too many requests. Wait a moment.";
            stage.Hud.Jobs.AskAgain();
            Asks(stage);
            Assert.IsFalse(state.Wire(new TacSimAct { Command = "+sortie/discharge #802" }, () => state.Crew, TacSimJobsSection.Crew).IsOn, "what stands there may be out of date");
        });

        // ---- Whose board ------------------------------------------------------------------------------------------------

        [Test]
        public void APick_IsAskedForOnce_AndNeverShowsTheAnswerOfAnotherOne() => With((stage, state) =>
        {
            Opens(stage, TacSimJobsSection.Board);
            var all = state.Board;
            Assert.AreEqual((PortSectionState.Data, 9), (all.State, state.CountOf(TacSimJobsSection.Board)));
            state.Ask(null, OneKind);
            Assert.AreEqual((PortSectionState.Data, false, string.Empty), (state.Board.State, state.AsksForOneKind, Asks(stage)), "all jobs are here already");
            state.Ask(null, null);
            MoreThanItSends(stage, true);
            state.AskAgain(TacSimJobsSection.Board);
            Asks(stage);
            state.Ask(null, OneKind);
            Assert.AreEqual((PortSectionState.Loading, true), (state.Board.State, state.AsksForOneKind));
            Assert.AreEqual(9, state.CountOf(TacSimJobsSection.Board), "the number of all jobs stays");
            stage.Server.Frames["port.jobs"]["board"] = List(3);
            stage.Server.Frames["port.jobs"]["board"]["venue"] = JsonNode.FromString("ceres");
            Assert.AreEqual("port.jobs kind=survey board", Asks(stage));
            Assert.AreEqual((3L, 9, 9L), (state.Board.Data.Long("total"), state.CountOf(TacSimJobsSection.Board), state.Whole.Long("total")));
            state.Ask(null, OneKind);
            state.Ask(string.Empty, OneKind);
            Assert.AreEqual(string.Empty, Asks(stage), "the same pick again");
            state.Ask("stickney", OneKind);
            Assert.AreEqual((true, None), (state.Whole == null, state.CountOf(TacSimJobsSection.Board)), "nobody has read all jobs of that port");
            Assert.AreEqual("port.jobs venue=stickney board", Asks(stage), "the one kind is asked for only when the board does not have all");
            Assert.AreEqual(3, state.CountOf(TacSimJobsSection.Board));
            MoreThanItSends(stage, true);
            state.AskAgain(TacSimJobsSection.Board);
            Assert.AreEqual("port.jobs venue=stickney board | port.jobs kind=survey venue=stickney board", Asks(stage), "now it does not");
            state.Ask("stickney", null);
            Assert.AreEqual("port.jobs venue=stickney board", Asks(stage));
            Assert.AreEqual(3, state.CountOf(TacSimJobsSection.Board));
            Assert.AreEqual(("stickney", (string)null), (state.Venue, state.Kind));
        });

        private static void MoreThanItSends(ScreenStage stage, bool more) => stage.Server.Frames["port.jobs"]["board"]["more_posted"] = JsonNode.FromBool(more);

        /// <summary>No hint tells of the time of a job on the board either.</summary>
        [Test]
        public void AJobOfTheBoardThatRunsOut_IsAskedAboutOnce() => With((stage, _) =>
        {
            Opens(stage, TacSimJobsSection.Board);
            MoneyStage.After(stage, 50f);
            Assert.AreEqual(string.Empty, Asks(stage));
            MoneyStage.After(stage, 15f);
            Assert.AreEqual("port.jobs board", Asks(stage));
            Assert.AreEqual(string.Empty, Asks(stage));
        }, server =>
        {
            var frame = server.Frames["port.jobs"];
            frame["board"]["rows"][0]["term"] = JsonNode.Parse($@"{{""kind"":""by"",""deadline_ic"":{frame.Long("now_ic") + 60 * 24}}}");
        });

        [Test]
        public void APickBeforeTheTabOpens_IsAskedForWhenItDoes() => With((stage, state) =>
        {
            stage.Hud.OpenJobs(TacSimJobsSection.Board, OneKind);
            Assert.AreEqual(Opening, Asks(stage), "whether all of them come with the board is not known before");
            Assert.AreEqual((OneKind, (int?)9), (state.Kind, state.CountOf(TacSimJobsSection.Board)));
            stage.Hud.OpenJobs(TacSimJobsSection.Crew);
            Assert.AreEqual(OneKind, state.Kind, "a way to another section leaves the pick");
        });

        [Test]
        public void AtAnotherPort_TheBoardIsThatOfThePlayersPortAgain() => With((stage, state) =>
        {
            Opens(stage, TacSimJobsSection.Board);
            state.Ask("luna", OneKind);
            Asks(stage);
            Walk(stage, "#912");
            Asks(stage);
            Assert.AreEqual(("luna", OneKind), (state.Venue, state.Kind), "a walk in the same port leaves it");
            MoveTo(stage, "stickney");
            StringAssert.Contains("port.jobs board", Asks(stage));
            Assert.AreEqual(((string)null, OneKind, (int?)9), (state.Venue, state.Kind, state.CountOf(TacSimJobsSection.Board)));
        });

        [Test]
        public void TheBoardOfThePortThatThePlayerLeft_IsNotShown_AsThatOfThisOne() => With((stage, state) =>
        {
            Opens(stage, TacSimJobsSection.Board);
            Assert.AreEqual("ceres", state.Board.Data.Str("venue"));
            // The answer takes longer than the news of the port.
            stage.Server.Frames["port.trade"]["venue"] = JsonNode.FromString("stickney");
            stage.Server.Change("port.trade/listings");
            for (int i = 0; i < 400 && stage.Hud.Trade.ActiveVenue != "stickney"; i++) stage.Pass(10);
            stage.Pass(1);
            Assert.AreEqual((PortSectionState.Loading, true, None), (state.Board.State, state.Whole == null, state.CountOf(TacSimJobsSection.Board)));
            stage.Server.Frames["port.jobs"]["board"] = List(5);
            stage.Server.Frames["port.jobs"]["board"]["venue"] = JsonNode.FromString("stickney");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(5, state.CountOf(TacSimJobsSection.Board));
        });

        private static void MoveTo(ScreenStage stage, string port)
        {
            stage.Server.Frames["port.trade"]["venue"] = JsonNode.FromString(port);
            stage.Server.Change("port.trade/listings");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(port, stage.Hud.Trade.ActiveVenue);
        }

        // ---- The sidebar ------------------------------------------------------------------------------------------------

        [TestCase(5, "5")]
        [TestCase(0, "0")]
        [TestCase(null, "")]
        public void TheSidebar_CountsWhatIsKnown(int? total, string says) => With((stage, state) =>
        {
            stage.Hud.OpenJobs();
            Assert.AreEqual("[Board]\nIn hand\nCrew\nPassengers\nSalvage\nPost a job", stage.Hud.Jobs.Host.Side.Shown, "nobody has answered");
            stage.Pass(ScreenStage.SettleMs);
            string number = says.Length > 0 ? " " + says : string.Empty;
            Assert.AreEqual($"[Board]{number}\nIn hand{number}\nCrew\nPassengers{number}\nSalvage\nPost a job", stage.Hud.Jobs.Host.Side.Shown);
        }, server => Count(server, total, unreadable: false));

        private static void Count(RecordedPortServer server, int? total, bool unreadable)
        {
            server.Frames["port.jobs"]["board"] = List(total, unreadable);
            server.Frames["port.jobs"]["board"]["venue"] = JsonNode.FromString("ceres");
            server.Frames["port.jobs"]["work"] = List(total, unreadable);
            server.Frames["port.fleet"]["passengers"] = List(total, unreadable);
        }

        [Test]
        public void ARecordThatCannotBeRead_AndNoMarket_HaveNoNumber()
        {
            With((stage, state) =>
            {
                Opens(stage, TacSimJobsSection.Board);
                Assert.IsTrue(Sections.All(section => state.CountOf(section) == null));
            }, server => Count(server, 5, unreadable: true));
            With((stage, state) =>
            {
                Opens(stage, TacSimJobsSection.Board);
                Assert.AreEqual((None, (int?)0), (state.CountOf(TacSimJobsSection.Board), state.CountOf(TacSimJobsSection.InHand)));
            }, server =>
            {
                Count(server, 0, unreadable: false);
                server.Frames["port.jobs"]["board"]["venue"] = JsonNode.Null;
            });
        }

        private static IEnumerable<TacSimJobsSection> Sections => (TacSimJobsSection[])Enum.GetValues(typeof(TacSimJobsSection));

        [Test]
        public void ARefusal_IsNoNumber_AndNoAnswerHasAnAge() => With((stage, state) =>
        {
            Assert.AreEqual(0d, state.PassedOf(state.Work));
            stage.Server.Refusal = "Too many requests. Wait a moment.";
            Opens(stage, TacSimJobsSection.Board);
            Assert.AreEqual(PortSectionState.Refused, state.Work.State);
            Assert.IsTrue(Sections.All(section => state.CountOf(section) == null));
        });

        // ---- Another character ------------------------------------------------------------------------------------------

        [Test]
        public void AnotherCharacter_FindsNothingOfTheLastOne() => With((stage, state) =>
        {
            Opens(stage, TacSimJobsSection.Passengers);
            (state.OnlyMine, state.ShowsFinished, state.Form) = (true, true, TacSimJobsForm.Escort);
            state.Ask("luna", OneKind);
            stage.Hud.ResetSessionState();
            Assert.AreEqual(((string)null, (string)null, true, false, false, TacSimJobsForm.None), (state.Venue, state.Kind, state.Whole == null, state.OnlyMine, state.ShowsFinished, state.Form));
            Assert.AreEqual("Board", stage.Hud.Jobs.OpenSection);
        });

        // ---- The ways in ------------------------------------------------------------------------------------------------

        private static string BodyOf(ScreenStage stage) => stage.Hud.Terminal.Root.transform.Cast<Transform>().Single(one => (one.name.EndsWith("TabBody") || one.name == TacSimHudController.JobsBodyName) && one.gameObject.activeSelf).name;

        /// <summary>Until each section has its page the player sees no change.</summary>
        [Test]
        public void TheOlderTabStays_UntilTheLastPageIsIn() => With((stage, _) =>
        {
            var hud = stage.Hud;
            var pages = TacSimMoneySections.Ids(TacSimJobsSection.Board).ToList();
            DeskStandIn.Fill(hud.Jobs, pages.Take(5));
            hud.OpenJobs(TacSimJobsSection.Crew, OneKind);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(("JobsTabBody", TradeTerminalTab.Jobs, (string)null, false), (BodyOf(stage), hud.ActiveTradeTab, hud.JobsState.Kind, hud.Jobs.IsOpen));
            Assert.IsFalse(stage.Hud.Terminal.Root.GetComponentsInChildren<Transform>(true).First(one => one.name == TacSimTerminal.RefreshName).gameObject.activeSelf);
            StringAssert.Contains("crew_for_hire", Asks(stage), "the older body asks for its own");
            hud.CloseTradeTerminal();
            DeskStandIn.Fill(hud.Jobs, pages.Skip(5));
            stage.Server.Asked.Clear();
            hud.OpenJobs(TacSimJobsSection.InHand);
            Assert.AreEqual("port.jobs board work | port.fleet passengers", Asks(stage), "the older body asks for nothing any more");
            Assert.AreEqual(TacSimHudController.JobsBodyName, BodyOf(stage));
        }, stands: false);

        [Test]
        public void EachWayIn_OpensItsSection_AndElseTheLastOne() => With((stage, state) =>
        {
            var hud = stage.Hud;
            string Does(Action way)
            {
                way();
                stage.Pass(ScreenStage.SettleMs);
                return $"{BodyOf(stage)} {hud.Jobs.OpenSection} {state.Kind}".TrimEnd();
            }
            string desk = TacSimHudController.JobsBodyName;
            Assert.AreEqual($"{desk} Board", Does(() => hud.OpenJobs()), "the first time");
            Assert.AreEqual($"{desk} Salvage", Does(() => stage.PressNamed("Side_Salvage")));
            hud.CloseTradeTerminal();
            Assert.AreEqual($"{desk} Salvage", Does(() => hud.OpenTerminal(TradeTerminalTab.Jobs)), "the last one of this session");
            Assert.AreEqual($"{desk} Board survey", Does(() => hud.OpenJobs(TacSimJobsSection.Board, OneKind)));
            Assert.AreEqual($"{desk} InHand survey", Does(() => hud.OpenJobsFromCargo(inHand: true)));
            Assert.AreEqual($"{desk} Board survey", Does(() => hud.OpenJobsFromCargo(inHand: false)));
            Assert.AreEqual("MoneyTabBody Board survey", Does(() => stage.PressNamed("TradeTab_Money")));
            Assert.AreEqual($"{desk} Board survey", Does(() => stage.PressNamed("TradeTab_Jobs")));
            Assert.AreEqual("Jobs and crew", hud.TradeTitleSnapshot);
            CollectionAssert.IsEmpty(stage.Server.Commands.Where(line => !line.StartsWith("+quest/")), "a way in sends nothing");
        });

        [Test]
        public void TheWindowDoesTheSameForThisTab_AsForTheOthers()
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "jobs-ways" });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            var pages = DeskStandIn.Fill(stage.Hud.Jobs, TacSimMoneySections.Ids(TacSimJobsSection.Board));
            var (hud, page) = (stage.Hud, pages["Board"]);
            hud.OpenJobs();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("Board", string.Join(" ", pages.Where(one => one.Value.IsShown).Select(one => one.Key)));
            typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(hud, null);
            Assert.AreEqual(1, page.Follows);
            int asks = page.Asks;
            stage.PressNamed(TacSimTerminal.RefreshName);
            Assert.AreEqual(asks + 1, page.Asks);
            int draws = page.Draws;
            stage.Server.Change("port.jobs/work");
            stage.Pass(ScreenStage.SettleMs);
            Assert.Greater(page.Draws, draws);

            // A list goes first, and then the window. It closes with the tab, the help and the window too.
            page.IsOpen = true;
            hud.LeaveTradeTerminal();
            Assert.AreEqual((false, true), (page.IsOpen, hud.IsTradePanelOpen));
            foreach (var leaves in new Action[] { () => hud.SwitchTradeTerminalTab(TradeTerminalTab.Money), () => stage.PressNamed(TacSimTerminal.HelpName), hud.CloseTradeTerminal })
            {
                hud.OpenJobs();
                page.IsOpen = true;
                leaves();
                Assert.IsFalse(page.IsOpen);
            }

            // What the server says late, and the line that the act sent.
            var act = new TacSimAct { Id = "job:haul:18:deliver", Label = "Deliver", Command = "+haul/deliver 18 go", GoesOnce = true };
            hud.OpenJobs();
            ScreenStage.AMoment();
            hud.Jobs.Acts.Press(act);
            stage.Pass(300);
            CollectionAssert.Contains(stage.Server.Commands, act.Command);
            hud.Jobs.Hear(TacSimLogLine.OfServer("error", "No.", "No."));
            Assert.AreEqual("No.", hud.Jobs.Refusals.Of(act.Id));
            // After another line of the player the next refusal can be about that one.
            act = new TacSimAct { Id = "job:haul:19:deliver", Label = "Deliver", Command = "+haul/deliver 19 go", GoesOnce = true };
            ScreenStage.AMoment();
            hud.Jobs.Acts.Press(act);
            stage.Pass(300);
            hud.SendCommand("look");
            stage.Pass(300);
            hud.Jobs.Hear(TacSimLogLine.OfServer("error", "No.", "No."));
            Assert.IsNull(hud.Jobs.Refusals.Of(act.Id));
            hud.Jobs.Refusals.Later(line => line.StartsWith("Number 7") ? "seven" : null);
            stage.Game.SimulateServerSystemLineForTests("Number 7 is off.");
            Assert.AreEqual("Number 7 is off.", hud.Jobs.Refusals.LateOf("seven"));
        }

        // ---- The band of the quest --------------------------------------------------------------------------------------

        private const string Signed = @"{""schema"":1,""available"":[],""completed"":[],""active"":[{""key"":""tacsim.quests.survey_work/quest.qureshi_signed_work"",""title"":""Work worth signing"",
            ""category"":""side"",""giver_name"":""Qureshi"",""turn_in_name"":""Qureshi"",""next_room_entry"":""room.c07_exchange"",""next_room_name"":""Exchange Hall"",""checkpoints"":[
            {""id"":""paid_commission"",""title"":""Complete a survey commission and receive its payment"",""instructions"":"""",""room_entry"":""room.c07_exchange"",""room_name"":""Exchange Hall"",
             ""checked"":false,""live_ready"":false,""objective"":{""kind"":""survey_commission""}}]}]}";
        private const string SignedWords = "Work worth signing · Complete a survey commission and receive its payment";

        private static Action<RecordedPortServer> Quests(string quests, bool inHand) => server =>
        {
            server.Frames["tacsim.quests"] = JsonNode.Parse(quests);
            if (!inHand) server.Frames["port.jobs"]["work"]["rows"] = JsonNode.NewArray();
        };

        private static TacSimJobsBand Band(ScreenStage stage) => (TacSimJobsBand)stage.Hud.Jobs.Host.Band;

        [Test]
        public void TheSurveyOfTheQuest_LeadsToAllSurveys_AndMarksNone() => With((stage, state) =>
        {
            Opens(stage, TacSimJobsSection.Crew);
            var band = Band(stage);
            Assert.AreEqual($"{SignedWords}\nShow the surveys", band.Words);
            Assert.AreEqual(TacSimKitKind.Way, band.Button.Kind);
            ScreenStage.AMoment();
            band.Button.Button.onClick.Invoke();
            Assert.AreEqual(("Board", "survey"), (stage.Hud.Jobs.OpenSection, state.Kind));
            Assert.AreEqual(SignedWords, Band(stage).Words, "they stand there now");
            Opens(stage, TacSimJobsSection.Salvage);
            Assert.AreEqual($"{SignedWords}\nShow the surveys", band.Words, "the pick is still there, and the board is not");
            state.Ask(null, null);
            Opens(stage, TacSimJobsSection.Board);
            Assert.AreEqual($"{SignedWords}\nShow the surveys", band.Words);
        }, Quests(Signed, inHand: false));

        /// <summary>With an unfinished survey the server lets the player take no other one.</summary>
        [Test]
        public void TheSurveyOfTheQuest_ThatIsInHand_IsShownThere() => With((stage, state) =>
        {
            Opens(stage, TacSimJobsSection.Board);
            Assert.AreEqual($"{SignedWords}\nShow the survey in hand", Band(stage).Words);
            ScreenStage.AMoment();
            Band(stage).Button.Button.onClick.Invoke();
            Assert.AreEqual(("InHand", (string)null, SignedWords), (stage.Hud.Jobs.OpenSection, state.Kind, Band(stage).Words));
        }, Quests(Signed, inHand: true));

        [Test]
        public void TheSurveyThatIsDone_IsNoStepOfTheBoardAnyMore() => With((stage, _) =>
        {
            Opens(stage, TacSimJobsSection.Board);
            StringAssert.DoesNotContain("Complete a survey", Band(stage).Words);
            StringAssert.DoesNotContain("surveys", Band(stage).Words);
        }, Quests(Signed.Replace(@"""live_ready"":false", @"""live_ready"":true"), inHand: false));

        /// <summary>What is done in person is recorded first, by the rule of the server.</summary>
        [Test]
        public void WhatIsStillToBeRecorded_ComesBeforeTheSurvey() => With((stage, _) =>
        {
            Opens(stage, TacSimJobsSection.Board);
            StringAssert.Contains("still to be recorded", Band(stage).Words);
            StringAssert.DoesNotContain("surveys", Band(stage).Words);
        }, Quests(Signed.Replace(@"""checkpoints"":[", @"""checkpoints"":[{""id"":""meet"",""title"":""Meet Qureshi"",""instructions"":"""",""room_entry"":""room.c07_exchange"",""room_name"":""Exchange Hall"",
             ""checked"":false,""live_ready"":true,""objective"":{""kind"":""contact""}},"), inHand: false));

        /// <summary>Every other step reads as it does in Money.</summary>
        [Test]
        public void AnotherStep_SaysTheSameAsTheOtherTabs_AndNoQuestSaysNothing()
        {
            With((stage, _) =>
            {
                Opens(stage, TacSimJobsSection.Board);
                string says = Band(stage).Words;
                stage.Hud.OpenMoney();
                Assert.IsNotEmpty(says);
                Assert.AreEqual(stage.Hud.Money.Host.Band.Words, says);
            });
            With((stage, _) =>
            {
                Opens(stage, TacSimJobsSection.Board);
                Assert.AreEqual((string.Empty, true), (Band(stage).Words, Band(stage).Call == null));
            }, server => server.Frames["tacsim.quests"] = JsonNode.Parse(@"{""schema"":1,""active"":[],""available"":[],""completed"":[]}"));
        }
    }
}
