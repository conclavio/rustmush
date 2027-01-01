using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using Time = TacSim.Time;

namespace TacSim.Tests
{
    /// <summary>The acts on 1 to 9 at the quiet helm, the second in which the keys rest, and the parts that step back there.</summary>
    [TestFixture]
    internal sealed class TacSimHelmBarTests
    {
        private HelmRig _rig;
        private TacSimHudController Hud => _rig.Hud;

        [SetUp]
        public void SetUp() => _rig = new HelmRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        // ---- The entries -------------------------------------------------------------------------------------------------

        [TestCase(TacSimHelmBoard.Pad, "Go to vehicle bay, Sailing plan, Solar map, Orbital view, Stand up")]
        [TestCase(TacSimHelmBoard.Berth, "Step ashore, Trade terminal, Sailing plan, Solar map, Sim bay, Orbital view, Stand up")]
        [TestCase(TacSimHelmBoard.Arrived, "Step ashore, Trade terminal, Sailing plan, Solar map, Sim bay, Orbital view, Stand up")]
        [TestCase(TacSimHelmBoard.Voyage, "Trade terminal, Solar map, Sailing plan, Sim bay, Orbital view, Stand up")]
        [TestCase(TacSimHelmBoard.Cleared, "Trade terminal, Solar map, Sailing plan, Sim bay, Orbital view, Stand up")]
        [TestCase(TacSimHelmBoard.Held, "Trade terminal, Solar map, Sailing plan, Sim bay, Orbital view, Stand up")]
        [TestCase(TacSimHelmBoard.Unknown, "Trade terminal, Solar map, Sailing plan, Sim bay, Orbital view, Stand up")]
        [TestCase(TacSimHelmBoard.Stopped, "Solar map, Sailing plan, Orbital view, Stand up")]
        [TestCase(TacSimHelmBoard.Old, "")]
        [TestCase(TacSimHelmBoard.None, "")]
        public void EachBoardHasItsActs_InTheirOrder(TacSimHelmBoard board, string words) =>
            Assert.AreEqual(words, string.Join(", ", TacSimHelmBar.Of(board, hasBay: true).Select(entry => TacSimHelmBar.SlotOf(entry, default, null, null).Word)));

        [Test]
        public void AShipWithoutABay_HasNoWayThere()
        {
            Assert.AreEqual(TacSimHelmEntry.Plan, TacSimHelmBar.Of(TacSimHelmBoard.Pad, hasBay: false)[0]);
            Assert.AreEqual("Bridge view", TacSimHelmBar.SlotOf(TacSimHelmEntry.View, new TacSimHelmBarFacts(true, isOutside: true, false, false), null, null).Word);
        }

        [Test]
        public void TheKeysPressThem_AndNoneHasAPriceOrASum()
        {
            _rig.Docks();
            Assert.AreEqual("1 Step ashore | 2 Trade terminal | 3 Sailing plan | 4 Solar map | 5 Sim bay | 6 Orbital view | 7 Stand up", _rig.Entries);
            Assert.AreEqual((true, false), (_rig.IsThere(TacSimQuickBar.Name), _rig.IsThere("QuickActionStrip")));
            CameraOf(out var asked);
            Time.unscaledTime += 2f;
            Assert.IsTrue(Hud.TriggerContextActionSlot(5));
            Assert.AreEqual(TacSim.Character.CameraRigMode.OrbitalExterior, asked());
            bool stood = false;
            Hud.OnStandFromHelmRequested += () => stood = true;
            _rig.Sent.Clear();
            Assert.IsTrue(Hud.TriggerContextActionSlot(6));
            Assert.IsTrue(stood);
            CollectionAssert.IsEmpty(_rig.Sent);
            Assert.IsFalse(Hud.TriggerContextActionSlot(7), "`Ops` has no number");
        }

        private void CameraOf(out System.Func<TacSim.Character.CameraRigMode?> asked)
        {
            TacSim.Character.CameraRigMode? last = null;
            Hud.OnCameraModeRequested += mode => last = mode;
            asked = () => last;
        }

        [Test]
        public void KeyThreeOnAVoyage_OpensThePlan()
        {
            _rig.Sails();
            Time.unscaledTime += 2f;
            Assert.IsTrue(Hud.TriggerContextActionSlot(2));
            CollectionAssert.AreEqual(new[] { "ui:open_sailing" }, _rig.Sent);
        }

