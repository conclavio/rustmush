using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimRelayFoundryAndMusterTests
    {
        [Test]
        public void ParsesRelayFoundryMobileFleetAndMuster()
        {
            var state = new TacSimRelayFoundryAndMusterState();
            Assert.IsTrue(state.IngestOutput(
                "Lunar relay foundry #410 at #88; org:12; vault v9. Recipe relay/pair/1 consumes one relay blank and two instrument boards.\n" +
                "Original blank stock issued: true; blanks received: 4; blanks issued: 6 / 8; fabrication receipts: 2 / 8.\n" +
                "Work order 0123456789abcdef, consumed lot lot-4, collected: false"));

            Assert.IsTrue(state.Snapshot.HasFoundryData);
            Assert.AreEqual("410", state.Snapshot.FacilityId);
            Assert.AreEqual(6, state.Snapshot.BlanksIssued);
            Assert.AreEqual(8, state.Snapshot.InstallableLimit);
            Assert.AreEqual(1, state.Snapshot.Receipts.Count);
            Assert.AreEqual("0123456789abcdef", state.Snapshot.Receipts[0].WorkOrderHex);
            Assert.IsFalse(state.Snapshot.Receipts[0].Collected);

            Assert.IsTrue(state.IngestOutput(
                "A Half Afloat: 5/8; hull #701; 4 of 6 treasury payments; Postmaster #33 consent true; refit false; launched false; mounted false. +relayfleet/fund; /consent yes; /refit wo#<16-hex>; /remove."));
            Assert.IsTrue(state.Snapshot.HasFleetData);
            Assert.AreEqual(5, state.Snapshot.FleetProgress);
            Assert.AreEqual("701", state.Snapshot.FleetHullId);
            Assert.AreEqual(4, state.Snapshot.TreasuryPayments);
            Assert.IsTrue(state.Snapshot.PostmasterConsent);
            Assert.IsFalse(state.Snapshot.RefitDone);

            Assert.IsTrue(state.IngestOutput(
                "Muster for operation op12 (roster locked):\n" +
                "  Phoenix `helm` — a player character\n" +
                "  Phoenix `sensors` — VACANT\n" +
                "1 vacancy(ies) — the operation stands."));
            Assert.IsTrue(state.Snapshot.HasMusterData);
            Assert.AreEqual("op12", state.Snapshot.MusterOperationId);
            Assert.IsTrue(state.Snapshot.RosterLocked);
            Assert.AreEqual(2, state.Snapshot.MusterSlots.Count);
            Assert.IsTrue(state.Snapshot.MusterSlots[1].IsVacant);
            Assert.AreEqual(1, state.Snapshot.Vacancies);
        }

        [Test]
        public void BuildsSafeCommandsAndRespectsSilentQueryRules()
        {
            Assert.AreEqual("+relaypair/stock", TacSimRelayFoundryAndMusterState.BuildRelayPairStockCommand());
            Assert.AreEqual("+relaypair/collect wo#0123456789abcdef", TacSimRelayFoundryAndMusterState.BuildRelayPairCollectCommand("wo#0123456789ABCDEF"));
            Assert.AreEqual("+relaypair/load #901", TacSimRelayFoundryAndMusterState.BuildRelayPairCargoCommand(true, "901"));
            Assert.AreEqual("+relaypair/unload #901", TacSimRelayFoundryAndMusterState.BuildRelayPairCargoCommand(false, "#901"));
            Assert.AreEqual("+relaypair/discover #901", TacSimRelayFoundryAndMusterState.BuildRelayPairDiscoverCommand("#901"));
            Assert.AreEqual("+relayfleet/fund", TacSimRelayFoundryAndMusterState.BuildRelayFleetFundCommand());
            Assert.AreEqual("+relayfleet/consent yes", TacSimRelayFoundryAndMusterState.BuildRelayFleetConsentCommand());
            Assert.AreEqual("+relayfleet/refit wo#0123456789abcdef", TacSimRelayFoundryAndMusterState.BuildRelayFleetRefitCommand("0123456789abcdef"));
            Assert.AreEqual("+relayfleet/remove", TacSimRelayFoundryAndMusterState.BuildRelayFleetRemoveCommand());
            Assert.AreEqual("+muster op12", TacSimRelayFoundryAndMusterState.BuildMusterCommand("12", lockRoster: false));
            Assert.AreEqual("+muster/lock op12", TacSimRelayFoundryAndMusterState.BuildMusterCommand("op12", lockRoster: true));
            Assert.IsNull(TacSimRelayFoundryAndMusterState.BuildRelayFleetRefitCommand("short"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+relaypair"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+relaypair/stock"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+relayfleet"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+relayfleet/fund"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+muster op12"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+muster/lock op12"));
        }

        [Test]
        public void SocialModalIntegratesFoundryFleetAndMuster()
        {
            var host = new GameObject("WaveUModalHost");
            try
            {
                var modal = host.AddComponent<TacSimSocialAndMailModal>();
                var sent = new List<string>();
                modal.OnCommandRequested += cmd => sent.Add(cmd);
                modal.BuildModal(host.transform, null);
                modal.SetOpen(true, SocialModalTab.QuartersRelay);

                modal.IngestMailReadOutput(
                    "Lunar relay foundry #410 at #88; org:12; vault v9. Recipe relay/pair/1.\n" +
                    "A Half Afloat: 5/8; hull #701; 4 of 6 treasury payments; Postmaster #33 consent true; refit false; launched false; mounted false.\n" +
                    "Muster for operation op12:\n" +
                    "  Phoenix `helm` — a player character\n" +
                    "0 vacancy(ies) — the operation stands.",
                    null);

                Assert.IsTrue(modal.RelayBoardSnapshot.Contains("A Half Afloat"));
                Assert.IsTrue(modal.MusterSnapshot.Contains("op12"));

                sent.Clear();
                Assert.IsTrue(modal.CheckMusterForTests("op12"));
                Assert.AreEqual("+muster op12", sent[0]);

                // B-028: the one-time stock issue is named for what it does, and asks before it sends.
                sent.Clear();
                var issue = modal.RelayStockIssueButtonForTests;
                Assert.AreEqual("ISSUE STOCK", issue.GetComponentInChildren<UnityEngine.UI.Text>().text);
                issue.onClick.Invoke();
                Assert.AreEqual(0, sent.Count, "The first click only arms the confirm.");
                issue.onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "+relaypair/stock", "+relaypair" }, sent);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
