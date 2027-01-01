using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>What the fields of the trade terminal hold at rest.</summary>
    public sealed class TacSimTradeFieldsTests
    {
        [SetUp]
        public void Rest()
        {
            TacSimSecondPress.DropWaiting();
            Time.unscaledTime = 100f;
        }

        [TearDown]
        public void PutBack()
        {
            TacSimSecondPress.DropWaiting();
            Time.unscaledTime = 0f;
        }

        [Test]
        public void TradeFields_StartFreshForTheNextCharacter()
        {
            var root = new GameObject("TradeFieldsRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var fields = new List<InputField>();
                var starts = new List<string>();
                foreach (var body in new[] { hud.EconomyPanels.HistoryTabBody, hud.EconomyPanels.JobsTabBody, hud.EconomyPanels.IndustryTabBody,
                    TacSimSecondPressTests.Part(root, "SailingTabBody"), TacSimSecondPressTests.Part(root, "ExchangeTabBody") })
                    foreach (var f in body.GetComponentsInChildren<InputField>(true))
                    {
                        fields.Add(f);
                        starts.Add(f.text);
                    }
                Assert.Greater(fields.Count, 40);
                string leg = hud.SailingLegPreviewCommandSnapshot;
                foreach (var f in fields) f.text = "Old Name";
                hud.EconomyPanels.SetEscortModeForTests("field", "ahuna_mons");
                Assert.IsTrue(hud.EconomyPanels.SetJobsVenueForTests("stickney", "haul"));
                TacSimSecondPressTests.Click(root, "Cryst: Hold");
                hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);
                // The leg builder: a departure at the next preset hour and a later arrival, then a wait for the next rig.
                TacSimSecondPressTests.Click(root, "Sched Depart");
                TacSimSecondPressTests.Click(root, "At: Now");
                TacSimSecondPressTests.Click(root, "There: Soonest");
                TacSimSecondPressTests.Click(root, "LEG: DEPART");
                TacSimSecondPressTests.Click(root, "Good: metals");
                TacSimSecondPressTests.Click(root, "LEG: BUY");
                TacSimSecondPressTests.Click(root, "Mode: Qty");
                TacSimSecondPressTests.Click(root, "LEG: SELL");
                TacSimSecondPressTests.Click(root, "All Rigs");
                Assert.AreNotEqual(leg, hud.SailingLegPreviewCommandSnapshot);
                hud.Exchange.Pick(TacSimTradeView.Wanted);
                hud.SetExchangeSearchQuery("ore");
                hud.SetExchangeSpreadsFromHereOnly(true);
                hud.Spreads.Order = TacSimSpreadOrder.ByHour;

                hud.ResetSessionState();

                for (int i = 0; i < fields.Count; i++)
                    Assert.AreEqual(starts[i], fields[i].text, fields[i].gameObject.name);
                Assert.AreEqual("passage", hud.EconomyPanels.SelectedEscortMode);
                Assert.AreEqual(string.Empty, hud.EconomyPanels.SelectedJobsVenue);
                Assert.IsTrue(TacSimSecondPressTests.Shows(root, "Board: Here"));
                Assert.IsTrue(TacSimSecondPressTests.Shows(root, "Cryst: Hold"));
                Assert.AreEqual(leg, hud.SailingLegPreviewCommandSnapshot);
                TacSimSecondPressTests.Click(root, "Sched Depart");
                Assert.IsTrue(TacSimSecondPressTests.Shows(root, "There: Soonest"));
                TacSimSecondPressTests.Click(root, "At: Now");
                Assert.IsTrue(TacSimSecondPressTests.Shows(root, "At: +15m"));
                TacSimSecondPressTests.Click(root, "LEG: DEPART");
                TacSimSecondPressTests.Click(root, "LEG: BUY");
                TacSimSecondPressTests.Click(root, "LEG: SELL");
                Assert.IsTrue(TacSimSecondPressTests.Shows(root, "All Rigs"));
                Assert.AreEqual(TacSimTradeView.ForSale, hud.Exchange.View);
                Assert.AreEqual(string.Empty, hud.ActiveExchangeSearchQuery);
                Assert.AreEqual((false, TacSimSpreadOrder.ByGood), (hud.ExchangeSpreadsFromHereOnly, hud.Spreads.Order));
                hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);
                Assert.IsEmpty(hud.EconomyPanels.BoardAskedForTests);
                hud.EconomyPanels.SetJobsVenueForTests("stickney");
                StringAssert.DoesNotContain("haul", hud.EconomyPanels.BoardAskedForTests);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
