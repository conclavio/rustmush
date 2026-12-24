using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed partial class TacSimPortFeedTests
    {
        // A card whose command only prints what a desk shows from its feed opens that desk (doc 53c §5.1). The twin of
        // `TacsimMovedDesks.test.ts`.
        [TestCase("sortie_crew_tv", SceneIntelTab.FieldRigs)]
        [TestCase("customs_territory", SceneIntelTab.TerritoryChronicle)]
        public void ACardThatNamesARegionOrARig_OpensTheWorldWindow_AndSendsNothing(string action, SceneIntelTab tab)
        {
            PressAdvisor(action);
            Assert.IsTrue(_coord.Hud.SceneIntelModal.IsOpen);
            Assert.AreEqual(tab, _coord.Hud.SceneIntelModal.ActiveTab);
            AssertLiesOverTheTradeTerminal("SceneAndSignalIntelModal");
        }

        [Test]
        public void ACardThatNamesTheReceiptsOfTheLaw_OpensThem_AndSendsNothing()
        {
            PressAdvisor("customs_law");
            Assert.IsTrue(_coord.Hud.SocialModal.IsOpen);
            Assert.AreEqual(SocialModalTab.LogAndLaw, _coord.Hud.SocialModal.ActiveTab);
            AssertLiesOverTheTradeTerminal("SocialMailCommsModal");
        }

        [Test]
        public void ACardThatNamesTheMarket_OpensTheBoard_AndSendsNothing()
        {
            PressAdvisor("mill_feed_market");
            Assert.AreEqual(TradeTerminalTab.Exchange, _coord.Hud.ActiveTradeTab);
        }

        private void AssertLiesOverTheTradeTerminal(string window)
        {
            var all = _coord.Hud.GetComponentsInChildren<Transform>(true);
            var trade = all.Single(part => part.name == "TradeAndSailingTerminal");
            var opened = all.Single(part => part.name == window);
            Assert.IsTrue(trade.gameObject.activeSelf);
            Assert.AreSame(trade.parent, opened.parent);
            Assert.Greater(opened.GetSiblingIndex(), trade.GetSiblingIndex(), window);
        }

        private void PressAdvisor(string action)
        {
            OpenTrade(TradeTerminalTab.Industry);
            Desk.SetProfitAdvisorOpen(true);
            _sent.Clear();
            Assert.IsTrue(Desk.TriggerProfitAdvisorActionForTests(action, string.Empty), action);
            CollectionAssert.IsEmpty(_sent);
        }
    }
}
