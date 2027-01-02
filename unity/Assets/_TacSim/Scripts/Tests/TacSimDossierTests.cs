using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The window of the dossier without its pages: its head, its tabs, what it asks for and when, the way out of character, and its place among the windows.</summary>
    [TestFixture]
    internal sealed class TacSimDossierTests
    {
        private static readonly List<string> Sent = new List<string>();
        private const string Bar = "Nav_Sheet";

        /// <summary>A client whose dossier has a page that says its name on each tab.</summary>
        private static void With(Action<ScreenStage> check, string room = "exchange", Action<ScreenStage> before = null)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "dossier", Room = room, At = string.Empty, Words = string.Empty, Before = before });
            DossierStandIn.Fill(stage.Hud);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            Frame(stage);
            Sent.Clear();
            stage.Game.OnCommandDispatched += Sent.Add;
            check(stage);
        }

        private static void Frame(ScreenStage stage)
        {
            ((RectTransform)stage.Hud.Dossier.Frame.Root.transform.parent).sizeDelta = new Vector2(1600f, 900f);
            typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage.Hud, null);
        }

        private static void Settle(ScreenStage stage)
        {
            stage.Pass(ScreenStage.SettleMs);
            Frame(stage);
        }

        /// <summary>A picture counts its time by the frames that were drawn.</summary>
        private static void Wait(float seconds)
        {
            for (int i = 0; i < Mathf.CeilToInt(seconds); i++) ScreenStage.AMoment();
        }

        private static TacSimDossier Window(ScreenStage stage) => stage.Hud.Dossier;
        private static Button Right(ScreenStage stage, string name) => Window(stage).Frame.Root.transform.Find(TacSimWindowFrame.RightName + name).GetComponent<Button>();
        private static string SaysOf(Button button) => button.GetComponentInChildren<Text>(true).text;
        private static DossierStandIn PageOf(ScreenStage stage, TacSimDossierPage page) => DossierStandIn.On(stage.Hud, page);

        // ---- The ways in -----------------------------------------------------------------------------------------------

        [Test]
        public void EveryWayInOpensIt() => With(stage =>
        {
            var ways = new Action[] { () => stage.PressNamed(Bar), () => stage.Hud.OpenDossier(), () => ((Action<string>)typeof(TacSimCommandPalette).GetField("OnUiActionRequested", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(stage.Hud.CommandPalette))("ui:sheet") };
            foreach (var way in ways)
            {
                way();
                Assert.IsTrue(Window(stage).IsOpen && stage.Hud.IsModalOpen);
                Assert.AreEqual("sheet Pilot", stage.Open);
                Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
                Assert.IsFalse(Window(stage).IsOpen || stage.Hud.IsModalOpen);
            }
            CollectionAssert.IsEmpty(Sent);
            // Only CI's stand-in for the engine has keys that a test can press.
            if (!(typeof(Input).GetField("Pressed")?.GetValue(null) is HashSet<KeyCode> pressed)) return;
            pressed.Add(KeyCode.C);
            try { typeof(TacSimHudController).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage.Hud, null); }
            finally { pressed.Clear(); }
            Assert.IsTrue(Window(stage).IsOpen, "key C");
        });

        [Test]
        public void EscClosesAListOfThePageFirst() => With(stage =>
        {
            stage.Hud.OpenDossier(TacSimDossierPage.Ship);
            PageOf(stage, TacSimDossierPage.Ship).HasList = true;
            stage.Hud.TryCloseTopmostModal();
            Assert.IsTrue(Window(stage).IsOpen && !PageOf(stage, TacSimDossierPage.Ship).HasList);
            stage.Hud.TryCloseTopmostModal();
            Assert.IsFalse(Window(stage).IsOpen);
        });

        // ---- The pages ----------------------------------------------------------------------------------------------------------------

        [Test]
        public void ItOpensOnThePageThatWasOpenLast_AndInAFightOnTheRigs() => With(stage =>
        {
            stage.Hud.OpenDossier();
            stage.PressNamed(TacSimWindowFrame.TabName + TacSimDossierPage.Ship);
            Assert.IsTrue(PageOf(stage, TacSimDossierPage.Ship).IsShown && !PageOf(stage, TacSimDossierPage.Pilot).IsShown);
            stage.Hud.ToggleDossier();
            Assert.IsFalse(PageOf(stage, TacSimDossierPage.Ship).IsShown);
            stage.Hud.ToggleDossier();
            Assert.AreEqual(TacSimDossierPage.Ship, Window(stage).Page);
            stage.Hud.CloseDossier();
            stage.Hud.Stage = TacSimActiveStage.SimulatorArena;
            stage.Hud.ToggleDossier();
            Assert.AreEqual(TacSimDossierPage.Rigs, Window(stage).Page);
            stage.Hud.CloseDossier();
            stage.Hud.OpenDossier(TacSimDossierPage.Sheet);
            Assert.AreEqual(TacSimDossierPage.Sheet, Window(stage).Page, "a way in that names a page wins");
            stage.Hud.CloseDossier();
            stage.Hud.Stage = TacSimActiveStage.StationWalk;
            stage.Hud.OpenDossier(TacSimDossierPage.Ship);
            stage.Hud.CloseDossier();
            stage.Hud.Stage = TacSimActiveStage.PlanetarySurface;
            stage.Hud.OpenDossier();
            stage.Hud.CloseDossier();
            stage.Hud.Stage = TacSimActiveStage.StationWalk;
            stage.Hud.OpenDossier();
            Assert.AreEqual(TacSimDossierPage.Ship, Window(stage).Page, "the page of the ground is not the one that the player left");
        });

        [Test]
        public void APageHasTheWholeBody_LessALineOverIt() => With(stage =>
        {
            stage.Hud.OpenDossier();
            var page = PageOf(stage, TacSimDossierPage.Pilot);
            Assert.AreEqual(new Vector2(1066f, 663f), page.Size);
            stage.SetConnection(MushWsConnectionState.Reconnecting, 5.0);
            Window(stage).Follow();
            StringAssert.Contains(stage.Hud.WhyNothingGoes, Window(stage).Words);
            Assert.Less(page.Size.y, 663f);
            Assert.IsFalse(Right(stage, TacSimDossier.WayName).interactable || Right(stage, TacSimDossier.RefreshName).interactable);
        });

        // ---- What it asks for -----------------------------------------------------------------------------------------------------------

        private static readonly Dictionary<TacSimDossierPage, string[]> Reads = new Dictionary<TacSimDossierPage, string[]>
        {
            [TacSimDossierPage.Pilot] = new[] { "port.operations/license", "port.fleet/crew_status" },
            [TacSimDossierPage.Ship] = new[] { "port.finance/coop", "port.finance/obligations", "port.finance/my_listings", "port.fleet/captives", "port.fleet/crew_status" },
            [TacSimDossierPage.SpaceFit] = new[] { "port.industry/bay" },
            [TacSimDossierPage.Rigs] = new[] { "port.operations/rigs" },
            [TacSimDossierPage.Sheet] = new string[0],
        };

        /// <summary>The sections that were asked for, each as often as it was.</summary>
        private static List<string> AskedFor(ScreenStage stage) => stage.Server.Asked.SelectMany(asked =>
        {
            int at = asked.IndexOf(' ');
            return JsonNode.Parse(asked.Substring(at + 1))["sections"].AsArray().Select(one => $"{asked.Substring(0, at)}/{one.AsString()}");
        }).ToList();

        [Test]
        public void EachPageAsksForItsOwnSectionsOnce_AndForThoseOfNoOther([Values] TacSimDossierPage page) => With(stage =>
        {
            var all = Reads.Values.SelectMany(one => one).Distinct().ToList();
            stage.Server.Asked.Clear();
            stage.Hud.OpenDossier(page);
            Settle(stage);
            Settle(stage);
            var asked = AskedFor(stage);
            foreach (string section in all) Assert.AreEqual(Reads[page].Contains(section) ? 1 : 0, asked.Count(one => one == section), section);
            Assert.LessOrEqual(asked.Count(one => one == "port.fleet/hulls"), 1);
            Assert.IsFalse(stage.Hud.ShowsPrices, "it shows no price of the market");
            stage.Hud.CloseDossier();
            stage.Server.Asked.Clear();
            foreach (string section in all) stage.Server.Change(section);
            Settle(stage);
            CollectionAssert.IsEmpty(AskedFor(stage).Intersect(all), "a closed window asks for nothing");
        });

        [Test]
        public void TheShipBayIsAskedForTheCommandedShip_AndNotAtAllWithoutOne() => With(stage =>
        {
            stage.Hud.OpenDossier(TacSimDossierPage.SpaceFit);
            Settle(stage);
            Settle(stage);
            StringAssert.Contains(@"""hull_id"":""#449""", stage.Server.Asked.Single(one => one.StartsWith("port.industry")));
            Assert.AreEqual(PortSectionState.Data, Window(stage).State.Bay.State);
            stage.Hud.OpenDossier(TacSimDossierPage.Pilot);
            stage.Server.Frames["port.fleet"]["commanded_hull_id"] = JsonNode.Null;
            stage.Server.Change("port.fleet/hulls");
            Settle(stage);
            stage.Server.Asked.Clear();
            stage.Hud.OpenDossier(TacSimDossierPage.SpaceFit);
            Settle(stage);
            CollectionAssert.IsEmpty(stage.Server.Asked.Where(one => one.StartsWith("port.industry")));
            Assert.AreEqual(PortSectionState.Loading, Window(stage).State.Bay.State);
        });

        [Test]
        public void RefreshAsksAgainForTheOpenPage() => With(stage =>
        {
            stage.Hud.OpenDossier(TacSimDossierPage.Rigs);
            Settle(stage);
            stage.Server.Asked.Clear();
            Right(stage, TacSimDossier.RefreshName).onClick.Invoke();
            Settle(stage);
            var asked = AskedFor(stage);
            CollectionAssert.IsSubsetOf(new[] { "port.operations/rigs", "port.fleet/hulls" }, asked);
            CollectionAssert.DoesNotContain(asked, "port.operations/license");
            Assert.AreEqual(1, PageOf(stage, TacSimDossierPage.Rigs).Asks);
            CollectionAssert.IsEmpty(Sent);
        });

        /// <summary>No hint tells that the term of a rig has ended, and the page has no clock of its own.</summary>
        [Test]
        public void WhenTheTermOfARigEnds_TheRigsAreReadAgainOnce() => With(stage =>
        {
            stage.Hud.OpenDossier(TacSimDossierPage.Rigs);
            Settle(stage);
            var view = Window(stage).State.Rigs;
            double? left = TacSimSquadFeeds.NextTermEnd(view);
            Assert.IsNotNull(left, "the recorded rig has a term that runs");
            stage.Server.Asked.Clear();
            Wait((float)left.Value + 0.5f);
            int draws = PageOf(stage, TacSimDossierPage.Rigs).Draws;
            stage.Hud.FollowPortFeeds(stage.Server.Client.PortFeeds);
            Assert.Greater(PageOf(stage, TacSimDossierPage.Rigs).Draws, draws, "the page says it at once");
            Settle(stage);
            Settle(stage);
            Assert.AreEqual(1, AskedFor(stage).Count(one => one == "port.operations/rigs"));
        }, before: stage =>
        {
            var rigs = stage.Server.Frames["port.operations"];
            var row = rigs["rigs"]["rows"].AsArray()[0];
            foreach (var (key, value) in new[] { ("status", JsonNode.FromString("active")), ("past_term", JsonNode.FromBool(false)), ("lease_ended", JsonNode.FromBool(false)), ("terms_due", JsonNode.FromLong(0)) }) row[key] = value;
            row["term_ends_ic"] = JsonNode.FromLong(rigs.Long("now_ic") + 24 * 600);
        });

        [Test]
        public void TheCaptivesAreAskedForAgainWhenTheShipsHaveChanged() => With(stage =>
        {
            stage.Hud.OpenDossier(TacSimDossierPage.Ship);
            Settle(stage);
            stage.Server.Asked.Clear();
            stage.Server.Change("port.fleet/hulls");
            Settle(stage);
            Settle(stage);
            Assert.AreEqual(1, AskedFor(stage).Count(one => one == "port.fleet/captives"));
        });

        // ---- The head -------------------------------------------------------------------------------------------------------------------

        [Test]
        public void TheHeadHasTheCommandedShip_AndNoFigureOfAnother() => With(stage =>
        {
            stage.Hud.OpenDossier();
            Settle(stage);
            // The recorded worlds of the two feeds have another ship each.
            Assert.AreEqual(("PASSENGER MOTH", "hold unknown · tank unknown · stores unknown"), Window(stage).Frame.Ship);
            stage.Server.Frames["port.fleet"]["commanded_hull_id"] = JsonNode.FromString("412");
            stage.Server.Change("port.fleet/hulls");
            Settle(stage);
            var (name, line) = Window(stage).Frame.Ship;
            Assert.AreEqual("SALT MOTH", name);
            Assert.AreEqual(string.Join(" · ", TacSimTerminalWords.PartsOf(stage.Hud.Trade).Select(part => part.Words)), line);
            StringAssert.StartsWith("hold ", line);
            stage.Server.Frames["port.fleet"]["commanded_hull_id"] = JsonNode.Null;
            stage.Server.Change("port.fleet/hulls");
            Settle(stage);
            Assert.AreEqual((string.Empty, string.Empty), Window(stage).Frame.Ship);
            Assert.AreEqual(TacSimKitWords.Credits(stage.Hud.Trade.KnownCreditsMinor.Value), Window(stage).Frame.CreditsText.text);
        });

        [Test]
        public void TheTitleIsTheCharacter_AndTheCreditsOpenTheMoney() => With(stage =>
        {
            stage.Hud.OpenDossier();
            Assert.AreEqual(stage.Server.Client.ActiveCharacter.Name, Window(stage).Frame.TitleText.text);
            Assert.AreEqual("DOSSIER", Window(stage).Frame.Kicker);
            Window(stage).Frame.Root.transform.Find(TacSimWindowFrame.CreditsName).GetComponent<Button>().onClick.Invoke();
            Assert.IsTrue(stage.Hud.IsTradePanelOpen && stage.Hud.ActiveTradeTab == TradeTerminalTab.Money && Window(stage).IsOpen);
        });

        // ---- The way out of character ------------------------------------------------------------------------------------------------------

        private static MushRoomView Room(string id, string ambient) => MushProtocol.ParseRoomView(JsonNode.Parse($@"{{""id"":""{id}"",""name"":""Somewhere"",""exits"":[],""contents"":[],""ambient"":{ambient}}}"));

        [TestCase("#110", @"{""atlas"":{""pack"":""neighborhood.ceres_freeport"",""entry"":""room.c07_exchange""}}", TacSimActiveStage.StationWalk, TacSimDossier.OutId, null)]
        [TestCase("#111", @"{""atlas"":{""pack"":""neighborhood.stickney"",""entry"":""room.berth""},""tacsim"":{""mode"":""berth_gallery"",""port"":""stickney""}}", TacSimActiveStage.StationWalk, TacSimDossier.OutId, null)]
        [TestCase("#201", @"{""tacsim"":{""mode"":""interior"",""hull_id"":""#200"",""docked"":true}}", TacSimActiveStage.ShipInteriorWalk, TacSimDossier.OutId, "from a port only")]
        [TestCase("#301", @"{}", TacSimActiveStage.PlanetarySurface, TacSimDossier.OutId, "from a port only")]
        [TestCase("#110", @"{""atlas"":{""pack"":""neighborhood.ceres_freeport"",""entry"":""room.c07_exchange""}}", TacSimActiveStage.SimulatorArena, TacSimDossier.OutId, "from a port only")]
        [TestCase("#130", @"{""atlas"":{""pack"":""neighborhood.ooc_area"",""entry"":""room.simulator_lobby""},""tacsim"":{""mode"":""simulator"",""sim_room"":""lobby""}}", TacSimActiveStage.StationWalk, TacSimDossier.InId, null)]
        [TestCase("#131", @"{""atlas"":{""pack"":""neighborhood.ooc_area"",""entry"":""room.red""},""tacsim"":{""mode"":""simulator"",""in_pod"":true}}", TacSimActiveStage.SimulatorArena, TacSimDossier.InId, "leave the pod first")]
        [TestCase("#0", @"{}", TacSimActiveStage.StationWalk, TacSimDossier.InId, null)]
        public void TheRoomSaysWhichWayThereIs(string id, string ambient, TacSimActiveStage stage, string act, string reason)
        {
            var way = TacSimDossier.WayOf(Room(id, ambient), stage).Value;
            Assert.AreEqual((act, reason, reason == null), (way.Act.Id, way.Reason, way.Act.IsOn));
            Assert.AreEqual(act == TacSimDossier.OutId ? "Step out of character" : "Return to character", way.Act.Label);
            Assert.AreEqual(reason != null ? null : act == TacSimDossier.OutId ? "+ooc" : "+ic", way.Act.Command);
        }

        [Test]
        public void NobodyKnowsAWayWithoutARoom() => Assert.IsNull(TacSimDossier.WayOf(null, TacSimActiveStage.StationWalk));

        [Test]
        public void OnePressGoesOut_TheWindowStays_AndTheWordsTurnWithTheRoom() => With(stage =>
        {
            stage.Hud.OpenDossier();
            var way = Right(stage, TacSimDossier.WayName);
            Assert.AreEqual("Step out of character", SaysOf(way));
            for (int press = 0; press < 3; press++) way.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+ooc" }, Sent);
            Assert.IsFalse(way.interactable, "it is on its way");
            stage.Tell("room", JsonNode.Parse(@"{""id"":""#0"",""name"":""Limbo"",""exits"":[],""contents"":[],""ambient"":{}}"));
            stage.Pass(100);
            Assert.IsTrue(Window(stage).IsOpen);
            Assert.AreEqual("Return to character", SaysOf(way));
            Assert.IsTrue(way.interactable);
            Sent.Clear();
            way.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+ic" }, Sent);
            stage.Tell("room", stage.Parts["rooms"]["exchange"]);
            stage.Pass(100);
            Assert.AreEqual(("Step out of character", true), (SaysOf(way), way.interactable), "the first press is over, since the room has changed");
        });

        [Test]
        public void WhatTheServerRefusesStandsOverThePage_AndThePressIsFreeAgain() => With(stage =>
        {
            stage.Hud.OpenDossier();
            var way = Right(stage, TacSimDossier.WayName);
            way.onClick.Invoke();
            stage.Tell("sys", JsonNode.Parse(@"[{""text"":""You are in a running field."",""tag"":""error""}]"));
            stage.Pass(100);
            StringAssert.Contains("You are in a running field.", Window(stage).Words);
            Assert.IsTrue(way.interactable);
        });

        [Test]
        public void AboardItIsOffWithItsReasonInSight() => With(stage =>
        {
            stage.Hud.OpenDossier();
            var way = Right(stage, TacSimDossier.WayName);
            Assert.AreEqual("Step out of character: from a port only", SaysOf(way));
            Assert.IsFalse(way.interactable);
        }, room: "bridge");

        // ---- The sheet ---------------------------------------------------------------------------------------------------------------------

        [Test]
        public void TheSheetIsAskedForWithItsPage_AndNotAtTheLogin()
        {
            int asked = 0;
            With(stage =>
            {
                Assert.AreEqual(0, asked, "a character without one would read an error at every login");
                stage.Hud.OpenDossier();
                Settle(stage);
                Assert.AreEqual(0, asked);
                stage.Hud.OpenDossier(TacSimDossierPage.Sheet);
                Assert.AreEqual(TacSimSheetStand.Loading, Window(stage).State.SheetStand);
                Settle(stage);
                Assert.AreEqual(1, asked);
                Assert.AreEqual(TacSimSheetStand.Told, Window(stage).State.SheetStand);
                Assert.IsNotNull(Window(stage).State.Sheet);
            }, before: stage =>
            {
                var answer = stage.Server.Other;
                stage.Server.Other = sent =>
                {
                    if (sent["d"]["q"].Str("t") == "sheet") asked++;
                    return answer(sent);
                };
            });
        }

        [Test]
        public void AnAnswerThatIsNoSheetIsKeptInTheWordsOfTheServer_AndGoesToTheLogToo() => With(stage =>
        {
            stage.Hud.OpenDossier(TacSimDossierPage.Sheet);
            stage.Tell("sys", JsonNode.Parse(@"[{""text"":""Another line."",""tag"":""error""}]"));
            stage.Server.Pass(1);
            Assert.AreEqual(TacSimSheetStand.Loading, Window(stage).State.SheetStand, "that was no answer to the question");
            Settle(stage);
            Assert.AreEqual((TacSimSheetStand.Refused, "That character has no sheet."), (Window(stage).State.SheetStand, Window(stage).State.SheetRefusal));
            StringAssert.Contains("That character has no sheet.", string.Join("\n", stage.Hud.GetRecentCommsLogLines(10)));
        }, before: stage => AnswerTheSheetWith(stage, @"{""t"":""sys"",""d"":[{""text"":""That character has no sheet."",""tag"":""error""}]}"));

        private static void AnswerTheSheetWith(ScreenStage stage, string reply)
        {
            var answer = stage.Server.Other;
            stage.Server.Other = sent => sent["d"]["q"].Str("t") != "sheet" ? answer(sent)
                : reply == null ? new JsonNode[0] : new[] { JsonNode.Parse($@"{{""t"":""reply"",""d"":{{""id"":{sent["d"].ULong("id")},""event"":{reply}}}}}") };
        }

        [Test]
        public void NothingCame_AndItCanBeAskedForAgain() => With(stage =>
        {
            stage.Hud.OpenDossier(TacSimDossierPage.Sheet);
            Settle(stage);
            Assert.AreEqual(TacSimSheetStand.Loading, Window(stage).State.SheetStand);
            Wait(TacSimDossierState.SheetWait);
            Assert.AreEqual(TacSimSheetStand.Nothing, Window(stage).State.SheetStand);
            Window(stage).Ask();
            Assert.AreEqual(TacSimSheetStand.Loading, Window(stage).State.SheetStand);
        }, before: stage => AnswerTheSheetWith(stage, null));

        // ---- Among the windows ----------------------------------------------------------------------------------------------------------------

        [Test]
        public void OverTheTerminalItHidesThatWhole_AndARunOfTheExchangeGoesOn() => With(stage =>
        {
            stage.Press("Trade board");
            Settle(stage);
            stage.Hud.BatchQueue.Enqueue(new[] { "+market/buy #63=1 go max=20000", "+market/buy #64=1 go max=9700" }, _ => { });
            stage.PressNamed(Bar);
            Frame(stage);
            Assert.IsTrue(stage.Hud.Terminal.IsOpen && !stage.Hud.Terminal.IsSeen && Window(stage).IsSeen);
            Assert.IsTrue(stage.Hud.BatchQueue.IsInFlight);
            stage.Hud.OpenMoney();
            Frame(stage);
            Assert.IsTrue(stage.Hud.Terminal.IsSeen && Window(stage).IsOpen && !Window(stage).IsSeen);
            stage.Hud.WindowStack.CloseTop();
            Frame(stage);
            Assert.IsTrue(Window(stage).IsSeen, "Esc leads back");
        });

        [Test]
        public void ALookThatIsNotSavedGoesWhenTheWindowCloses_AndNotWhenAnotherLiesOverIt() => With(stage =>
        {
            stage.Hud.OpenDossier();
            stage.Hud.Look.PickHairColor(4);
            stage.Hud.OpenMoney();
            Frame(stage);
            Assert.IsTrue(stage.Hud.Look.IsChanged);
            stage.Hud.LeaveTradeTerminal();
            stage.Hud.CloseDossier();
            Assert.IsFalse(stage.Hud.Look.IsChanged);
        });

        [Test]
        public void ARefusalOfTheLookIsTold_AndNoAnswerEndsTheWait() => With(stage =>
        {
            stage.Hud.OpenDossier();
            var look = stage.Hud.Look;
            void Save()
            {
                look.PickHairColor(look.Draft.HairColor + 1);
                Window(stage).Acts.Press(new TacSimAct { Id = TacSimDossier.SaveLookId, Label = "Save look", Command = "+avatar/set x", GoesOnce = true, After = look.Went });
                Assert.AreEqual(TacSimLookStand.Sent, look.Stand);
            }
            Save();
            stage.Tell("sys", JsonNode.Parse(@"[{""text"":""No."",""tag"":""error""}]"));
            stage.Pass(100);
            Assert.AreEqual(TacSimLookStand.Refused, look.Stand);
            Wait(1f);
            Save();
            Window(stage).Follow();
            Wait(TacSimKitDesk.SentSeconds + 1f);
            Window(stage).Follow();
            Assert.AreEqual(TacSimLookStand.Changed, look.Stand);
                    // The wait goes on behind the closed window, and what was not kept is not worn.
            string kept = look.Kept.ToWireSpec();
            Wait(1f);
            Save();
            stage.Hud.CloseDossier();
            Window(stage).Follow();
            Assert.AreEqual(TacSimLookStand.Sent, look.Stand);
            Wait(TacSimKitDesk.SentSeconds + 1f);
            Window(stage).Follow();
            Assert.AreEqual((kept, false), (look.Draft.ToWireSpec(), look.IsSent));
            StringAssert.Contains("The game did not confirm your new look", stage.Hud.ChatLogSnapshot);
        });

        [Test]
        public void AnotherCharacterFindsNothingOfTheLastOne() => With(stage =>
        {
            stage.Hud.OpenDossier(TacSimDossierPage.Sheet);
            Settle(stage);
            stage.Hud.Look.TellOwn("A scar.");
            stage.Hud.ResetSessionState();
            Assert.IsFalse(Window(stage).IsOpen);
            Assert.AreEqual(TacSimDossierPage.Pilot, Window(stage).Page);
            Assert.IsNull(Window(stage).State.Sheet);
            Assert.IsNull(stage.Hud.Look.Own);
            foreach (var page in TacSimDossier.Pages) Assert.GreaterOrEqual(PageOf(stage, page).Resets, 1);
        });

        // ---- Two small things that the pages need ------------------------------------------------------------------------------------------------

        [Test]
        public void ThePaletteNamesThePagesOfTheDossier_AndNoCargo() => With(stage =>
        {
            var palette = stage.Hud.CommandPalette;
            palette.SetOpen(true);
            palette.SetQuery("Open Dossier [C]");
            Assert.AreEqual("Open Dossier [C]", palette.GetFilteredTitlesSnapshot()[0]);
            string says = palette.GetFilteredSubtitlesSnapshot()[0].ToLowerInvariant();
            foreach (string page in new[] { "look", "license", "condition", "charter", "space fit", "rigs", "sheet" }) StringAssert.Contains(page, says);
            StringAssert.DoesNotContain("cargo", says);
        });

        [Test]
        public void TheModeOfThePointDefenseIsOnlyWhatTheLastFrameSaid()
        {
            var root = new GameObject("PdcModeRoot");
            try
            {
                var space = root.AddComponent<SpaceFlightController>();
                space.ApplyBridgeState(JsonNode.Parse(@"{""mode"":""bubble"",""hull_pct"":91,""pdc_mode"":""MAN""}"));
                Assert.IsTrue(space.HasPdcMode && space.HasHullPct);
                space.ApplyBridgeState(JsonNode.Parse(@"{""mode"":""bubble"",""hull_pct"":91}"));
                Assert.IsFalse(space.HasPdcMode);
                space.ApplyBridgeState(null);
                Assert.IsFalse(space.HasPdcMode);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static readonly JsonNode At = JsonNode.Parse(@"{""now_ic"":1000,""now_utc"":0}");

        [TestCase(@"{""berth_state"":""docked"",""port_name"":""Ceres Freeport""}", "docked at Ceres Freeport")]
        [TestCase(@"{""berth_state"":""settled"",""port_name"":""Ahuna Flank"",""voyage"":{""passage"":{""status"":""departing"",""to_port_name"":""Ceres Freeport""}}}", "settled on the pad at Ahuna Flank, cleared for Ceres Freeport")]
        [TestCase(@"{""berth_state"":""under_way"",""voyage"":{""passage"":{""status"":""under_way"",""to_port_name"":""Ceres Freeport"",""arrival_ic"":5320}}}", "under way for Ceres Freeport, 3:00 left")]
        [TestCase(@"{""berth_state"":""under_way"",""voyage"":{""passage"":{""status"":""under_way"",""to_port_name"":""Ceres Freeport"",""arrival_ic"":900}}}", "under way for Ceres Freeport, due now")]
        [TestCase(@"{""berth_state"":""under_way"",""voyage"":{""passage"":{""status"":""under_way"",""to_port_name"":""Ceres Freeport"",""arrival_ic"":null}}}", "under way for Ceres Freeport")]
        [TestCase(@"{""berth_state"":""free_flight""}", "in free flight")]
        [TestCase(@"{""berth_state"":""elsewhere""}", "stopped, at no port and on no passage")]
        [TestCase(@"{""berth_state"":""in_dry_dock""}", "in dry dock")]
        [TestCase(@"{}", "")]
        public void ARowOfTheShipsReadsAsTheCargoWindowDoes(string row, string words) => Assert.AreEqual(words, TacSimShipWhere.Of(JsonNode.Parse(row), At, 0d).Where);

        [Test]
        public void WhatTheCockpitSaysCountsForTheShipThatThePlayerCommandsAndStandsIn()
        {
            var root = new GameObject("WreckRoot");
            try
            {
                var space = root.AddComponent<SpaceFlightController>();
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{""mode"":""bubble"",""hull_pct"":0,""heat_permille"":0}"));
                Assert.IsTrue(space.IsHullWrecked);
                string Words(string more) => TacSimShipWhere.Of(JsonNode.Parse($@"{{""berth_state"":""docked"",""port_name"":""Ceres Freeport"",{more}}}"), At, 0d, space, isForSale: true).Words;
                Assert.AreEqual("docked at Ceres Freeport · wrecked · for sale", Words(@"""is_commanded"":true,""aboard"":true"));
                Assert.AreEqual("docked at Ceres Freeport · for sale", Words(@"""is_commanded"":true,""aboard"":false"));
                Assert.AreEqual("docked at Ceres Freeport · for sale", Words(@"""is_commanded"":false,""aboard"":true"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AStoppedPassageHasTheLineOfTheServer() =>
            Assert.AreEqual("The drive failed.", TacSimShipWhere.Of(JsonNode.Parse(@"{""berth_state"":""elsewhere"",""voyage"":{""stopped_text"":""The drive failed.""}}"), At, 0d).StoppedText);

        [Test]
        public void AShipIsForSaleWhileItsOwnOfferIsOpen()
        {
            PortSectionView Listed(string row) => new PortSectionView(PortSectionState.Data, JsonNode.Parse($@"{{""rows"":[{row}]}}"));
            Assert.IsTrue(TacSimShipWhere.IsForSale(Listed(@"{""side"":""ask"",""is_open"":true,""object_id"":""412""}"), "#412"));
            Assert.IsFalse(TacSimShipWhere.IsForSale(Listed(@"{""side"":""ask"",""is_open"":false,""object_id"":""#412""}"), "#412"));
            Assert.IsFalse(TacSimShipWhere.IsForSale(Listed(@"{""side"":""ask"",""is_open"":true,""object_id"":""#413""}"), "#412"));
            Assert.IsFalse(TacSimShipWhere.IsForSale(PortSectionView.Loading, "#412"));
        }
    }
}
