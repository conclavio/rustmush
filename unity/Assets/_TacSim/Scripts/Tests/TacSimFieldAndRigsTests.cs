using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimFieldAndRigsTests
    {
        [Test]
        public void ParsesFieldRoeFriendlyFireAndTvRigSlots()
        {
            var state = new TacSimFieldAndRigsState();
            Assert.IsTrue(state.IngestOutput(
                "Field 7 is open on Freeport Commons. Your party is A; 3 parties are on the ground.\n" +
                "Your party now marks party B Hostile.\n" +
                "Party C was a friend of yours: +field/void cancels the standing your party's fire on it cost, until your next command or ten IC minutes."));

            Assert.IsTrue(state.Snapshot.InField);
            Assert.AreEqual("7", state.Snapshot.FieldOrdinal);
            Assert.AreEqual("Freeport Commons", state.Snapshot.FieldSite);
            Assert.AreEqual("A", state.Snapshot.MyPartyLetter);
            Assert.AreEqual(3, state.Snapshot.PartiesCount);
            Assert.AreEqual(1, state.Snapshot.PartyMarks.Count);
            Assert.AreEqual("Hostile", state.Snapshot.PartyMarks[0].Mark);
            Assert.IsTrue(state.Snapshot.FriendlyFireVoidPending);

            Assert.IsTrue(state.IngestOutput("Voided as friendly fire: 2 standing change(s) your party's fire caused."));
            Assert.IsFalse(state.Snapshot.FriendlyFireVoidPending);

            Assert.IsTrue(state.IngestOutput(
                "Rig 1: OCC-44, in the bay; charge 94 %; leased from Occator for 120 IC days more; hopper empty.\n" +
                "Rig 2: empty. Occator leases rigs at the Vehicle Desk in Ceres Freeport.\n" +
                "Occator leases you OCC-88 into the Phoenix's bay as rig 2: 2500.00cr now for 168 IC days, and 15000.00cr held on your account as a deposit. To sign it, type: +tv/lease escort go\n" +
                "You will not hear other rigs' soundings."));

            Assert.AreEqual(2, state.Snapshot.Rigs.Count);
            Assert.AreEqual("OCC-44", state.Snapshot.Rigs[0].Mark);
            Assert.AreEqual(94, state.Snapshot.Rigs[0].ChargePct);
            Assert.IsTrue(state.Snapshot.Rigs[1].IsEmpty);
            Assert.AreEqual("+tv/lease escort go", state.Snapshot.PendingLeasePreviewCmd);
            Assert.IsTrue(state.Snapshot.QuietSoundings);
        }

        [Test]
        public void BuildsSafeCommandsAndRespectsSilentQueryAllowlist()
        {
            Assert.AreEqual("+field/mark ne close=hostile", TacSimFieldAndRigsState.BuildFieldMarkContactCommand("NE", "close"));
            Assert.AreEqual("+field/fire sw", TacSimFieldAndRigsState.BuildFieldFireContactCommand("sw", null));
            Assert.AreEqual("+field/mark B=hostile", TacSimFieldAndRigsState.BuildFieldMarkPartyCommand("b", "hostile"));
            Assert.AreEqual("+field/void", TacSimFieldAndRigsState.BuildFieldVoidCommand());
            Assert.AreEqual("+tv/lease escort", TacSimFieldAndRigsState.BuildTvLeaseCommand(escort: true, confirm: false));
            Assert.AreEqual("+tv/lease escort go", TacSimFieldAndRigsState.BuildTvLeaseCommand(escort: true, confirm: true));
            Assert.AreEqual("+tv/1 board", TacSimFieldAndRigsState.BuildTvBoardCommand(1, board: true));
            Assert.AreEqual("+tv/1 leave", TacSimFieldAndRigsState.BuildTvBoardCommand(1, board: false));
            Assert.AreEqual("+tv/2 posture guard", TacSimFieldAndRigsState.BuildTvPostureCommand(2, "guard"));
            Assert.AreEqual("+tv/1 lease return go", TacSimFieldAndRigsState.BuildTvReturnCommand(1, confirm: true));
            Assert.AreEqual("+tv/1 plan clear", TacSimFieldAndRigsState.BuildTvPlanClearCommand(1));
            Assert.AreEqual("+tv/quiet on", TacSimFieldAndRigsState.BuildTvQuietCommand(true));
            Assert.IsNull(TacSimFieldAndRigsState.BuildFieldMarkPartyCommand("BB", "hostile"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+field"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+field/fire ne"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+field/void"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+tv"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+tv/lease escort"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+tv/1 board"));
        }

        [Test]
        public void SceneIntelModalTab6WiresFieldAndRigBay()
        {
            var host = new GameObject("WaveVModalHost");
            try
            {
                var modal = host.AddComponent<TacSimSceneAndIntelModal>();
                var sent = new List<string>();
                modal.OnCommandRequested += cmd => sent.Add(cmd);
                modal.BuildUi(host.transform, null);
                modal.SetOpen(true);
                modal.SelectTab(SceneIntelTab.FieldRigs);

                modal.IngestServerOutput(
                    "Field 7 is open on Freeport Commons. Your party is A; 2 parties are on the ground.\n" +
                    "Rig 1: OCC-44, in the bay; charge 88 %; leased from Occator for 100 IC days more; hopper empty.",
                    null);

                Assert.IsTrue(modal.FieldSummarySnapshot.Contains("Freeport Commons"));
                Assert.IsTrue(modal.RigsSummarySnapshot.Contains("OCC-44"));

                sent.Clear();
                Assert.IsTrue(modal.TriggerFieldVoidForTests());
                Assert.AreEqual("+field/void", sent[0]);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