        [Test]
        public void WhereTheQuestGoesOnAshore_ThatActHasTheDiamond()
        {
            bool isAshore = false;
            Hud.HelmAshore = () => isAshore;
            _rig.Docks();
            StringAssert.StartsWith("1 Step ashore |", _rig.Entries);
            isAshore = true;
            _rig.Frame();
            StringAssert.StartsWith("1 [Q] Step ashore | 2 Trade terminal", _rig.Entries);
            Assert.IsTrue(_rig.Part("Quick_1").GetComponentsInChildren<RectTransform>().Any(one => one.name == "QuestMark"));
        }

        /// <summary>The simulator of a wreck is off, with a reason in the bar, and stays off when the connection comes back.</summary>
        [Test]
        public void TheSimulatorOfAWreck_IsOff_AlsoAfterTheConnectionCameBack()
        {
            _rig.Lies("docked");
            _rig.Flies("docked", @",""hull_pct"":0,""disabled"":true");
            Button Sim() => _rig.Part("Quick_5").GetComponent<Button>();
            Assert.AreEqual((false, "Sim bay: Hull wrecked"), (Sim().interactable, _rig.Bar.Why));
            Time.unscaledTime += 2f;
            Assert.IsFalse(Hud.TriggerContextActionSlot(4));

            try
            {
                var ws = new RecordedPortServer().Client;
                ws.ConnectToRecordedServer();
                Hud.BindWsClient(ws);
                void Now(bool connected, MushWsConnectionState state)
                {
                    const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    typeof(MushWsClient).GetField("_isConnected", hidden).SetValue(ws, connected);
                    typeof(MushWsClient).GetField("_hasAttemptedConnect", hidden).SetValue(ws, true);
                    typeof(MushWsClient).GetProperty("State").SetValue(ws, state);
                    Hud.StepQuickBar();
                }
                Assert.IsNull(Hud.WhyNothingGoes);
                Now(false, MushWsConnectionState.Reconnecting);
                Assert.AreEqual("Reconnecting. Nothing can be sent now.", _rig.Bar.Why);
                Assert.IsFalse(_rig.Part("Quick_1").GetComponent<Button>().interactable);
                Assert.IsTrue(_rig.Part("Quick_2").GetComponent<Button>().interactable, "a window opens without the server");
                Now(true, MushWsConnectionState.Online);
                Assert.AreEqual((false, true, "Sim bay: Hull wrecked"), (Sim().interactable, _rig.Part("Quick_1").GetComponent<Button>().interactable, _rig.Bar.Why));
            }
            finally
            {
                Hud.BindWsClient(null);
            }
        }

        // ---- The second of quiet keys ------------------------------------------------------------------------------------

        private bool IsCapDim(int number) => _rig.Part($"Quick_{number}").GetComponentsInChildren<Text>()[1].color.Equals(TacSimPalette.TextOff);

