using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimTravelSeatsOrdersTests
    {
        [Test]
        public void ParsesRoutesStatusStakeoutAndIntercept()
        {
            var state = new TacSimTravelSeatsOrdersState();
            Assert.IsTrue(state.IngestOutput(
                "From here you can travel to:\n" +
                "  Stickney Depot           by foot     via the North Ridge Road       about 2 minutes\n" +
                "  Occator Rim              by rover    via the Crater Freightway      about 45 seconds  (leaves from West Airlock)\n" +
                "+travel <place>[/<mode>] sets out; +travel/status on the way."));

            Assert.AreEqual(2, state.Snapshot.Routes.Count);
            Assert.AreEqual("Stickney Depot", state.Snapshot.Routes[0].Place);
            Assert.AreEqual("foot", state.Snapshot.Routes[0].Mode);
            Assert.AreEqual("North Ridge Road", state.Snapshot.Routes[0].Way);
            Assert.AreEqual("about 2 minutes", state.Snapshot.Routes[0].Eta);
            Assert.AreEqual("West Airlock", state.Snapshot.Routes[1].LeavesFrom);

            Assert.IsTrue(state.IngestOutput(
                "You are aboard the Phoenix, under way: leg 1 of 2, bound for Stickney; it arrives in 3.4 IC days (about 4 minutes)."));
            Assert.IsTrue(state.Snapshot.IsTraveling);
            Assert.IsTrue(state.Snapshot.IsAboardCarrier);

            Assert.IsTrue(state.IngestOutput(
                "Checkpoints you could watch from here:\n" +
                "  Gate Seven               on the North Ridge Road\n" +
                "+stakeout <checkpoint> goes and watches it."));
            Assert.AreEqual(1, state.Snapshot.Checkpoints.Count);
            Assert.AreEqual("Gate Seven", state.Snapshot.Checkpoints[0].Name);

            Assert.IsTrue(state.IngestOutput(
                "You settle in at Gate Seven. Anything that comes along the North Ridge Road stops in front of you; +stakeout/end gives it up."));
            Assert.AreEqual("Gate Seven", state.Snapshot.ActiveWatchCheckpoint);

            Assert.IsTrue(state.IngestOutput(
                "You wait for the Red Courier: if it comes this way, you stop it."));
            Assert.AreEqual("Red Courier", state.Snapshot.PendingInterceptTarget);
            Assert.IsTrue(state.IngestOutput("You stop waiting for the Red Courier."));
            Assert.AreEqual(string.Empty, state.Snapshot.PendingInterceptTarget);
        }

        [Test]
        public void ParsesProxySeatsAndCommandEnvelopes()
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

            state.PrepareFreshOrdersQuery();
            Assert.IsTrue(state.IngestOutput(
                "-> #10 rev 1 Transmitted age 12s from Cmdr Vance  \"Hold station\"\n" +
                "<- #11 rev 2 Delivered hops 1/6 age 4s from Fleet Ops  \"Burn to Stickney\"\n" +
                "Standing order: revision 2 — \"Burn to Stickney\"  (from Fleet Ops)"));
            Assert.AreEqual(2, state.Snapshot.Envelopes.Count);
            Assert.IsFalse(state.Snapshot.Envelopes[0].CanAcknowledge);
            Assert.IsTrue(state.Snapshot.Envelopes[1].CanAcknowledge);
            Assert.AreEqual("1/6", state.Snapshot.Envelopes[1].Hops);
            Assert.AreEqual(1, state.Snapshot.StandingOrders.Count);
            Assert.AreEqual("Fleet Ops", state.Snapshot.StandingOrders[0].Source);
        }

        [Test]
        public void CommandBuildersAndSilentQueryRulesAreSafe()
        {
            Assert.AreEqual("+travel Stickney Depot/foot", TacSimTravelSeatsOrdersState.BuildTravelDepartCommand("Stickney Depot", "foot"));
            Assert.AreEqual("+stakeout Gate Seven", TacSimTravelSeatsOrdersState.BuildStakeoutStartCommand("Gate Seven"));
            Assert.AreEqual("+intercept Red Courier", TacSimTravelSeatsOrdersState.BuildInterceptCommand("Red Courier"));
            Assert.AreEqual("+intercept/release Red Courier", TacSimTravelSeatsOrdersState.BuildInterceptReleaseCommand("Red Courier"));
            Assert.AreEqual("+seat/accept op12/seat4", TacSimTravelSeatsOrdersState.BuildSeatAcceptCommand("12", "4"));
            Assert.AreEqual("+seat/activate op12/seat4", TacSimTravelSeatsOrdersState.BuildSeatActivateCommand("op12", "seat4"));
            Assert.AreEqual("+seat/decline op12/seat4", TacSimTravelSeatsOrdersState.BuildSeatDeclineCommand("op12", "seat4"));
            Assert.AreEqual("+orders/ack #11", TacSimTravelSeatsOrdersState.BuildOrderAckCommand("11"));
            Assert.AreEqual("+order Phoenix=Hold orbit", TacSimTravelSeatsOrdersState.BuildOrderIssueCommand("Phoenix=", "Hold\norbit"));
            Assert.IsNull(TacSimTravelSeatsOrdersState.BuildSeatAcceptCommand("0", "seat4"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+travel"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+travel/status"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+travel Stickney"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+travel/cancel"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+stakeout"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+stakeout Gate Seven"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+seat/list"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+seat/accept op12/seat4"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+orders"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+orders/ack #11"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+order Phoenix=Go"));
        }

        [Test]
        public void SocialModalTravelAndOrdersTabsWireLiveButtons()
        {
            var host = new GameObject("WaveSModalHost");
            try
            {
                var modal = host.AddComponent<TacSimSocialAndMailModal>();
                var sent = new List<string>();
                modal.OnCommandRequested += cmd => sent.Add(cmd);
                modal.BuildModal(host.transform, null);
                modal.SetOpen(true, SocialModalTab.TravelWatch);

                modal.IngestMailReadOutput(
                    "From here you can travel to:\n" +
                    "  Stickney Depot           by foot     via the North Ridge Road       about 2 minutes\n" +
                    "Checkpoints you could watch from here:\n" +
                    "  Gate Seven               on the North Ridge Road\n" +
                    "Seats offered to you:\n" +
                    "  seat4 — operation op12, station `helm`\n" +
                    "<- #11 rev 2 Delivered hops 1/6 age 4s from Fleet Ops  \"Burn to Stickney\"",
                    null);

                Assert.AreEqual(1, modal.VisibleRouteRowCount);
                Assert.AreEqual(1, modal.VisibleCheckpointRowCount);
                Assert.AreEqual(1, modal.VisibleSeatRowCount);
                Assert.AreEqual(1, modal.VisibleEnvelopeRowCount);

                sent.Clear();
                Assert.IsTrue(modal.ClickRouteDepartForTests(0));
                Assert.IsTrue(modal.ClickCheckpointWatchForTests(0));
                Assert.IsTrue(modal.ClickSeatPrimaryForTests(0));
                Assert.IsTrue(modal.ClickEnvelopeAckForTests(0));

                CollectionAssert.Contains(sent, "+travel Stickney Depot/foot");
                CollectionAssert.Contains(sent, "+stakeout Gate Seven");
                CollectionAssert.Contains(sent, "+seat/accept op12/seat4");
                CollectionAssert.Contains(sent, "+orders/ack #11");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
