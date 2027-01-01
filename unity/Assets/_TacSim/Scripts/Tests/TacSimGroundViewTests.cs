#if !UNITY_5_3_OR_NEWER
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Surface;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>When the view of the ground opens and closes, and what the client asks for it, in a whole client with the frames of the server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private SurfaceMiningController Stage => _coord.SurfaceStage;

        /// <summary>The bay of the ship on a pad. Rig 1 is out and rig 2 is in the bay, as in the frames.</summary>
        private void OnSiteWithTwoRigs(bool opens = true)
        {
            OpenClient();
            _server.Client.ConnectToRecordedServer();
            _server.Deliver("hello", @"{""proto"":1,""server"":""test"",""features"":[],""panels"":[""site.map""]}");
            TheRoom("bay");
            Stage.SetOreFamilyFilter("metals");
            if (opens) Gets("site.map", TacSimGroundFrames.Site("rest"));
            Assert.AreEqual(opens, Stage.IsExcursionActive);
            Asks();
        }

        private void TheRoom(string deck, string berth = "pad", string first = "out") => Aboard(deck, berth, $@"[{{ ""slot"": 1, ""state"": ""{first}"" }}, {{ ""slot"": 2, ""state"": ""bay"" }}]");

        private void Gets(string feed, JsonNode frame)
        {
            _server.Panel(feed, "keyframe", frame);
            _server.Client.PumpMainThread();
        }

        private void Status(int slot, string state, string doing = "null", int hull = 411, string site = "ahuna_port") => Gets("tv.status", TacSimRigProgressTests.Status(slot, state, doing, hull: hull, site: site));

        /// <summary>A moment passes, and these are the questions for the ground since the last call: `drive 1 metals`.</summary>
        private string[] Asks(float seconds = TacSimSiteAsks.Again + 0.1f)
        {
            Time.unscaledTime += seconds;
            _coord.FollowGround();
            _server.Pass(0);
            var asks = _server.Asked.Where(ask => ask.StartsWith("site.map ")).Select(ask => JsonNode.Parse(ask.Substring("site.map ".Length)))
                .Select(ask => $"{ask.Str("view")} {ask.Int("rig")} {ask.Str("family")}").ToArray();
            _server.Asked.Clear();
            return asks;
        }

        private static JsonNode PickedRigTwo(JsonNode frame = null)
        {
            frame ??= TacSimGroundFrames.Site("rest");
            frame["site"]["addressed"] = JsonNode.FromLong(2);
            frame["you"] = JsonNode.Null;
            // The server centers that map on the ramp.
            frame["site"]["marks"]["hull"] = JsonNode.Parse("[14, 18]");
            return frame;
        }

        /// <summary>The player looks at the rig in the bay, and the other one goes on with its work outside.</summary>
        private void PickRigTwo()
        {
            Stage.SelectRigSlot(2);
            CollectionAssert.AreEqual(new[] { "drive 2 metals" }, Asks());
            Gets("site.map", PickedRigTwo());
        }

        [Test]
        public void ARigInTheBayCanBeLookedAt_WhileAnotherOneIsOut()
        {
            OnSiteWithTwoRigs();
            PickRigTwo();
            Assert.IsTrue(Stage.IsExcursionActive && Stage.IsPickedInBay && !Stage.RigOnGround, "the press on its chip does not throw the player out");
            TheRoom("bay");
            Assert.IsTrue(Stage.IsExcursionActive, "nor does the next frame of the bay");
            _coord.FollowGround();
            Assert.AreNotEqual(Stage.RoverTransform, _coord.CameraRig.GroundVehicleTarget, "the camera looks at the ship on its pad");
            Status(1, "out");
            Status(2, "bay");
            Assert.IsTrue(Stage.IsExcursionActive);
            // The last one comes in.
            Status(1, "bay");
            Assert.IsFalse(Stage.IsExcursionActive);
        }

        [Test]
        public void TheMapOfTheLastRigInTheBay_ClosesTheView()
        {
            OnSiteWithTwoRigs();
            PickRigTwo();
            var frame = PickedRigTwo();
            frame.Rig()["cell"] = JsonNode.Null;
            Gets("site.map", frame);
            Assert.IsFalse(Stage.IsExcursionActive);
        }

        /// <summary>Each status of each rig of this ship asks once for the map of the picked one: the chips and the hoppers are all in it.</summary>
        [Test]
        public void EachStatusOfARig_AsksOnceForThePickedOne()
        {
            OnSiteWithTwoRigs();
            PickRigTwo();
            Assert.AreEqual(0, Asks().Length);
            Status(1, "out");
            CollectionAssert.AreEqual(new[] { "drive 2 metals" }, Asks());
            Status(2, "bay");
            CollectionAssert.AreEqual(new[] { "drive 2 metals" }, Asks());
            var unloaded = PickedRigTwo();
            unloaded.Rig(2)["hopper_kg"] = JsonNode.FromLong(0);
            unloaded["site"]["rigs"].AsArray().Single(row => row.Int("slot") == 2)["contents"] = JsonNode.NewArray();
            Gets("site.map", unloaded);
            Assert.AreEqual(0L, Stage.Ground.Site.RigOf(2).HopperKg);
            Status(1, "out", hull: 999);
            CollectionAssert.IsEmpty(Asks(), "a rig of another ship");
        }

        /// <summary>
        /// The server lets a connection ask 30 times at once and 10 times in a second after that, for all feeds together. Four rigs that report in each frame
        /// of ten seconds, with a quest of another ore and the whole site on the screen, stay far below it, and the last wish goes out.
        /// </summary>
        [Test]
        public void ManyStatuses_AskNoMoreThanTheServerAllows()
        {
            OnSiteWithTwoRigs();
            Stage.SetQuestMiningTarget("carbon_ore", "carbon");
            Stage.SetOreFamilyFilter("metals");
            Stage.Ground.ShowsWhole = true;
            var sent = new List<string>();
            for (int frame = 0; frame < 600; frame++)
            {
                for (int slot = 1; slot <= 4; slot++) Status(slot, "out");
                sent.AddRange(Asks(1f / 60f));
            }
            Assert.LessOrEqual(sent.Count, 33, "three questions in a second");
            foreach (string use in new[] { "drive 1 metals", "drive 1 carbon", "site 1 metals" }) Assert.GreaterOrEqual(sent.Count(one => one == use), 9, use);
            Status(1, "bay");
            Assert.IsNotEmpty(Asks(), "what came too early waits, and is not lost");
        }

        [Test]
        public void TwoStatusesOfOneFrame_AskOnce()
        {
            OnSiteWithTwoRigs();
            _server.Panel("tv.status", "keyframe", TacSimRigProgressTests.Status(1, "out", "null"));
            _server.Panel("tv.status", "keyframe", TacSimRigProgressTests.Status(2, "bay", "null"));
            _server.Client.PumpMainThread();
            CollectionAssert.AreEqual(new[] { "drive 1 metals" }, Asks(0f));
        }

        [Test]
        public void AFrameWithoutAMap_KeepsTheView_AndItIsAskedForAgain()
        {
            OnSiteWithTwoRigs();
            var cold = TacSimGroundFrames.Refused;
            cold["title"] = JsonNode.FromString("Ahuna Flank's ground is still being mapped; try again in a moment.");
            foreach (var refusal in new[] { TacSimGroundFrames.Refused, cold })
            {
                Gets("site.map", refusal);
                Assert.IsTrue(Stage.IsExcursionActive && Stage.RigOnGround);
                Assert.AreEqual(refusal.Str("title"), Stage.Ground.Refused);
                Assert.IsNotNull(Stage.Ground.Site, "the older map stands");
            }
            CollectionAssert.AreEqual(new[] { "drive 1 metals" }, Asks(6f));
            CollectionAssert.IsEmpty(Asks(2f));
            CollectionAssert.AreEqual(new[] { "drive 1 metals" }, Asks(4f));
            Gets("site.map", TacSimGroundFrames.Site("rest"));
            Assert.IsNull(Stage.Ground.Refused);
            CollectionAssert.IsEmpty(Asks(6f));
        }

        [Test]
        public void BackToTheShip_SendsNothing_AndShowTheRigOpensItAgain()
        {
            OnSiteWithTwoRigs();
            _sent.Clear();
            _server.Commands.Clear();
            _coord.ExecutePlayerCommand("ui:leave_ground");
            Assert.IsFalse(Stage.IsExcursionActive);
            Assert.AreEqual(TacSimActiveStage.ShipInteriorWalk, _coord.ActiveStage);
            Gets("site.map", TacSimGroundFrames.Site("rest"));
            Status(1, "out");
            Gets("site.map", TacSimGroundFrames.Site("rest"));
            TheRoom("bay");
            Assert.IsFalse(Stage.IsExcursionActive, "no frame takes the player back");
            _server.Pass(0);
            CollectionAssert.IsEmpty(_sent);
            CollectionAssert.IsEmpty(_server.Commands);

            _coord.ExecutePlayerCommand("ui:show_rig");
            Assert.IsTrue(Stage.IsExcursionActive);
            CollectionAssert.AreEquivalent(new[] { "drive 1 metals", "site 1 metals" }, Asks().Distinct());
            CollectionAssert.IsEmpty(_server.Commands);
        }

        [Test]
        public void ShowTheRig_ShowsTheOneThatIsOut_AndNothingWithoutOne()
        {
            OnSiteWithTwoRigs(opens: false);
            Status(1, "out");
            Status(2, "bay");
            Assert.AreEqual(2, Stage.AddressedRigSlot, "the last one that reported");
            _coord.ExecutePlayerCommand("ui:show_rig");
            Assert.AreEqual((true, 1), (Stage.IsExcursionActive, Stage.AddressedRigSlot));
            Status(1, "bay");
            Assert.IsFalse(Stage.IsExcursionActive);
            _coord.ExecutePlayerCommand("ui:show_rig");
            Assert.IsFalse(Stage.IsExcursionActive);
        }

        /// <summary>The room says it of a rig in the bay. Of one that is out it does not say on which site that is.</summary>
        [Test]
        public void ABayThatTheRoomNames_EndsTheGround()
        {
            OnSiteWithTwoRigs();
            TheRoom("bay", first: "bay");
            Assert.IsFalse(Trade.Rigs.AnyOnSite || Stage.IsExcursionActive);
            TheRoom("bay");
            Assert.IsFalse(Trade.Rigs.AnyOnSite, "out, and perhaps where the ship left it");
        }

        /// <summary>Opened from the bridge, the view stays while frames of the bridge come, and closes when the player is somewhere else.</summary>
        [Test]
        public void TheViewStays_WhereThePlayerOpenedIt()
        {
            OnSiteWithTwoRigs();
            TheRoom("bridge");
            Assert.IsFalse(Stage.IsExcursionActive);
            _coord.ExecutePlayerCommand("ui:show_rig");
            TheRoom("bridge");
            Assert.IsTrue(Stage.IsExcursionActive);
            TheRoom("hold");
            Assert.IsFalse(Stage.IsExcursionActive);
        }

        [Test]
        public void TheShipThatLeavesThePad_ClosesTheView_AlsoWithARigLeftBehind()
        {
            OnSiteWithTwoRigs();
            TheRoom("bay", "way");
            Assert.IsFalse(Stage.IsExcursionActive);
            Assert.IsNull(Stage.Ground.Site);
            // The rig is out, on a site where the ship is no longer.
            Assert.IsFalse(Trade.Rigs.AnyOnSite);
        }

        /// <summary>A rig that the ship left behind still reports, at each sign-in too. It opens no ground in flight, nor on the pad of another site.</summary>
        [Test]
        public void ARigLeftBehind_IsNotOnTheSiteOfTheShip()
        {
            OnSiteWithTwoRigs();
            TheRoom("bridge", "way");
            void Check(string when, string site = "ahuna_port")
            {
                Status(1, "out", site: site);
                Assert.IsFalse(Trade.Rigs.AnyOnSite, when);
                _coord.ExecutePlayerCommand("ui:show_rig");
                Assert.IsFalse(Stage.IsExcursionActive, when);
            }
            Check("in flight");
            TheRoom("bridge");
            Assert.IsTrue(Trade.Rigs.AnyOnSite, "she came back to it");
            TheRoom("bridge", "way");
            TheRoom("bridge");
            Check("on another pad", "occator_port");
            // The map of this site names it too, without a cell, and it works there.
            var frame = TacSimGroundFrames.Site("run");
            frame.Rig()["cell"] = JsonNode.Null;
            Status(1, "out", TacSimRigProgressTests.Cycle, site: "occator_port");
            Gets("site.map", frame);
            Assert.IsFalse(Trade.Rigs.AnyOnSite || Stage.IsExcursionActive);
        }

        /// <summary>The feed of the ship can say that she has left before the room does, and the last map still has the rig.</summary>
        [Test]
        public void AShipThatHasJustLeft_ShowsNoRig()
        {
            OnSiteWithTwoRigs();
            _coord.ExecutePlayerCommand("ui:leave_ground");
            ShipSays("on the first leg");
            Trade.ApplyPortTradeFeed(_server.Frames["port.trade"]);
            Assert.AreEqual(("under_way", string.Empty, true), (Trade.BerthState, Trade.SiteOfShip, Trade.Rigs.AnyOnSite));
            _coord.ExecutePlayerCommand("ui:show_rig");
            Assert.IsFalse(Stage.IsExcursionActive);
        }

        /// <summary>Down the ramp the view stays, also with the last rig.</summary>
        [Test]
        public void TheViewStays_WhileARigGoesDownTheRamp()
        {
            OnSiteWithTwoRigs();
            var status = TacSimGroundFrames.Site("ramp_status");
            status["rig"]["hull"] = JsonNode.FromLong(411);
            Gets("tv.status", status);
            Gets("site.map", TacSimGroundFrames.Site("ramp"));
            Assert.IsTrue(Stage.IsExcursionActive && Trade.Rigs.AnyOnSite);
        }

        /// <summary>The keys drive on from where the picked rig stands. In the bay it stands nowhere, and the cell would be that of the rig before.</summary>
        [Test]
        public void TheKeys_DriveOnlyARigOnTheGround()
        {
            OnSiteWithTwoRigs();
            string[] Drives()
            {
                _server.Commands.Clear();
                Time.unscaledTime += 1f;
                typeof(SurfaceMiningController).GetMethod("Update", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(Stage, null);
                _server.Pass(0);
                return _server.Commands.Where(line => line.Contains("drive")).ToArray();
            }
            Input.Held.Add(KeyCode.W);
            try
            {
                CollectionAssert.AreEqual(new[] { "+tv/1 drive 18,25 go" }, Drives());
                Stage.SelectRigSlot(2);
                CollectionAssert.IsEmpty(Drives(), "its map is still to come");
                Asks();
                Gets("site.map", PickedRigTwo());
                Assert.IsTrue(Stage.IsPickedInBay);
                CollectionAssert.IsEmpty(Drives());
            }
            finally
            {
                Input.Held.Clear();
            }
        }

        /// <summary>The distances of the whole site are from the pad. They must reach no row, no mesh and no step.</summary>
        [Test]
        public void TheMapOfTheWholeSite_ChangesNothingButItsOwnPicture()
        {
            OnSiteWithTwoRigs();
            Stage.SetQuestMiningTarget("metal_ore", "metals");
            Gets("site.map", TacSimGroundFrames.Site("rest"));
            (TacSimSiteView, TacSimGroundMapData, DecodedTerrainGrid, int, string, int?) Seen() =>
                (Stage.Ground.Site, Stage.Ground.Near, Stage.TerrainGrid, Stage.OreBeacons.Count, Stage.QuestReadings().NearestPocket?.Target + Stage.QuestReadings().NearestPocket?.Metres, Stage.PocketMetres());
            var was = Seen();
            Assert.AreEqual("M1650", was.Item5);
            Assert.IsNull(Stage.Ground.Ship, "the pad is not in the window");
            Gets("site.map", TacSimGroundFrames.Site("whole"));
            Assert.AreEqual(was, Seen());
            Assert.AreEqual(256, Stage.Ground.Whole.SideOfSite);
            Assert.AreEqual(Stage.Ground.Whole.Ship, Stage.Ground.Ship);
            // Nor when it is the answer before the first map of a rig.
            Stage.ForgetSite();
            Gets("site.map", TacSimGroundFrames.Site("whole"));
            Assert.IsTrue(Stage.Ground.Site == null && Stage.QuestReadings() == null);
        }

        /// <summary>An answer for the tab before does not draw under the new one, and the client never waits for good.</summary>
        [Test]
        public void AnAnswerForTheOreBefore_IsNotDrawnUnderTheNewOne()
        {
            OnSiteWithTwoRigs();
            _coord.ExecutePlayerCommand("surface:family:volatiles");
            _coord.ExecutePlayerCommand("surface:family:carbon");
            CollectionAssert.AreEqual(new[] { "drive 1 volatiles", "drive 1 carbon" }, Asks(0f).Concat(Asks(0.3f)));
            JsonNode Of(string family)
            {
                var frame = TacSimGroundFrames.Site("rest");
                frame["site"]["family_word"] = JsonNode.FromString(family);
                return frame;
            }
            Gets("site.map", Of("volatiles"));
            Assert.AreEqual(("metals", "carbon"), (Stage.Ground.Site.Family, Stage.ActiveOreFamily));
            Gets("site.map", Of("carbon"));
            Assert.AreEqual("carbon", Stage.Ground.Site.Family);
            // The last answer counts, whatever it is of.
            _coord.ExecutePlayerCommand("surface:family:metals");
            Asks();
            Gets("site.map", Of("strategic"));
            Assert.AreEqual("strategic", Stage.Ground.Site.Family);
        }

        /// <summary>The place of the ship is that of the map around a rig, to the cell, and holds when a rig stands on it or the window moves on.</summary>
        [Test]
        public void ThePlaceOfTheShip_IsTheNearOne_AndThenThatOfTheWholeSite()
        {
            OnSiteWithTwoRigs();
            Gets("site.map", TacSimGroundFrames.Of512("site"));
            var wide = Stage.Ground.Ship;
            Gets("site.map", TacSimGroundFrames.Of512("drive"));
            Assert.AreEqual(new Vector2(2_565f, 2_565f), Stage.Ground.Ship);
            Assert.AreNotEqual(wide, Stage.Ground.Ship);
            var without = TacSimGroundFrames.Of512("drive");
            without["site"]["marks"]["hull"] = JsonNode.Null;
            Gets("site.map", without);
            Assert.AreEqual(new Vector2(2_565f, 2_565f), Stage.Ground.Ship);
            Assert.AreEqual(511, Stage.LastCell(270), "the keys drive to the edge of the site");
            Gets("site.map", TacSimGroundFrames.Site("rest"));
            Assert.IsNull(Stage.Ground.Ship, "another site");
            Assert.AreEqual(255, Stage.LastCell(32));
        }

        /// <summary>What nobody told is unknown, on the sheet and in the directory too. There is no hold of 86 t and no rig in a cradle.</summary>
        [Test]
        public void TheSheetAndTheDirectory_SayUnknown()
        {
            OpenClient();
            Assert.AreEqual((string.Empty, (int?)null, "unknown", "unknown"), (Stage.StatusSummaryLine, Stage.HoldUnreservedTonnes, Stage.HopperSaid, Stage.ChargeSaid));
            Stage.ApplySiteMapFrame(TacSimGroundFrames.Site("rest"));
            Assert.AreEqual(("0 / 12 t", "95%"), (Stage.HopperSaid, Stage.ChargeSaid));
            Assert.AreEqual(TacSimGroundFrames.Site("rest")["site"]["hold"].Int("room_t"), Stage.HoldUnreservedTonnes);
            Assert.AreEqual("Rig 1 scanned 5 fields from regolith; 1 hidden from the mast:", Stage.StatusSummaryLine, "the newest line of the log, which is an object");
            var untold = TacSimGroundFrames.Site("rest");
            untold["site"]["hold"] = JsonNode.Null;
            Stage.ApplySiteMapFrame(untold);
            Assert.IsNull(Stage.HoldUnreservedTonnes);
        }

        [Test]
        public void TheStepOfTheQuest_GoesByThePocketAndNotByTheMeters()
        {
            OnSiteWithTwoRigs();
            Stage.SetQuestMiningTarget("metal_ore", "metals");
            var frame = TacSimGroundFrames.Site("rest");
            frame.Rig()["cell"] = JsonNode.Parse("[16, 20]");
            var row = frame["site"]["readings"].AsArray().Single(one => one.Str("target") == "M165");
            row["m"] = JsonNode.FromLong(20);
            Gets("site.map", frame);
            Assert.IsTrue(Stage.QuestReadings().NearestPocket.Value.IsHere);
            frame.Rig()["cell"] = JsonNode.Parse("[15, 20]");
            row["m"] = JsonNode.FromLong(10);
            Gets("site.map", frame);
            Assert.IsFalse(Stage.QuestReadings().NearestPocket.Value.IsHere, "another pocket, and only one cell off");
        }

        /// <summary>In an open field some pairs may do both, and nobody tells which, so neither is taken away.</summary>
        [Test]
        public void AnOpenField_LeavesReleaseAndLoadToTheServer()
        {
            var board = new TacSimRigBoard();
            board.ReadRoom(new[] { (1, "out") });
            board.ReadField(JsonNode.Parse(@"{ ""rows"": [{ ""port_name"": ""Ahuna Flank"", ""ordinal"": 1 }] }"), JsonNode.Parse(@"{ ""aboard_docked_port_name"": ""Ahuna Flank"" }"));
            foreach (string free in new[] { "release go", "load", "load go", "recover go", "mine stop", "posture hold" }) Assert.IsNull(board.FieldRefuses($"+tv/1 {free}"), free);
            foreach (string held in new[] { "scan go", "drive J45 go", "tow go", "pickup 3 go", "scrap 3 go", "dump go", "launch go" }) Assert.IsNotNull(board.FieldRefuses($"+tv/1 {held}"), held);
        }

        /// <summary>On the ground the card of the quest stays away, and what it says is still there for the one line that stands for it.</summary>
        [Test]
        public void TheCardOfTheQuest_StepsBackOnTheGround_AndKeepsItsWords()
        {
            OnSiteWithTwoRigs();
            var quests = _coord.Hud.QuestJournal;
            quests.ApplyQuestsPanel(TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, 0));
            quests.SyncTrackerVisibility(TacSimActiveStage.PlanetarySurface, rightCornerBusy: false);
            Assert.IsTrue(quests.IsTrackerVisible);
            quests.StandOnGround(true);
            quests.SyncTrackerVisibility(TacSimActiveStage.PlanetarySurface, rightCornerBusy: false);
            Assert.IsFalse(quests.IsTrackerVisible);
            Assert.IsNotNull(quests.ShownCard);
            quests.StandOnGround(false);
            quests.SyncTrackerVisibility(TacSimActiveStage.PlanetarySurface, rightCornerBusy: false);
            Assert.IsTrue(quests.IsTrackerVisible);
        }
    }
}
#endif