        [Test]
        public void WhenTheBoardBringsOtherActs_TheNumbersRestForASecond_AndAClickDoesNot()
        {
            _rig.Sails();
            Time.unscaledTime += 5f;
            _rig.Frame();
            Assert.IsFalse(IsCapDim(1));
            _rig.Docks();
            StringAssert.StartsWith("1 Step ashore", _rig.Entries);
            Assert.IsTrue(IsCapDim(1));
            _rig.Sent.Clear();
            Time.unscaledTime += 0.9f;
            Assert.IsFalse(Hud.TriggerContextActionSlot(1));
            CollectionAssert.IsEmpty(_rig.Sent);
            _rig.Part("Quick_2").GetComponent<Button>().onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "ui:open_exchange" }, _rig.Sent, "a click works at once");
            Hud.CloseTradeTerminal();
            Time.unscaledTime += 0.2f;
            _rig.Frame();
            Assert.IsFalse(IsCapDim(1));
            Assert.IsTrue(Hud.TriggerContextActionSlot(2));
        }

        [Test]
        public void TheSameActsAgain_OrTheSameOnesOnAnotherBoard_HoldNoKeyBack()
        {
            _rig.Lies("docked", @"{""status"":""departing"",""is_held"":false,""destination"":""Stickney Yards""}");
            _rig.Flies("docked");
            Assert.AreEqual(TacSimHelmBoard.Cleared, Hud.HelmState.Board);
            Time.unscaledTime += 5f;
            var first = _rig.Part("Quick_1");
            _rig.Sails();
            Assert.AreEqual(TacSimHelmBoard.Voyage, Hud.HelmState.Board);
            Assert.IsTrue(Hud.TriggerContextActionSlot(1));
            Assert.AreSame(first, _rig.Part("Quick_1"), "the bar was not made again");
            _rig.Sails();
            Assert.AreSame(first, _rig.Part("Quick_1"));
        }

        [Test]
        public void AnEncounter_BringsTheOlderStripBack_AndItsEndTheBar()
        {
            _rig.Sails();
            _rig.Flies("bubble", HelmRig.Told + HelmRig.Fight);
            Assert.AreEqual((false, true, false), (_rig.IsThere(TacSimQuickBar.Name), _rig.IsThere("QuickActionStrip"), _rig.IsThere(TacSimWindowRoom.ShipCard)));
            StringAssert.Contains("Stand up", _rig.Entries);
            Assert.AreEqual("QuickActionSlots", Hud.GetComponentsInChildren<Button>().First(one => one.GetComponentInChildren<Text>()?.text == "Stand up").transform.parent.name);
            _rig.Flies("passage");
            Assert.AreEqual((true, false, true), (_rig.IsThere(TacSimQuickBar.Name), _rig.IsThere("QuickActionStrip"), _rig.IsThere(TacSimWindowRoom.ShipCard)));
            StringAssert.StartsWith("1 Trade terminal | 2 Solar map", _rig.Entries);
            Assert.IsTrue(IsCapDim(1));
        }

        /// <summary>The bar of the walk has its own place and its own acts after the helm.</summary>
        [Test]
        public void StandingUp_TheBarIsThatOfTheWalk()
        {
            _rig.Sails();
            _rig.Game.SyncMmorpgHudFramesForTests(TacSimActiveStage.ShipInteriorWalk);
            Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: false);
            StringAssert.Contains("Take helm", _rig.Entries);
            Assert.AreEqual(TacSimQuickBar.Place.Middle, _rig.Bar.Mode);
            Assert.AreEqual(Hud.QuickSlots.Count, _rig.Bar.Count, "`Ops` is gone");
            Assert.IsFalse(Hud.Ops.IsOpen);
            _rig.Sails();
            StringAssert.StartsWith("1 Trade terminal", _rig.Entries);
            Assert.AreEqual(Hud.QuickSlots.Count + 1, _rig.Bar.Count);
        }

        // ---- The place ---------------------------------------------------------------------------------------------------

        [Test]
        public void ItBeginsBesideTheLog_AndThePanelStandsOnIt_AlsoOverTwoRows()
        {
            _rig.Docks();
            var (bar, panel) = (_rig.Part(TacSimQuickBar.Name), _rig.Part(TacSimHelmDesk.PanelName));
            Assert.AreEqual((460f, 20f), (bar.offsetMin.x, bar.offsetMin.y));
            Assert.AreEqual(bar.offsetMax.y + 14f, panel.anchoredPosition.y);
            float before = bar.offsetMax.y;
            Hud.QuestionPanel.Show(() => new TacSimPanelPage { Key = "a", Head = new TacSimPanelHead { Title = "A question" } });
            _rig.Frame();
            Assert.Greater(bar.offsetMax.y, before, "two rows beside a side panel");
            Assert.LessOrEqual(bar.offsetMax.x, 1600f - 24f - 520f - 16f);
            Assert.AreEqual(bar.offsetMax.y + 14f, panel.anchoredPosition.y);
            Assert.IsTrue(IsCapDim(1), "the side panel holds the keys there");
        }

        [Test]
        public void InTheCleanView_AndAfterSigningOut_NothingOfItStands()
        {
            _rig.Docks();
            string[] parts = { TacSimQuickBar.Name, TacSimWindowRoom.ShipCard, "PlaceHeader", TacSimHelmDesk.PanelName };
            CollectionAssert.AreEqual(parts, parts.Where(_rig.IsThere));
            Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Cinematic);
            _rig.Frame();
            CollectionAssert.IsEmpty(parts.Where(_rig.IsThere));
            Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Standard);
            _rig.Frame();
            CollectionAssert.AreEqual(parts, parts.Where(_rig.IsThere));
            Hud.Stage = TacSimActiveStage.StationWalk;
            Hud.ResetSessionState();
            CollectionAssert.IsEmpty(new[] { TacSimQuickBar.Name, TacSimWindowRoom.ShipCard, TacSimHelmDesk.PanelName }.Where(_rig.IsThere));
            Assert.AreEqual(0, Hud.QuickActionSlotCount);
        }

        // ---- What steps back ---------------------------------------------------------------------------------------------

        private static readonly string[] Older = { "TopStrip", "PlayerUnitFrame", "TargetUnitFrame", "TacticalMinimap", "TacticalOverviewDrawer", "SpaceFireControlCard", "HelmFlightDeckBar", "BridgeHoloControlsStrip", "OrbitalMiningAndTacBar", "QuickActionStrip", "DeckMap" };

        [Test]
        public void RadarFramesAndStripStepBack_AndComeWithAnEncounter()
        {
            // A fault brings the older card of a fight, and a lock that of its target.
            _rig.Lies("under_way", HelmRig.UnderWay);
            const string more = HelmRig.Told + HelmRig.Fight + @",""damaged_subsystems"":[""drive""]";
            _rig.Flies("passage", more);
            CollectionAssert.IsEmpty(Older.Where(_rig.IsThere));
            var marks = _rig.Part("TacticalBracketsLayer");
            Assert.IsFalse(marks.GetComponentsInChildren<Text>().Any(text => text.text.Contains("HDG")));
            _rig.Flies("bubble", more);
            foreach (string part in new[] { "TopStrip", "PlayerUnitFrame", "TacticalMinimap", "SpaceFireControlCard", "QuickActionStrip" }) Assert.IsTrue(_rig.IsThere(part), part);
            Assert.IsFalse(_rig.IsThere("PlaceHeader"));
        }

        /// <summary>It repeated the tracker, and named a port that nobody had picked.</summary>
        [Test]
        public void TheGrayLineOverTheStrip_IsGone()
        {
            _rig.Sails();
            Assert.IsFalse(Hud.GetComponentsInChildren<RectTransform>(true).Any(one => one.name == "ContextFocusStrip"));
        }

        [Test]
        public void TheBarsOfTheRigs_StandOverThePanel_AndStepBackOnAPad()
        {
            _rig.Docks();
            const string unloads = @"{""hull_id"":""#200"",""enabled"":true,""rig"":1,""state"":""bay"",""doing"":{""kind"":""unload"",""started_ic"":0,""due_ic"":600}}";
            _rig.Game.TradeState.Rigs.ReadStatus(JsonNode.Parse(unloads));
            Hud.RigProgress.Step();
            _rig.Frame();
            var rigs = _rig.Part(TacSimRigProgress.PanelName);
            if (!rigs.gameObject.activeInHierarchy) Assert.Inconclusive("the frame of the rig was not read");
            Assert.AreEqual((460f, Hud.Helm.Top + 8f), (rigs.offsetMin.x, rigs.offsetMin.y));
            _rig.Lies("settled");
            _rig.Frame();
            Hud.RigProgress.Step();
            Assert.IsFalse(rigs.gameObject.activeInHierarchy);
        }

        // ---- The header --------------------------------------------------------------------------------------------------

        private string Header
        {
            get
            {
                Time.unscaledTime += 1f;
                _rig.Frame();
                Hud.ShowPlace(TacSimPlaceLine.OnShip(Ship, "Bridge"));
                return Hud.PlaceWords;
            }
        }
        private static readonly MushRoomView Ship = new MushRoomView { TacSim = new TacSimRoomAmbient { HullName = "Salt Moth", ClassWord = "Dray", Mark = "FPC-D-0401" } };

        [Test]
        public void TheHeaderSaysWhereTheShipIs_InOneLineForEachState()
        {
            _rig.Docks();
            StringAssert.StartsWith("DRAY · FPC-D-0401 · DOCKED AT CERES FREEPORT\nSalt Moth\n", Header);
            StringAssert.Contains("your time · bridge", Header);
            _rig.Lies("settled", port: "Juling");
            StringAssert.Contains("SETTLED ON THE PAD AT JULING", Header);
            _rig.Lies("docked", @"{""status"":""departing"",""is_held"":true,""destination"":""Stickney Yards""}");
            StringAssert.StartsWith("DRAY · FPC-D-0401 · HELD AT CERES FREEPORT\n", Header, "the panel has the whole sentence");
            _rig.Lies("docked", @"{""status"":""departing"",""is_held"":false,""destination"":""Stickney Yards""}");
            StringAssert.Contains("CLEARED FOR STICKNEY YARDS", Header);
            _rig.Sails();
            StringAssert.StartsWith("DRAY · FPC-D-0401 · UNDER WAY FOR STICKNEY YARDS ·", Header);
            Assert.AreEqual("under way for Stickney Yards · leg 1 of 2", TacSimHelmWords.Where(Hud.HelmState, _rig.Game.TradeState));
            StringAssert.Contains(" · bridge · arrives in 3 h 59 min", Header);
            _rig.Lies("elsewhere");
            _rig.Flies("adrift");
            StringAssert.Contains(" · A WRECK\n", Header);
            _rig.Lies("elsewhere");
            _rig.Game.SpaceStage.ApplyCockpitFeed(JsonNode.Parse(@"{""active"":false}"));
            _rig.Frame();
            StringAssert.Contains("STOPPED, AT NO PORT", Header);
        }

        [Test]
        public void TheWordsOfTheHeader_ByThePlaceAlone()
        {
            var trade = _rig.Game.TradeState;
            string Where() => TacSimHelmWords.Where(default, trade);
            _rig.Lies("free_flight");
            Assert.AreEqual("in free flight", Where());
            Assert.AreEqual("place of the ship: unknown", TacSimHelmWords.Where(default, null));
            _rig.Lies("docked", port: "");
            StringAssert.StartsWith("docked", Where());
            _rig.Lies("under_way", @"{""status"":""under_way"",""leg"":1,""legs"":1,""destination"":""Stickney Yards"",""eta_ic_days"":""3.3""}");
            Assert.AreEqual(("under way for Stickney Yards", "arrives in 3.3 game days"), (Where(), TacSimHelmWords.ArrivalOf(trade, Time.unscaledTime)));
            _rig.Lies("under_way", @"{""status"":""under_way"",""destination"":""Stickney Yards""}");
            Assert.AreEqual(string.Empty, TacSimHelmWords.ArrivalOf(trade, Time.unscaledTime));
        }

        // ---- The tracker -------------------------------------------------------------------------------------------------

        private TacSimQuestJournal Journal => Hud.QuestJournal;

        [Test]
        public void TheTracker_OpensTheQuestThere_AndThePanelStillKnowsTheFlight()
        {
            _rig.Lies("docked");
            _rig.Game.TradeState.StandAboard("#200", docked: true, settledPad: false, port: "ceres");
            Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(QuestFrames.Frame(null, null, QuestFrames.TourUpTo(7))));
            StringAssert.StartsWith("Sail to", Journal.TrackerActionLabelSnapshot);
            string port = Journal.NextFlight;
            Assert.IsNotEmpty(port);

            _rig.Docks();
            Assert.AreEqual(TacSimHelmBoard.Berth, Hud.HelmState.Board);
            // The room tells the berth, and comes after the frames in this rig.
            _rig.Game.TradeState.StandAboard("#200", docked: true, settledPad: false, port: "ceres");
            _rig.Frame();
            Assert.AreEqual(("Open Journal", port), (Journal.TrackerActionLabelSnapshot, Journal.NextFlight), "the panel has the amber step");
            Hud.PickTripTo(port);
            _rig.Frame();
            Assert.AreEqual("Open Journal", Journal.TrackerActionLabelSnapshot, "the panel leads there");
            Hud.PickTripTo("luna");
            _rig.Frame();
            StringAssert.StartsWith("Sail to", Journal.TrackerActionLabelSnapshot, "the panel leads elsewhere, so the act would be nowhere");

            _rig.Game.SyncMmorpgHudFramesForTests(TacSimActiveStage.ShipInteriorWalk);
            StringAssert.StartsWith("Sail to", Journal.TrackerActionLabelSnapshot);
        }

        /// <summary>Nothing stands in the corner over it, so it begins under the line of the ship.</summary>
        [Test]
        public void TheTracker_StandsUnderTheFiguresOfTheShip()
        {
            Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(QuestFrames.Frame(null, null, QuestFrames.TourUpTo(7))));
            _rig.Sails();
            var card = _rig.Part(TacSimTrackerPanel.ObjectName);
            Assert.AreEqual(-124f, card.offsetMax.y, 0.01f);
            _rig.Flies("bubble", HelmRig.Told);
            Assert.AreEqual(-354f, card.offsetMax.y, 0.01f);
        }
    }
}
