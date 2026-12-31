using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The runs of the bulletin.</summary>
    public sealed partial class TacSimAdvisorSafetyTests
    {
        /// <summary>A run is offered only when she can clear for its first port (53a B-002).</summary>
        [Test]
        public void RunsOfTheBulletin_ShowOnlyForThePortsThatSheCanClearFor()
        {
            foreach (bool on in new[] { false, true })
            {
                PassageFeed.Reset();
                PassageFeed.Lists(("stickney", "luna"), ("luna", "ceres"));
                if (!on) PassageFeed.ClearsOnlyFor("titan");
                var root = new GameObject("AdvisorSafetySpreads");
                try
                {
                    var hud = OpenAdvisor(root, new List<string>());
                    hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                    hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.Spreads);
                    Assert.AreEqual(on, hud.Spreads.Trips.Count > 0);
                    Assert.AreEqual(on, ButtonIsShown(root, TacSimSpreadsView.LoadPlan));
                    if (!on) Assert.IsFalse(hud.TriggerQueueBulletinRoundTripForTests());
                    if (!on) Assert.IsFalse(hud.TriggerBulletinSpreadLoadPlanForTests(0));
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
            }
        }

        [Test]
        public void ARunOfTheBulletin_GoesToTheDeskWhereItIsCheckedAndFiledWhole() => WithRuns((hud, emitted, Sends) =>
        {
            hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
            hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.Spreads);
            Sends(Enumerable.Range(0, 4).Any(hud.TriggerBulletinSpreadLoadPlanForTests));
        });
    }
}
