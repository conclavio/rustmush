using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using Time = TacSim.Time;

namespace TacSim.Tests
{
    /// <summary>The panel of the quiet helm: its place, its foot, and that the older helm and the quiet one never stand together. The page is a stand-in.</summary>
    [TestFixture]
    internal sealed class TacSimHelmDeskTests
    {
        private GameObject _root;
        private TacSimGameCoordinator _game;
        private readonly List<string> _sent = new List<string>();

        private TacSimHudController Hud => _game.Hud;

        [SetUp]
        public void SetUp()
        {
            _sent.Clear();
            _root = new GameObject("HelmDesk");
            _game = _root.AddComponent<TacSimGameCoordinator>();
            _game.EnsureSubsystems();
            Hud.ShowLoginOverlay(false);
            Hud.OnCommandSubmitted += _sent.Add;
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_root);
        }

        private void Lies(string berth, string voyage = "null") => _game.TradeState.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""ship"":{{""hull_id"":""#200"",""hull_name"":""Salt Moth"",""docked"":{(berth == "docked" || berth == "settled" ? "true" : "false")},
            ""berth_state"":""{berth}"",""port"":""ceres_port"",""port_name"":""Ceres Freeport"",""voyage"":{voyage}}}}}"));

        private void Flies(string mode, string more = "")
        {
            _game.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse($@"{{""mode"":""{mode}"",""bridge"":{{""seat"":""command"",""assigned"":true}},""hull_pct"":91{more}}}"));
            _game.SyncMmorpgHudFramesForTests(TacSimActiveStage.ShipHelmSeated);
            Hud.FollowHelm();
        }

        private const string UnderWay = @"{""status"":""under_way"",""destination"":""Stickney Yards"",""eta_real_seconds"":7500,""progress_permille"":300}";
        private const string Fight = @",""bubble_active"":true,""fire"":{""lock_id"":""raider"",""mounts"":[{""id"":""l1"",""family"":""laser"",""state"":""ready""}]}";

        private RectTransform Part(string name) => Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == name);
        private bool IsThere(string name) => Part(name).gameObject.activeInHierarchy;
        private static readonly string[] Old = { "HelmFlightDeckBar", "OrbitalMiningAndTacBar", "BridgeHoloControlsStrip", "OrbitalQuestStrip" };
        private string OldOnes => string.Join(" ", Old.Where(IsThere));

        // ---- One helm at a time --------------------------------------------------------------------------------------

        /// <summary>Each board has a page of its own in turn, and the others show the older helm.</summary>
        [Test]
        public void EachBoardHasOneHelm_AlsoAfterMoreFramesOfTheCockpit()
        {
            var states = new (TacSimHelmBoard Board, System.Action Set)[]
            {
                (TacSimHelmBoard.Berth, () => { Lies("docked"); Flies("docked"); }),
                (TacSimHelmBoard.Pad, () => { Lies("settled"); Flies("docked"); }),
                (TacSimHelmBoard.Cleared, () => { Lies("docked", @"{""status"":""departing"",""is_held"":false}"); Flies("docked"); }),
                (TacSimHelmBoard.Held, () => { Lies("docked", @"{""status"":""departing"",""is_held"":true}"); Flies("docked"); }),
                (TacSimHelmBoard.Voyage, () => { Lies("under_way", UnderWay); Flies("passage"); }),
                (TacSimHelmBoard.Stopped, () => { Lies("elsewhere"); Flies("adrift"); }),
            };
            foreach (var (board, set) in states)
            {
                Time.unscaledTime += 10f;
                set();
                if (Hud.Helm.PageOf(board) == null)
                {
                    Assert.AreEqual((TacSimHelmBoard.Old, false), (Hud.HelmState.Board, IsThere(TacSimHelmDesk.PanelName)), $"{board} has no page yet");
                    StringAssert.Contains("HelmFlightDeckBar OrbitalMiningAndTacBar", OldOnes);
                }

                HelmStandIn.On(Hud, board);
                for (int frame = 0; frame < 3; frame++)
                {
                    set();
                    _game.Hud.UpdateBridgeHoloControlsStrip(true, 1f, "Holo", _game.TradeState);
                    Hud.Overlays.RefreshOrbitalOpsVisibility();
                    Assert.AreEqual((board, true, string.Empty), (Hud.HelmState.Board, IsThere(TacSimHelmDesk.PanelName), OldOnes), $"frame {frame}");
                }
            }
            // An encounter brings the older one back at once, and its end the quiet one.
            Lies("under_way", UnderWay);
            Flies("passage");
            Flies("bubble", Fight);
            Assert.AreEqual((TacSimHelmBoard.Old, false), (Hud.HelmState.Board, IsThere(TacSimHelmDesk.PanelName)));
            StringAssert.Contains("HelmFlightDeckBar OrbitalMiningAndTacBar", OldOnes);
            Flies("passage");
            Assert.AreEqual((TacSimHelmBoard.Voyage, true, string.Empty), (Hud.HelmState.Board, IsThere(TacSimHelmDesk.PanelName), OldOnes));
        }

        /// <summary>The two feeds differ for too long, and no frame comes: the panel turns by itself.</summary>
        [Test]
        public void TheBoardTurns_WithoutAFrame()
        {
            HelmStandIn.On(Hud);
            Lies("under_way", UnderWay);
            Flies("passage");
            _game.SpaceStage.ApplyCockpitFeed(JsonNode.Parse(@"{""mode"":""free_flight""}"));
            Hud.FollowHelm();
            Assert.AreEqual((TacSimHelmBoard.Old, false), (Hud.HelmState.Board, Hud.Helm.IsShown));
            StringAssert.Contains("HelmFlightDeckBar", OldOnes);
            _game.SpaceStage.ApplyCockpitFeed(JsonNode.Parse(@"{""mode"":""docked""}"));
            Hud.FollowHelm();
            Time.unscaledTime += TacSimHelmState.LongestDoubt + 0.1f;
            Hud.FollowHelm();
            Assert.AreEqual((TacSimHelmBoard.Berth, true, string.Empty), (Hud.HelmState.Board, Hud.Helm.IsShown, OldOnes));
        }

        [Test]
        public void OnFoot_InTheCleanView_AndForAnotherCharacter_NeitherStands()
        {
            HelmStandIn.On(Hud);
            Lies("docked");
            Flies("docked");
            Assert.IsTrue(Hud.Helm.IsShown);
            Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Cinematic);
            Assert.AreEqual((false, string.Empty), (Hud.Helm.IsShown, OldOnes));
            Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Standard);
            Assert.IsTrue(Hud.Helm.IsShown);

            _game.SyncMmorpgHudFramesForTests(TacSimActiveStage.ShipInteriorWalk);
            Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: false);
            Assert.AreEqual((TacSimHelmBoard.None, false, string.Empty), (Hud.HelmState.Board, Hud.Helm.IsShown, OldOnes));
            Assert.AreEqual(0f, Hud.Helm.Top);

            Flies("docked");
            Assert.IsTrue(Hud.Helm.IsShown);
            Hud.ResetSessionState();
            Assert.AreEqual((false, string.Empty), (Hud.Helm.IsShown, OldOnes));
        }

        // ---- The place -------------------------------------------------------------------------------------------------

        [TestCase(1600f, 780f, 580f)]
        [TestCase(1920f, 1100f, 900f)]
        [TestCase(2133f, 1313f, 1113f)]
        public void ItBeginsBesideTheLog_StandsOnTheBar_AndGrowsWithTheScreen(float screen, float wide, float besidePanel)
        {
            Part("GameplayHud").sizeDelta = new Vector2(screen, 900f);
            var page = HelmStandIn.On(Hud);
            Lies("docked");
            Flies("docked");
            var panel = Part(TacSimHelmDesk.PanelName);
            Assert.AreEqual((new Vector2(460f, Hud.QuickBarTop + 14f), new Vector2(wide, 185f)), (panel.anchoredPosition, panel.sizeDelta));
            Assert.AreEqual(Hud.QuickBarTop + 14f + 185f, Hud.Helm.Top);

            Hud.QuestionPanel.Show(() => new TacSimPanelPage { Key = "a", Head = new TacSimPanelHead { Title = "A question" } });
            Hud.FollowHelm();
            Assert.AreEqual(besidePanel, panel.sizeDelta.x);
            Hud.QuestionPanel.Close();
            Hud.FollowHelm();
            Assert.AreEqual(wide, panel.sizeDelta.x);

            // It grows upward: the lower edge stays.
            page.Says.AddRange(Enumerable.Range(1, 12).Select(n => $"Line {n}"));
            Hud.Helm.Touch();
            Hud.FollowHelm();
            Assert.Greater(panel.sizeDelta.y, 250f);
            Assert.AreEqual(Hud.QuickBarTop + 14f, panel.anchoredPosition.y);
        }

        [Test]
        public void WithoutNews_ItIsNotDrawnAgain_ButForTheMinute()
        {
            var page = HelmStandIn.On(Hud);
            Lies("docked");
            Flies("docked");
            int draws = page.Draws;
            TacSimOwnTime.NowForTests = 1_780_482_540L;
            try
            {
                Hud.FollowHelm();
                draws = page.Draws;
                Hud.FollowHelm();
                Hud.FollowHelm();
                Assert.AreEqual(draws, page.Draws);
                TacSimOwnTime.NowForTests += 60L;
                Hud.FollowHelm();
                Assert.AreEqual(draws + 1, page.Draws);
                Hud.Helm.Touch();
                Hud.Helm.Touch();
                Hud.FollowHelm();
                Assert.AreEqual(draws + 2, page.Draws);
            }
            finally
            {
                TacSimOwnTime.NowForTests = null;
            }
        }

        // ---- The foot of the page ----------------------------------------------------------------------------------------

        /// <summary>How far up from the lower edge of the panel the button of this act stands.</summary>
        private float UpTo(HelmStandIn page, string id) => Part(TacSimHelmDesk.PanelName).sizeDelta.y + page.Pen.ButtonOf(id).Root.anchoredPosition.y;

        private void Press(HelmStandIn page, string id)
        {
            Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;
            page.Pen.ButtonOf(id).Button.onClick.Invoke();
            Hud.FollowHelm();
        }

        [Test]
        public void NoButtonMoves_WhenItWaits_OrGoesOff()
        {
            var page = HelmStandIn.On(Hud);
            string why = null;
            page.Acts = () => new[]
            {
                (new TacSimAct { Id = "ashore", Label = "Step ashore", Command = "+ship/leave", GoesOnce = true }, null),
                (new TacSimAct { Id = "depart", Label = "Depart for Stickney Yards", Command = why == null ? "+ship/undock stickney" : null, Reason = why, Names = "takes her out now." }, "There about 21:20."),
            };
            Lies("docked");
            Flies("docked");
            float ashore = UpTo(page, "ashore"), depart = UpTo(page, "depart"), wide = page.Pen.ButtonOf("depart").Root.sizeDelta.x;
            Assert.AreEqual(13f + 36f + 6f + 40f, depart, 0.01f);

            Press(page, "depart");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Press again to send: takes her out now. There about 21:20.", Hud.Helm.Words);
            Assert.AreEqual((ashore, depart, wide), (UpTo(page, "ashore"), UpTo(page, "depart"), page.Pen.ButtonOf("depart").Root.sizeDelta.x));
            Press(page, "depart");
            CollectionAssert.AreEqual(new[] { "+ship/undock stickney" }, _sent);
            Assert.AreEqual(("Sent", wide), (page.Pen.ButtonOf("depart").Says, page.Pen.ButtonOf("depart").Root.sizeDelta.x));

            why = "The ship is short of fuel.";
            Time.unscaledTime += TacSimKitDesk.SentSeconds + 1f;
            Hud.Helm.Draw();
            Assert.AreEqual((ashore, depart, false), (UpTo(page, "ashore"), UpTo(page, "depart"), page.Pen.ButtonOf("depart").Button.interactable));
            StringAssert.EndsWith("The ship is short of fuel.", Hud.Helm.Words);
        }

        /// <summary>The lines of the server stand whole, however many they are, and the same reason of two acts once.</summary>
        [Test]
        public void EveryReasonStandsWhole_AndOnce()
        {
            var page = HelmStandIn.On(Hud);
            page.Acts = () => new[] { "one", "two" }.Select(id => (new TacSimAct { Id = id, Label = id, Reason = "Nobody lets you." }, (string)null));
            page.Link = ("Open the departure", () => _sent.Add("link"));
            Lies("docked");
            Flies("docked");
            Assert.AreEqual("A sample\nDocked at Ceres Freeport\none\ntwo\nOpen the departure\nNobody lets you.", Hud.Helm.Words);
            Part(TacSimPagePen.LinkName).GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "link" }, _sent);
        }

        [Test]
        public void AnotherBoard_DropsAPressThatWaits()
        {
            var page = HelmStandIn.On(Hud);
            page.Acts = () => new[] { (new TacSimAct { Id = "go", Label = "Go", Command = "+x", Names = "goes" }, (string)null) };
            Lies("docked");
            Flies("docked");
            Press(page, "go");
            Assert.AreEqual(TacSimKitState.Armed, page.Pen.ButtonOf("go").State);
            Lies("settled");
            Flies("docked");
            Assert.AreEqual((TacSimHelmBoard.Pad, TacSimKitState.Rest), (Hud.HelmState.Board, page.Pen.ButtonOf("go").State));
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheBlockAtTheRight_LeavesRoomForTheTitle()
        {
            var page = HelmStandIn.On(Hud);
            (page.Title, page.Right) = ("Ceres Freeport to Stickney Yards by way of Kirkwood Depot and Pallas", ("Arrives in", "7 h 41 min", "about 01:06 (08:06 UTC) tomorrow (7.7 game days)", true));
            Lies("docked");
            Flies("docked");
            Assert.AreEqual("A sample\nCeres Freeport to Stickney Yards by way of Kirkwood Depot and Pallas\nArrives in\n7 h 41 min\nabout 01:06 (08:06 UTC) tomorrow (7.7 game days)", Hud.Helm.Words);
            var texts = Part("HelmStandIn").GetComponentsInChildren<UnityEngine.UI.Text>().ToDictionary(text => text.text, text => text.rectTransform);
            var title = texts[page.Title];
            Assert.LessOrEqual(title.offsetMax.x + 24f, texts["about 01:06 (08:06 UTC) tomorrow (7.7 game days)"].offsetMin.x + 0.01f);
            Assert.AreEqual(780f - 18f, texts["7 h 41 min"].offsetMax.x, 0.01f);
        }

        // ---- Esc ---------------------------------------------------------------------------------------------------------

        [Test]
        public void Esc_ClosesWhatIsOpenOnThePanel_First()
        {
            var page = HelmStandIn.On(Hud);
            Lies("docked");
            Flies("docked");
            page.IsOpen = true;
            Hud.HandleEscape();
            Assert.AreEqual((false, false), (page.IsOpen, Hud.PanelBar.Menu.IsOpen));
            Hud.HandleEscape();
            Assert.IsTrue(Hud.PanelBar.Menu.IsOpen);
        }

        /// <summary>At the helm a side panel holds the keys, as every window does there.</summary>
        [Test]
        public void ASidePanelHoldsTheKeysThere_AndStandsUnderTheFiguresOfTheShip()
        {
            HelmStandIn.On(Hud);
            Lies("docked");
            Flies("docked");
            Hud.QuestionPanel.Show(() => new TacSimPanelPage { Key = "a", Head = new TacSimPanelHead { Title = "A question" } });
            var frame = typeof(TacSimHudController).GetMethod("LateUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            frame.Invoke(Hud, null);
            Assert.AreEqual((true, TacSimFrameLayout.PanelWidth, TacSimFrameLayout.PanelTop), (Hud.HoldsControls, Hud.SideWidth, Hud.Panels.Top));
            Assert.IsTrue(Hud.PanelBar.IsStripShown, "the hold and the tank stay in sight over it");
            Flies("bubble", Fight);
            frame.Invoke(Hud, null);
            Assert.AreEqual((TacSimFrameLayout.TrackerWidth, TacSimFrameLayout.RightAreaTop), (Hud.SideWidth, Hud.Panels.Top));
            Assert.IsFalse(Hud.PanelBar.IsStripShown);
        }
    }
}
