using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWorldAffairsTests
    {
        [Test]
        public void WorldAffairsParser_ReadsTheIsidisOperation()
        {
            var state = new TacSimWorldAffairsState();

            Assert.AreEqual(0.71f, TacSimWorldAffairsState.NormalizeStandingRatio(42), 0.005f);

            // Live Isidis operation
            Assert.IsTrue(state.IngestOutput(
                "The Isidis operation (operation 7): Marshal Vane, for the Republic, against Ceres Freeport, for the Freeport, defending.\n" +
                "  The stake: If the Republic wins, it administers the Isidis Concession.\n" +
                "  Declared 2142-06-01 IC. The window is open: it closes 2142-06-15 IC (in about 14 real hours).\n" +
                "  How it is decided: the Freeport holds if Occator's tank farm at Isidis stands at 400 t of propellant when the window closes. It holds 260 t now.\n" +
                "Clocks:\n" +
                "  Concession Review (the Republic): 6 of 6, filled.\n" +
                "  Hold the Concession (the Freeport): 3 of 6.\n" +
                "Work for it:\n" +
                "  Haul 81 for the Freeport: carry 40 t of propellant from Ceres Freeport to Isidis Concession; pays 600.00cr. Take it at Ceres Freeport: +haul/accept 81\n" +
                "  Escort 82 for the Freeport: guard the hauler of haul 81; pays 450.00cr. Take it at Ceres Freeport: +escort/accept 82 with=<hull>\n" +
                "Isidis now: the Freeport administers the Concession (since 2142-05-01 IC), and cargo sold at Isidis pays no import duty."));

            Assert.IsTrue(state.Snapshot.Operation.IsActive);
            Assert.AreEqual("7", state.Snapshot.Operation.OperationId);
            Assert.AreEqual(260, state.Snapshot.Operation.TankFarmCurrentT);
            Assert.AreEqual(400, state.Snapshot.Operation.TankFarmThresholdT);
            Assert.AreEqual(2, state.Snapshot.Operation.Clocks.Count);
            Assert.AreEqual(2, state.Snapshot.Operation.OpenWork.Count);
            Assert.AreEqual("+haul/accept 81", TacSimWorldAffairsState.BuildOperationAcceptCommand(state.Snapshot.Operation.OpenWork[0], "#91"));
            Assert.AreEqual("+escort/accept 82 with=#91", TacSimWorldAffairsState.BuildOperationAcceptCommand(state.Snapshot.Operation.OpenWork[1], "#91"));
        }

        [Test]
        public void WorldAffairs_SilencesOnlyTheOperation()
        {
            // The window asks a feed for these, so a player who types one gets the whole answer in the log.
            foreach (string typed in new[] { "+factions", "+faction Ceres Freeport", "+standing", "+territory" })
                Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery(typed), typed);
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+clocks"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+operation"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+chronicle"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+chronicle/archive 1"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+faction/stance freeport=republic/hostile"));
        }

        [Test]
        public void SceneAndIntelModal_TheOperationsWork_IsTakenOnTheSecondPress()
        {
            var rootGo = new GameObject("WaveOWorldAffairsModalRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                Assert.IsNotNull(hud.SceneIntelModal);

                var sent = new List<string>();
                hud.SceneIntelModal.OnCommandRequested += c => sent.Add(c);
                hud.SceneIntelModal.SetActiveHullId("#91");

                // The operation is still read from what `+operation` prints. The chronicle waits for a press.
                hud.SceneIntelModal.SetOpen(true);
                hud.SceneIntelModal.SelectTab(SceneIntelTab.TerritoryChronicle);
                CollectionAssert.AreEqual(new[] { "+operation" }, sent);

                hud.SceneIntelModal.IngestServerOutput(
                    "The Isidis operation (operation 7): Marshal Vane, for the Republic, against Ceres Freeport, for the Freeport, defending.\n" +
                    "  How it is decided: the Freeport holds if Occator's tank farm at Isidis stands at 400 t of propellant when the window closes. It holds 260 t now.\n" +
                    "Work for it:\n" +
                    "  Haul 81 for the Freeport: carry 40 t of propellant from Ceres Freeport to Isidis Concession; pays 600.00cr. Take it at Ceres Freeport: +haul/accept 81\n" +
                    "  Escort 82 for the Freeport: guard the hauler of haul 81; pays 450.00cr. Take it at Ceres Freeport: +escort/accept 82 with=<hull>");

                Assert.AreEqual(2, hud.SceneIntelModal.VisibleOpWorkButtonCount);
                StringAssert.Contains("LIVE OPERATION #7", hud.SceneIntelModal.OperationSummarySnapshot);

                sent.Clear();
                Assert.IsTrue(hud.SceneIntelModal.ClickOpWorkButtonForTests(0));
                Assert.IsTrue(hud.SceneIntelModal.ClickOpWorkButtonForTests(1));
                Assert.IsTrue(hud.SceneIntelModal.ClickOpWorkButtonForTests(1));
                Assert.IsTrue(hud.SceneIntelModal.ClickOpWorkButtonForTests(0));
                Assert.IsTrue(hud.SceneIntelModal.ClickOpWorkButtonForTests(0));
                // B-129: each job shows its preview first, and the press of one drops the wait of the other.
                CollectionAssert.AreEqual(new[] { "+haul/accept 81", "+escort/accept 82 with=#91", "+escort/accept 82 with=#91 go", "+haul/accept 81", "+haul/accept 81 go" }, sent);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }
    }
}
