using System.Collections.Generic;
using System.Linq;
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
                foreach (var body in new[] { hud.EconomyPanels.JobsTabBody, hud.Prices.Body.gameObject,
                    TacSimSecondPressTests.Part(root, "SailingTabBody"), TacSimSecondPressTests.Part(root, "ExchangeTabBody") })
                    // The limit of an order and the part of a lot are those of their row, which writes them when it is drawn. A list empties its search each time it opens. So are the fields of the works (TacSimWorksWholeTests), and of the money (TacSimMoneyAccountsTests, TacSimThingsTests).
                    foreach (var f in body.GetComponentsInChildren<InputField>(true).Where(field => field.name != "PlanLimit_Field" && field.name != "LotPart_Typed_Field" && !field.name.EndsWith("_Search_Field")))
                    {
                        fields.Add(f);
                        starts.Add(f.text);
                    }
                Assert.Greater(fields.Count, 20);
                string order = hud.InForm().Line;
                Assert.IsNull(order, "the form of an order picks nothing");
                foreach (var f in fields) f.text = "Old Name";
                hud.EconomyPanels.SetEscortModeForTests("field", "ahuna_mons");
                Assert.IsTrue(hud.EconomyPanels.SetJobsVenueForTests("stickney", "haul"));
                hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);
                // The form of an order: all of its four kinds hold something.
                var form = hud.PlanPage.Form;
                (form.Trade.Good, form.Trade.Amount, form.Trade.Limit, form.Trade.Short) = ("metals", "20", "210", "hold");
                form.Show(TacSimOrderForm.Sell);
                form.PickGood("volatiles");
                form.Show(TacSimOrderForm.Depart);
                (form.Departure.To, form.Departure.Leaves, form.Departure.Arrives, form.Departure.Fuel) = ("stickney", "+1h", "+8h", "30");
                Assert.AreEqual("+ship/order depart stickney at=+1h arrive=+8h fuel=30", hud.InForm().Line);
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
                Assert.AreEqual((TacSimOrderForm.Buy, order, "Pick a good."), (form.Kind, hud.InForm().Line, hud.InForm().Why));
                form.Show(TacSimOrderForm.Sell);
                Assert.AreEqual("Pick a good.", hud.InForm().Why);
                form.Show(TacSimOrderForm.Depart);
                Assert.AreEqual(((string)null, string.Empty, string.Empty, string.Empty), (form.Departure.To, form.Departure.Leaves, form.Departure.Arrives, form.Departure.Fuel));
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
