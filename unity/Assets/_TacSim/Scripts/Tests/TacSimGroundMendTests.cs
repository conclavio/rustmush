#if !UNITY_5_3_OR_NEWER
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using TMPro;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The ground: an order is of one rig alone, a core has the ore that the slot names, no wait is promised that does not come, and names keep clear of the cards.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        // ---- The ore of a core -------------------------------------------------------------------------------

        /// <summary>The server refuses the ore of the open tab where the reading of the pocket does not have it, so the slot, the diamond and the order go by the pocket.</summary>
        [Test]
        public void ACoreAtTheTrialSite_IsOfAnOreThatThePocketHas()
        {
            JsonNode Read(string ores) => Asks(rig => (rig["ask"], rig["ores"]) = (JsonNode.Null, JsonNode.Parse(ores)));
            OnTheTrialSite();
            Stage.SetOreFamilyFilter("metals");
            Maps2(Read(@"[""carbon""]"));
            Assert.AreEqual(("3 Core carbon ore | 30 s", "+tv/1 mine carbon go"), (Slots[2], NewGround.Mine.Command));
            Maps2(Read(@"[""carbon"", ""volatiles""]"));
            Assert.AreEqual(("Pick an ore.", "Core"), (NewGround.Mine.Reason, NewGround.Mine.Label));
            Maps2(Read(@"[""metals"", ""carbon""]"));
            Assert.AreEqual(("Core metal ore", "+tv/1 mine metals go"), (NewGround.Mine.Label, NewGround.Mine.Command), "the open tab, which the pocket has");
            Maps2(Read("null"));
            Assert.AreEqual(("Core metal ore", "+tv/1 mine metals go"), (NewGround.Mine.Label, NewGround.Mine.Command), "nobody has read it: the open tab");
        }

        // ---- One rig after the other -------------------------------------------------------------------------

        [Test]
        public void AnOrderOfOneRig_HoldsNoOtherRig_AndIsFreedByItsOwnStatus()
        {
            TheNewGround();
            Asks();
            NewGround.Acts.Press(NewGround.Scan);
            PickRigTwo();
            Frame();
            Assert.IsFalse(NewGround.Acts.IsOut(NewGround.Scan));
            StringAssert.DoesNotContain("Sent", NewGround.PartOf(TacSimGroundPlace.Slots).Words);
            NewGround.Press(1);
            CollectionAssert.AreEqual(new[] { "+tv/1 scan go", "+tv/2 scan go" }, _sent, "at once");
            Assert.IsTrue(NewGround.Acts.IsOut(NewGround.Scan));
            // The other rig reports, and this one still waits.
            Status(1, "out");
            Frame();
            Assert.IsTrue(NewGround.Acts.IsOut(NewGround.Scan));
            Stage.SelectRigSlot(1);
            Assert.IsFalse(NewGround.Acts.IsOut(NewGround.Scan), "its own status freed it while it was not picked");
            Status(2, "bay");
            Stage.SelectRigSlot(2);
            Assert.IsFalse(NewGround.Acts.IsOut(NewGround.Scan));
        }

        [Test]
        public void ThePostureOfOneRig_HoldsNoOtherRig()
        {
            TheNewGround();
            Asks();
            RigCard.PickForTests("guard");
            StringAssert.Contains("Posture guard", Posture(1));
            PickRigTwo();
            Frame();
            StringAssert.DoesNotContain("Posture Sent", RigCard.Words);
            RigCard.PickForTests("hold");
            CollectionAssert.AreEqual(new[] { "+tv/1 posture guard", "+tv/2 posture hold" }, _sent);
            Frame();
            StringAssert.Contains("Posture Sent", RigCard.Words);
            // A status does not have it, so the card still waits for the list of the rigs.
            Status(2, "bay");
            Frame();
            StringAssert.Contains("Posture Sent", RigCard.Words);

            string Posture(int slot) => $"Posture {_sent.Last(line => line.StartsWith($"+tv/{slot} posture ")).Split(' ')[2]}";
        }

        /// <summary>The player can have picked another rig before the answer comes.</summary>
        [Test]
        public void ARefusalOfTheRigBefore_FreesItsAct()
        {
            TheNewGround();
            Asks();
            NewGround.Acts.Press(NewGround.Scan);
            PickRigTwo();
            _server.Deliver("sys", @"[{ ""text"": ""Rig 1 is busy."", ""tag"": ""error"" }]");
            _server.Client.PumpMainThread();
            Frame();
            StringAssert.DoesNotContain("is busy", NewGround.Words, "nothing of it is about rig 2");
            Stage.SelectRigSlot(1);
            Assert.IsFalse(NewGround.Acts.IsOut(NewGround.Scan));
        }

        // ---- The way home ------------------------------------------------------------------------------------

        /// <summary>In an open field the server sends no rig home by itself, so nothing says that it does. The newest map can be older than the field.</summary>
        [Test]
        public void InAnOpenField_NoReturnIsPromised()
        {
            foreach (bool isTold in new[] { true, false })
            {
                TheFoot(TacSimGroundFrames.Site("rest"));
                if (!isTold) Maps2(OldServer());
                StringAssert.Contains("comes home by itself", NewGround.Words);
                Trade.Rigs.ReadField(JsonNode.Parse(@"{ ""rows"": [{ ""ordinal"": 1, ""port_name"": ""Ahuna Flank"" }] }"), JsonNode.Parse(@"{ ""aboard_docked_port_name"": ""Ahuna Flank"" }"));
                NewGround.Touch();
                Frame();
                StringAssert.DoesNotContain("comes home by itself", NewGround.Words);
                StringAssert.Contains("Field 1 is being fought", NewGround.Words);
            }

            static JsonNode OldServer()
            {
                var frame = TacSimGroundFrames.Site("rest");
                frame.Rig().AsObject().Remove("home_ic");
                return frame;
            }
        }

        /// <summary>After somebody else has drilled there, the server still sends the question and takes no answer. Then the rig waits for nothing.</summary>
        [Test]
        public void WithNothingToAnswer_NoCardWaitsForAnAnswer()
        {
            OnTheTrialSite();
            StringAssert.Contains("It waits for your answer until", StateCard.Words);
            StringAssert.Contains("It waits until", DrillCard.Words);
            Maps2(Asks(rig => (rig["ask"]["yes"], rig["ask"]["question"]) = (JsonNode.Null, Text("Someone else has drilled here since."))));
            foreach (string card in new[] { StateCard.Words, DrillCard.Words })
            {
                StringAssert.DoesNotContain("It waits", card);
                StringAssert.Contains("With no order the rig comes home by itself in 27 h ", card);
            }
            Assert.IsFalse(TacSimGroundWords.Chip(NewGround.RigNow(1)).Words.StartsWith("asks"), "nor does the chip ask");
            // With a full hopper the question is open, and the order comes once it has room.
            Maps2(Asks(rig => (rig["ask"]["yes"], rig["ask"]["full"]) = (JsonNode.Null, Text("The hopper is full."))));
            StringAssert.Contains("It waits for your answer until", StateCard.Words);
        }

        // ---- Names in the view -------------------------------------------------------------------------------

        private TextMeshPro NameInView(string begins) => Stage.GetComponentsInChildren<TextMeshPro>(true).Single(text => text.text.StartsWith(begins));

        /// <summary>The cards let the scene shine through. A name that the camera has behind one is left out until the way is clear, and so is one on another name.</summary>
        [Test]
        public void ANameInTheView_IsLeftOut_BehindACardAndOnAnotherName()
        {
            TheNewGround();
            var there = new Dictionary<string, Vector2> { ["M165"] = new Vector2(0f, 150f), ["M167"] = new Vector2(500f, 150f) };
            Stage.PlaceOfNameForTests = name => there.TryGetValue(name.Split(' ')[0], out var at) ? new Rect(at.x - 40f, at.y - 8f, 80f, 16f) : new Rect(-5_000f, 0f, 1f, 1f);
            void Look()
            {
                _coord.Hud.Room.Arrange(new Vector2(1600f, 900f), false);
                Frame();
            }
            Look();
            Assert.AreEqual((true, false), (NameInView("M165").enabled, NameInView("M167").enabled), "the right column is over the second one");
            there["M167"] = new Vector2(0f, 154f);
            Look();
            Assert.AreEqual(1, new[] { "M165", "M167" }.Count(name => NameInView(name).enabled), "one of the two that lie on each other");
            there["M167"] = new Vector2(0f, 250f);
            Look();
            Assert.IsTrue(NameInView("M165").enabled && NameInView("M167").enabled);
            there["M167"] = new Vector2(-600f, 250f);
            Look();
            Assert.IsFalse(NameInView("M167").enabled, "the card of the rig and the map are over it");
            _coord.ExecutePlayerCommand("ui:leave_ground");
        }

        /// <summary>A line of news over the ground stands under the bar of the panels, over the names and beside every card.</summary>
        [Test]
        public void ALineOverTheGround_StandsOverTheNames()
        {
            TheNewGround();
            var (room, callouts, screen) = (_coord.Hud.Room, _coord.Hud.FloatingCallouts, new Vector2(1600f, 900f));
            callouts.ResetSessionState();
            callouts.ShowCallout("BEFORE", Color.white, 60f);
            room.IsOnGround = true;
            room.Arrange(screen, false);
            callouts.ShowCallout("AFTER", Color.white, 60f);
            callouts.StepAnimation(5f);
            var lines = new List<Rect>();
            callouts.AddLines(lines);
            Assert.AreEqual(2, lines.Count);
            CollectionAssert.AreEqual(new[] { 356f, 316f }, lines.Select(line => line.center.y).OrderByDescending(y => y), "94 and 134 down from the top");
            Assert.IsTrue(lines.All(line => line.center.x == 20f), "between the two columns");
            foreach (string box in GroundBoxes)
                Assert.IsFalse(lines.Any(line => room.Place(room.Named(box), screen).Overlaps(new Rect(line.x + 800f, line.y + 450f, line.width, line.height))), box);
        }

        // ---- The legend --------------------------------------------------------------------------------------

        /// <summary>A crater has the tone of other ground, so they have one swatch.</summary>
        [Test]
        public void NoTwoSwatchesOfTheLegend_HaveOneTone()
        {
            TheNewGround();
            foreach (var (glyphs, words) in new[] { ("O", "ice crater"), ("_", "ice other"), ("O_", "ice other, crater") })
            {
                var frame = TacSimGroundFrames.Site("rest");
                int each = frame.Int("width") / glyphs.Length;
                string row = $"[{string.Join(",", glyphs.Select(glyph => $@"[""{glyph}"",{each}]"))}]";
                frame["rows"] = JsonNode.Parse($"[{string.Join(",", Enumerable.Repeat(row, frame.Int("height")))}]");
                Maps2(frame);
                StringAssert.Contains($"loose rock {words}", MapCard.Words);
                Assert.AreEqual(4, NewGround.Into(TacSimGroundPlace.Map).GetComponentsInChildren<UnityEngine.UI.Image>().Count(image => image.name == TacSimGroundMapCard.SwatchName), glyphs);
            }
        }
    }
}
#endif
