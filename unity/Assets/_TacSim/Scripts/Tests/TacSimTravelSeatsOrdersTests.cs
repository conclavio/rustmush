using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimTravelSeatsOrdersTests
    {
        [Test]
        public void ParsesProxySeats()
        {
            var state = new TacSimTravelSeatsOrdersState();
            Assert.IsTrue(state.IngestOutput(
                "Seats offered to you:\n" +
                "  seat4 — operation op12, station `helm`\n" +
                "  seat7 — operation op12, station `sensors` (taken)"));
            Assert.AreEqual(2, state.Snapshot.Seats.Count);
            Assert.AreEqual("seat4", state.Snapshot.Seats[0].SeatId);
            Assert.AreEqual("op12", state.Snapshot.Seats[0].OperationId);
            Assert.AreEqual("helm", state.Snapshot.Seats[0].Station);
            Assert.IsFalse(state.Snapshot.Seats[0].IsTaken);
            Assert.IsTrue(state.Snapshot.Seats[1].IsTaken);

            Assert.IsTrue(state.IngestOutput(
                "You accept seat seat4 on operation op12. It is dormant: `+seat/activate op12/seat4` when you are ready to drive it."));
            Assert.IsTrue(state.Snapshot.Seats[0].IsAcceptedByMe);

            Assert.IsTrue(state.IngestOutput(
                "You take seat seat4: you now direct Elena Vance at `helm`. Your own character stays where it is and cannot act. (3 channel(s) granted.)"));
            Assert.AreEqual("seat4", state.Snapshot.ActiveSeatId);
            Assert.AreEqual("Elena Vance", state.Snapshot.ActiveSeatNpc);
            Assert.AreEqual("helm", state.Snapshot.ActiveSeatStation);
        }

        [Test]
        public void CommandBuildersAndSilentQueryRulesAreSafe()
        {
            Assert.AreEqual("+stakeout Gate Seven", TacSimTravelSeatsOrdersState.BuildStakeoutStartCommand("Gate\nSeven"));
            string longName = string.Join(" ", new string('a', 40), new string('b', 40));
            Assert.AreEqual("+stakeout " + longName, TacSimTravelSeatsOrdersState.BuildStakeoutStartCommand(longName), "the whole name, however long it is");
            Assert.AreEqual("+intercept Red Courier", TacSimTravelSeatsOrdersState.BuildInterceptCommand("Red Courier"));
            Assert.AreEqual("+intercept/release Red Courier", TacSimTravelSeatsOrdersState.BuildInterceptReleaseCommand("Red Courier"));
            Assert.AreEqual("+seat/accept op12/seat4", TacSimTravelSeatsOrdersState.BuildSeatAcceptCommand("12", "4"));
            Assert.AreEqual("+seat/activate op12/seat4", TacSimTravelSeatsOrdersState.BuildSeatActivateCommand("op12", "seat4"));
            Assert.AreEqual("+seat/decline op12/seat4", TacSimTravelSeatsOrdersState.BuildSeatDeclineCommand("op12", "seat4"));
            Assert.AreEqual("+orders/ack #11", TacSimTravelSeatsOrdersState.BuildOrderAckCommand("11"));
            Assert.AreEqual("+order Phoenix=Hold orbit", TacSimTravelSeatsOrdersState.BuildOrderIssueCommand("Phoenix=", "Hold\norbit"));
            Assert.IsNull(TacSimTravelSeatsOrdersState.BuildSeatAcceptCommand("0", "seat4"));

            // Their desk reads a feed or has no window, so who types one reads the answer in the log.
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+travel"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+travel/status"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+travel Stickney"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+travel/cancel"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+stakeout"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+stakeout Gate Seven"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+seat/list"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+seat/accept op12/seat4"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+orders"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+orders/ack #11"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+order Phoenix=Go"));
        }

        [Test]
        public void SocialModalSeatsTabWiresLiveButtons()
        {
            var host = new GameObject("WaveSModalHost");
            try
            {
                var modal = host.AddComponent<TacSimSocialAndMailModal>();
                var sent = new List<string>();
                modal.OnCommandRequested += cmd => sent.Add(cmd);
                modal.BuildModal(host.transform, null);
                modal.SetOpen(true, SocialModalTab.SeatsOrders);

                modal.IngestMailReadOutput(
                    "Seats offered to you:\n" +
                    "  seat4 — operation op12, station `helm`",
                    null);

                Assert.AreEqual(1, modal.VisibleSeatRowCount);

                sent.Clear();
                Assert.IsTrue(modal.ClickSeatPrimaryForTests(0));

                CollectionAssert.Contains(sent, "+seat/accept op12/seat4");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
