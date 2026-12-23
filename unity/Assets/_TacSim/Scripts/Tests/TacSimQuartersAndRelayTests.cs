using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimQuartersAndRelayTests
    {
        [Test]
        public void QuartersAndRelayParser_ParsesHomeBilletsRelayAndEnforcesCommandHygiene()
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

            Assert.IsTrue(state.IngestOutput(
                "Your billets:\n" +
                "  Phoenix (#77) — `helm` (pilot) [FOCUSED]\n" +
                "  Rig 1 (#88) — `drill` (operator)\n" +
                "  Escort 2 — `gunnery` (seat: you are directing Mitya) [FOCUSED]"));
            Assert.AreEqual(3, state.Snapshot.Billets.Count);
            Assert.IsTrue(state.Snapshot.Billets[0].IsFocused);
            Assert.IsFalse(state.Snapshot.Billets[1].IsFocused);
            Assert.IsTrue(state.Snapshot.Billets[2].IsProxySeat);

            state.PrepareFreshRelayReceiptsQuery();
            Assert.IsTrue(state.IngestOutput(
                "Relay board v2: explicit operator grants are noncommercial courtesy.\n" +
                "Retail tariff v3: Standard 25 / Priority 90 minor credits per 128-byte unit. +relay/outbox; +relay/quote\n" +
                "Online; your class standard; service Served; ceres-stickney rev 4 window 00:00-24:00\n" +
                "ceres-stickney Mail standard: queued 120, transmitted 125, arrived 185; 2 units."));

            Assert.AreEqual(1, state.Snapshot.RelayLinks.Count);
            Assert.AreEqual("Served", state.Snapshot.RelayLinks[0].ServiceState);
            StringAssert.DoesNotContain("+relay/outbox", state.Snapshot.RelayTariffLine);
            Assert.AreEqual(1, state.Snapshot.RelayReceipts.Count);

            // Command validation & silent query classification
            Assert.AreEqual("+guest add Ilse home=#14", TacSimQuartersAndRelayState.BuildGuestAddCommand("Ilse", "14"));
            Assert.AreEqual(string.Empty, TacSimQuartersAndRelayState.BuildGuestAddCommand("Bad\n@shutdown", "14"));
            Assert.AreEqual("+focus #88/drill", TacSimEconomyParsers.FormatStationFocusCommand(state.Snapshot.Billets[1].UnitName, "drill"), "B-080");
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatStationFocusCommand("Rig 1", "drill"), "B-080: a name alone finds nothing from inside the unit");
            Assert.AreEqual("+focus/release", TacSimQuartersAndRelayState.BuildReleaseFocusCommand(false));
            Assert.AreEqual("+seat/leave", TacSimQuartersAndRelayState.BuildReleaseFocusCommand(true));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+home"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+guest"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+stations"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+focus"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+relay"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+relay/receipts"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+home/leave #14"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+guest add Ilse"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+focus Phoenix/helm"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+relay/buy 9"));
        }

        [Test]
        public void SocialModal_QuartersRelayTab_HydratesHomeBilletsRelayAndArmsMoveOutConfirmation()
        {
            var rootGo = new GameObject("WaveQSocialQuartersRelayRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var sent = new List<string>();
                hud.SocialModal.OnCommandRequested += c => sent.Add(c);

                hud.SocialModal.SetOpen(true, SocialModalTab.QuartersRelay);
                CollectionAssert.Contains(sent, "+home");
                CollectionAssert.Contains(sent, "+stations");
                CollectionAssert.Contains(sent, "+relay");
                CollectionAssert.Contains(sent, "+relay/receipts");

                hud.SocialModal.IngestMailReadOutput(
                    "Tenancy #14 — Berth Suite 4B (property #3) · active\n  tenants: Nadia\n  guests: Leila\n" +
                    "Your billets:\n  Phoenix (#77) — `helm` (pilot) [FOCUSED]\n  Rig 1 (#88) — `drill` (operator)\n" +
                    "Relay board v2: explicit operator grants.\nOnline; your class standard; service Served; ceres-stickney rev 4",
                    string.Empty);

                StringAssert.Contains("Berth Suite 4B", hud.SocialModal.HomeSummarySnapshot);
                Assert.AreEqual(2, hud.SocialModal.VisibleBilletRowCount);
                StringAssert.Contains("SERVED", hud.SocialModal.RelayBoardSnapshot);

                // Click focus on unfocused billet & release on focused billet
                sent.Clear();
                Assert.IsTrue(hud.SocialModal.ClickBilletActionForTests(0));
                Assert.IsTrue(hud.SocialModal.ClickBilletActionForTests(1));
                CollectionAssert.Contains(sent, "+focus/release");
                CollectionAssert.Contains(sent, "+focus #88/drill");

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
