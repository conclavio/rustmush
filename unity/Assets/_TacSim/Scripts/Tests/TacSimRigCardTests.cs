#if !UNITY_5_3_OR_NEWER
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The header of the ground and the card of the picked rig: what was told, never a figure that nobody told, and the posture.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private TacSimRigCard RigCard => (TacSimRigCard)NewGround.PartOf(TacSimGroundPlace.RigCard);

        private string[] CardOf(JsonNode frame)
        {
            Maps2(frame);
            return RigCard.Words.Split('\n');
        }

        private string[] Header
        {
            get
            {
                Frame(0.3f);
                _coord.Hud.Ground.Draw();
                FollowThePlace();
                return _coord.Hud.PlaceWords.Split('\n');
            }
        }

        private void FollowThePlace() => typeof(TacSimHudController).GetMethod("FollowPlace", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(_coord.Hud, null);

        [Test]
        public void TheHeader_SaysWhichRigAndWhere()
        {
            TheNewGround();
            Assert.AreEqual(("ROVER RIG · OWP-TV-01 · AHUNA FLANK, CERES", "Rig 1"), (Header[0], Header[1]));
            StringAssert.IsMatch(@"^\d\d:\d\d your time · square \(18, 22\)( · .+ on the pad)?$", Header[2]);
            StringAssert.DoesNotContain("station time", Header[2]);
            // Another rig is picked, and the newest map is still that around the first one.
            var both = TacSimGroundFrames.Site("rest");
            both.Rig(2)["cell"] = JsonNode.Parse("[30, 31]");
            Gets("site.map", both);
            Status(2, "out");
            Stage.SelectRigSlot(2);
            StringAssert.Contains("square (30, 31)", Header[2]);
            Status(2, "bay");
            // The second rig is in the bay. The view stays, and the header goes by what was picked.
            Gets("site.map", Picked(2));
            Frame();
            Assert.AreEqual(("ROVER RIG · OWP-TV-02 · AHUNA FLANK, CERES", "Rig 2"), (Header[0], Header[1]));
            StringAssert.Contains("your time · in the bay", Header[2]);
            _coord.ExecutePlayerCommand("ui:leave_ground");
            Frame();
            StringAssert.DoesNotContain("RIG", Header[0], "the deck has its own words again");
        }

        /// <summary>A map that was asked for with this rig.</summary>
        private JsonNode Picked(int slot)
        {
            Stage.SelectRigSlot(slot);
            var frame = TacSimGroundFrames.Site("rest");
            frame["site"]["addressed"] = JsonNode.FromLong(slot);
            return frame;
        }

        [Test]
        public void TheCard_SaysWhatTheRigDoes()
        {
            TheNewGround();
            CollectionAssert.AreEqual(new[] { "Rig 1 at M165", "Charge 95%", "Hopper 0 of 12 t", "Posture unknown", "Room in the hold 86 t" }, RigCard.Words.Split('\n'));
            Assert.AreEqual("Rig 1 out, mining at M165", CardOf(TacSimGroundFrames.Site("run"))[0]);
            StringAssert.StartsWith("Rig 1 on plan 1, at M165", CardOf(TacSimGroundFrames.Site("plan"))[0]);
            Assert.AreEqual("Rig 1 at hole N241", CardOf(TacSimGroundFrames.Trial("ask"))[0]);
            Assert.AreEqual("Hopper 0.4 of 12 t", CardOf(RigWith(TacSimGroundFrames.Site("rest"), "hopper_kg", "400"))[2], "a load of 400 kg is not nothing");
            var away = TacSimGroundFrames.Site("rest");
            away.Rig()["cell"] = JsonNode.Parse("[110, 94]");
            Assert.AreEqual("Rig 1 at square (110, 94)", CardOf(away)[0]);
            // 20 m from the cell of a pocket is still on it.
            away.Rig()["cell"] = JsonNode.Parse("[17, 20]");
            Assert.AreEqual("Rig 1 at M165", CardOf(away)[0]);
            Gets("site.map", Picked(2));
            Frame();
            Assert.AreEqual("Rig 2 in the bay", RigCard.Words.Split('\n')[0]);
        }

        /// <summary>Each figure that is missing reads `unknown` over a track with gaps. No 0, no 100%, and not the 86 t that the older screen began with.</summary>
        [Test]
        public void WhatNobodyTold_IsUnknown()
        {
            TheNewGround();
            var frame = TacSimGroundFrames.Site("rest");
            foreach (string key in new[] { "charge_pct", "hopper_kg", "hopper_capacity_kg" }) frame.Rig()[key] = JsonNode.Null;
            frame["site"]["hold"] = JsonNode.Null;
            var says = CardOf(frame);
            CollectionAssert.AreEqual(new[] { "Charge unknown", "Hopper unknown", "Posture unknown", "Room in the hold unknown" }, says.Skip(1));
            var card = NewGround.Into(TacSimGroundPlace.RigCard);
            int Shown(string name) => card.GetComponentsInChildren<RectTransform>().Count(one => one.name == name);
            Assert.AreEqual((0, 0, 2), (Shown(TacSimKitGauge.TrackName), Shown(TacSimKitGauge.FillName), Shown(TacSimRigCard.GapsName)));
            CardOf(TacSimGroundFrames.Site("rest"));
            Assert.AreEqual((2, 1, 0), (Shown(TacSimKitGauge.TrackName), Shown(TacSimKitGauge.FillName), Shown(TacSimRigCard.GapsName)), "an empty hopper that was told has a track");
        }

        [Test]
        public void Trouble_HasASignAndWords()
        {
            TheNewGround();
            var frame = RigWith(TacSimGroundFrames.Site("rest"), "charge_pct", "25");
            Assert.AreEqual("! Charge is low.", CardOf(frame).Last());
            Assert.AreEqual("Charge 25%", CardOf(frame)[1]);
            Assert.AreEqual("Room in the hold 86 t", CardOf(RigWith(frame, "charge_pct", "26")).Last(), "26 is not low");
            Status(1, "parked");
            Frame();
            StringAssert.EndsWith("! Parked: it cannot come in by itself.", RigCard.Words);
        }

        private void PosturesAre(string posture)
        {
            _server.Frames["port.operations"]["rigs"] = ClaimsFeed.RigsAt(("OWP-TV-01", "ground"));
            _server.Frames["port.operations"]["rigs"]["rows"][0]["posture"] = JsonNode.FromString(posture);
        }

        [Test]
        public void ThePosture_IsPickedWithOnePress()
        {
            TheNewGround();
            StringAssert.Contains("Posture unknown", RigCard.Words);
            RigCard.PressPosture();
            Assert.AreEqual("IN AN OPEN FIELD, WITH NOBODY AT THE CONTROLS\nreturn | it goes home\nguard | it stays and defends; unarmed, it only stays\nhold | it stays", RigCard.Shown, "none is checked while nobody knows it");
            RigCard.PressPosture();
            Assert.AreEqual(string.Empty, RigCard.Shown);

            PosturesAre("return");
            _coord.Hud.Overlays.AskForRigsAgain();
            Follow();
            Frame();
            StringAssert.Contains("Posture return", RigCard.Words);
            RigCard.PressPosture();
            StringAssert.Contains("✓ return", RigCard.Shown);
            RigCard.PickForTests("return");
            CollectionAssert.IsEmpty(_sent, "it has that one already");

            RigCard.PickForTests("hold");
            CollectionAssert.AreEqual(new[] { "+tv/1 posture hold" }, _sent);
            Frame();
            StringAssert.Contains("Posture Sent", RigCard.Words);
            RigCard.PickForTests("guard");
            Assert.AreEqual(1, _sent.Count, "one at a time");
            // The first answer can be from before the order.
            Follow();
            Frame();
            StringAssert.Contains("Posture Sent", RigCard.Words);
            PosturesAre("hold");
            _coord.Hud.Overlays.AskForRigsAgain();
            Follow();
            Frame();
            StringAssert.Contains("Posture hold", RigCard.Words);
            RigCard.PickForTests("guard");
            CollectionAssert.AreEqual(new[] { "+tv/1 posture hold", "+tv/1 posture guard" }, _sent);
        }
    }
}
#endif
