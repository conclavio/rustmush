using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveODFreightEscortAndScheduleTests
    {
        [Test]
        public void Parsers_FormatDeclaredValueOrgHauls_ThreeModeEscorts_AndScheduledDepartures()
        {
            Assert.AreEqual(100000L, TacSimEconomyParsers.ComputeDeclaredHaulBondMinor(4000));
            Assert.AreEqual(
                "+haul/post 12 metals to=stickney fee=340 value=4000 as=house_kestrel into=freeport_guild",
                TacSimEconomyParsers.FormatHaulPostCommand(12, "metals", "stickney", 340, false, 4000, "house_kestrel", "freeport_guild"));
            Assert.AreEqual(
                "+haul/post 12 metals to=stickney fee=340 value=4000 as=house_kestrel go",
                TacSimEconomyParsers.FormatHaulPostCommand(12, "metals", "stickney", 340, true, 4000, "house_kestrel"));
            // `into=` is ignored unless `as=` is provided (matching `haul.rs`).
            Assert.AreEqual(
                "+haul/post 10 volatiles to=ceres fee=200 go",
                TacSimEconomyParsers.FormatHaulPostCommand(10, "volatiles", "ceres", 200, true, 0, "", "freeport_guild"));
            Assert.AreEqual(
                "+haul/accept #42 as=house_kestrel go",
                TacSimEconomyParsers.FormatHaulAcceptCommand("42", true, "house_kestrel"));

            // 3-mode escort composer: passage, field, and haul convoy
            Assert.AreEqual(
                "+escort/post #99 to=stickney fee=500 as=house_kestrel",
                TacSimEconomyParsers.FormatEscortPostByModeCommand("passage", "#99", "stickney", "occator", "", 500, false, "house_kestrel"));
            Assert.AreEqual(
                "+escort/post #99 field=occator fee=450 go",
                TacSimEconomyParsers.FormatEscortPostByModeCommand("field", "#99", "stickney", "occator", "", 450, true));
            Assert.AreEqual(
                "+escort/post haul=#77 fee=600 as=house_kestrel go",
                TacSimEconomyParsers.FormatEscortPostByModeCommand("haul", "", "stickney", "occator", "#77", 600, true, "house_kestrel"));
            Assert.AreEqual(
                string.Empty,
                TacSimEconomyParsers.FormatEscortPostByModeCommand("haul", "", "stickney", "occator", "invalid", 600, true));
            Assert.AreEqual(
                "+escort/accept #77 with=#108 as=house_kestrel go",
                TacSimEconomyParsers.FormatEscortAcceptCommand("77", "#108", true, "house_kestrel"));

            // Scheduled sailing departures
            Assert.IsTrue(TacSimEconomyParsers.TryNormalizeDepartAtToken("daily 08:30", out string dailyAt));
            Assert.AreEqual("daily 08:30", dailyAt);
            Assert.IsFalse(TacSimEconomyParsers.TryNormalizeDepartAtToken("25:00", out _));
            Assert.IsTrue(TacSimEconomyParsers.TryNormalizeDepartUntilToken("+4h", out string untilTok));
            Assert.AreEqual("+4h", untilTok);
            Assert.IsFalse(TacSimEconomyParsers.TryNormalizeDepartUntilToken("+30h", out _));

            Assert.AreEqual(
                "+ship/order depart stickney at=+1h until=+4h via=kirkwood_depot arrive=+8h",
                TacSimEconomyParsers.FormatSailingOrderLegCommand("depart", destPortId: "stickney", via: "kirkwood_depot", departAt: "+1h", departUntil: "+4h", arrive: "+8h"));
            Assert.AreEqual(
                "+ship/order depart ceres at=daily 20:00",
                TacSimEconomyParsers.FormatSailingOrderLegCommand("depart", destPortId: "ceres", departAt: "daily 20:00"));
            Assert.AreEqual(
                string.Empty,
                TacSimEconomyParsers.FormatSailingOrderLegCommand("depart", destPortId: "ceres", departAt: "daily 20:00", arrive: "07:10"), "a day has no one hour of arrival");
            Assert.AreEqual(
                "+ship/order depart ceres at=20:00 arrive=07:10",
                TacSimEconomyParsers.FormatSailingOrderLegCommand("depart", destPortId: "ceres", departAt: "20:00", arrive: "07:10"));
        }

        [Test]
        public void EconomyPanels_AndHudController_DispatchWaveODHaulEscortAndScheduledDepartCommands()
        {
            var root = new GameObject("WaveODHudTestRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var sent = new List<string>();
                hud.OnCommandSubmitted += cmd => sent.Add(cmd);
                hud.BuildHud();

                var picked = new TacSim.World.TacSimTradeAndShipState();
                picked.PickTrip("luna");
                hud.BindTradeState(picked);

                // 1. Haul with custom declared value & org vault posting (`as=` / `into=`)
                hud.EconomyPanels.SetHaulOptionsForTests(4000, "house_kestrel", "freeport_guild");
                Assert.IsTrue(hud.EconomyPanels.TriggerPostHaulWaveODForTests(commit: false));
                Assert.IsTrue(sent[sent.Count - 1].Contains("value=4000 as=house_kestrel into=freeport_guild"), sent[sent.Count - 1]);

                // 2. Freight convoy escort bound to haul job #77 (requires no active ship hull)
                hud.EconomyPanels.SetEscortModeForTests("haul", haulJobId: "77", asOrg: "house_kestrel");
                Assert.IsTrue(hud.EconomyPanels.TriggerPostEscortWaveODForTests(commit: true));
                Assert.AreEqual("+escort/post haul=#77 fee=250 as=house_kestrel go", sent[sent.Count - 1]);

                // 3. Scheduled departure leg in Sailing Plan builder
                hud.BindTradeState(new TacSim.World.TacSimTradeAndShipState());
                TacSimSecondPressTests.ReadEmptyPlan(hud);
                hud.OpenSailing(TacSimSailingPage.Plan);
                hud.Show(TacSimOrderForm.Depart);
                hud.PickInForm(form => (form.Departure.To, form.Departure.Leaves, form.Departure.Arrives, form.Departure.Via) = ("stickney", "+1h", "+8h", string.Empty));
                hud.PressPlan("plan:add");
                CollectionAssert.AreEqual(new[] { "+ship/order depart stickney at=+1h arrive=+8h" }, PassageFeed.Added(hud));
                hud.PlanDraft.Close();

                // The hours are typed in the player's own time, and sent in UTC.
                TacSim.World.TacSimOwnTime.ZoneMinutesForTests = -420;
                TacSim.World.TacSimOwnTime.NowForTests = 1_800_000_000L;
                hud.PickInForm(form => (form.Departure.To, form.Departure.Leaves, form.Departure.Arrives) = ("stickney", TacSimDepartFields.Daily, "+8h"));
                hud.TypeInto("leaveHour", "13:00");
                Assert.AreEqual("+ship/order depart stickney at=daily 20:00 arrive=+8h", hud.InForm().Line);
                hud.PickInForm(form => (form.Departure.Leaves, form.Departure.Arrives, form.Departure.Date) = (TacSimDepartFields.AtHour, TacSimDepartFields.AtHour, TacSim.World.TacSimOwnTime.DateOf(1_800_000_000L).AddDays(1)));
                Assert.AreEqual(TacSimDepartFields.NoHour, hud.InForm().Why, "no hour of arrival is typed yet");
                hud.TypeInto("arriveHour", "00:10");
                var order = hud.PlanPage.Form.Made().Order;
                StringAssert.EndsWith("arrive=07:10", order.Typed);
                Assert.AreEqual((11L * 3_600L + 600L, 0L), (order.ArrivesUtc - order.LeavesUtc, order.LeavesUtc % 86_400L - 20L * 3_600L));
                StringAssert.Contains("depart for Stickney Yards at 13:00 (20:00 UTC)", TacSimOrderWords.SentenceOf(order, null, TacSim.World.TacSimOwnTime.Now));
                hud.TypeInto("arriveHour", "soon:");
                Assert.AreEqual(((string)null, TacSimDepartFields.NoHour), hud.InForm());
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
