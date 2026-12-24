using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimQuartersAndRelayTests
    {
        [Test]
        public void QuartersAndRelayParser_ParsesHomeAndEnforcesCommandHygiene()
        {
            var state = new TacSimQuartersAndRelayState();
            state.PrepareFreshHomeQuery();
            Assert.IsTrue(state.IngestOutput(
                "Tenancy #14 — Berth Suite 4B (property #3) · active\n" +
                "  tenants: Nadia, Mitya\n" +
                "  guests: Leila, Dov\n" +
                "  waiting for you: Rent due in 2 days.\n" +
                "Foundry Loft: you are a guest here."));

            Assert.AreEqual(2, state.Snapshot.Tenancies.Count);
            Assert.AreEqual("14", state.Snapshot.Tenancies[0].TenancyId);
            Assert.AreEqual(2, state.Snapshot.Tenancies[0].Guests.Count);
            Assert.AreEqual("Rent due in 2 days.", state.Snapshot.Tenancies[0].PendingNotice);
            Assert.IsTrue(state.Snapshot.Tenancies[1].IsGuestOnly);

            // Command validation & silent query classification
            Assert.AreEqual("+guest add Ilse home=#14", TacSimQuartersAndRelayState.BuildGuestAddCommand("Ilse", "14"));
            Assert.AreEqual(string.Empty, TacSimQuartersAndRelayState.BuildGuestAddCommand("Bad\n@shutdown", "14"));
            Assert.AreEqual("+focus #88/drill", TacSimEconomyParsers.FormatStationFocusCommand("Rig 1 (#88)", "drill"), "B-080");
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatStationFocusCommand("Rig 1", "drill"), "B-080: a name alone finds nothing from inside the unit");

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+home"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+guest"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+stations"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+focus"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+relay"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+relay/receipts"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+home/leave #14"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+guest add Ilse"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+focus Phoenix/helm"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+relay/buy 9"));
        }

        [Test]
        public void SocialModal_QuartersRelayTab_HydratesHomeAndArmsMoveOutConfirmation()
        {
            var rootGo = new GameObject("WaveQSocialQuartersRelayRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var sent = new List<string>();
                hud.SocialModal.OnCommandRequested += c => sent.Add(c);

                hud.SocialModal.SetOpen(true, SocialModalTab.QuartersRelay);
                CollectionAssert.AreEqual(new[] { "+home" }, sent, "the billets and the relay board are feeds, and the receipts wait for a press");

                hud.SocialModal.IngestMailReadOutput(
                    "Tenancy #14 — Berth Suite 4B (property #3) · active\n  tenants: Nadia\n  guests: Leila",
                    string.Empty);

                StringAssert.Contains("Berth Suite 4B", hud.SocialModal.HomeSummarySnapshot);

                // Move Out requires 2-step armed confirmation
                sent.Clear();
                hud.SocialModal.TriggerHomeLeaveClickForTests();
                Assert.AreEqual(0, sent.Count, "First Move Out click must only arm confirmation");
                hud.SocialModal.TriggerHomeLeaveClickForTests();
                CollectionAssert.Contains(sent, "+home/leave #14");
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }
    }
}
