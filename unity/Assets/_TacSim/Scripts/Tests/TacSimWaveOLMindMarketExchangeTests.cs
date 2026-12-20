using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave OL: Mind License Marketplace, Renewals, Peer Resale, Charter Trading & Counter Publishing
    /// (+minds, +minds/next, +minds/holdings, +minds/buy[/pay|/complete|/refund],
    ///  +minds/renew[/pay|/decline], +minds/resell[/accept], +minds/charter[/accept],
    ///  @mind/publish, @mind/attest, @mind/fork).
    /// </summary>
    public sealed class TacSimWaveOLMindMarketExchangeTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntaxAndEnforcePublishRoyaltyGuards()
        {
            Assert.AreEqual("+minds", TacSimEconomyParsers.FormatMindsListCommand());
            Assert.AreEqual("+minds ab12cd34", TacSimEconomyParsers.FormatMindsListCommand("ab12cd34"));
            Assert.AreEqual("+minds/next ab12cd34", TacSimEconomyParsers.FormatMindsNextCommand("ab12cd34"));
            Assert.AreEqual("+minds/holdings org=house_kestrel", TacSimEconomyParsers.FormatMindsHoldingsCommand("house_kestrel"));

            Assert.AreEqual("+minds/buy ab12cd34 org=house_kestrel", TacSimEconomyParsers.FormatMindsBuyStepCommand("ab12cd34", "quote", "house_kestrel"));
            Assert.AreEqual("+minds/buy/pay ab12cd34", TacSimEconomyParsers.FormatMindsBuyStepCommand("ab12cd34", "pay"));
            Assert.AreEqual("+minds/buy/complete ab12cd34", TacSimEconomyParsers.FormatMindsBuyStepCommand("ab12cd34", "complete"));
            Assert.AreEqual("+minds/buy/refund ab12cd34", TacSimEconomyParsers.FormatMindsBuyStepCommand("ab12cd34", "refund"));

            Assert.AreEqual("+minds/renew 77", TacSimEconomyParsers.FormatMindsRenewCommand("77", "check"));
            Assert.AreEqual("+minds/renew/pay 77 org=house_kestrel", TacSimEconomyParsers.FormatMindsRenewCommand("77", "pay", "house_kestrel"));
            Assert.AreEqual("+minds/renew/decline 77", TacSimEconomyParsers.FormatMindsRenewCommand("77", "decline"));

            Assert.AreEqual("+minds/resell 77=Vex price=125.50", TacSimEconomyParsers.FormatMindsResellOfferCommand("77", "Vex", "125.50"));
            Assert.AreEqual("+minds/resell/accept 77", TacSimEconomyParsers.FormatMindsResellAcceptCommand("77"));
            Assert.AreEqual("+minds/resell/accept 77 price=125.50", TacSimEconomyParsers.FormatMindsResellAcceptCommand("77", "125.50"));
            Assert.AreEqual("+minds/charter 14=Vex price=900", TacSimEconomyParsers.FormatMindsCharterOfferCommand("14", "Vex", "900"));
            Assert.AreEqual("+minds/charter/accept 14 price=900", TacSimEconomyParsers.FormatMindsCharterAcceptCommand("14", "900"));

            Assert.AreEqual("@mind/publish 14 form=sealed", TacSimEconomyParsers.FormatMindPublishCommand("14", "sealed", 0, true));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatMindPublishCommand("14", "sealed", 50, true));
            Assert.AreEqual("@mind/publish 14 form=open-resale royalty=150 transfer=no", TacSimEconomyParsers.FormatMindPublishCommand("14", "open-resale", 150, false));
            Assert.AreEqual("@mind/attest 14 org=house_kestrel", TacSimEconomyParsers.FormatMindAttestCommand("14", "house_kestrel"));
            Assert.AreEqual("@mind/fork 77=Escort_V2", TacSimEconomyParsers.FormatMindForkCommand("77", "Escort_V2"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+minds"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+minds/next ab12cd34"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+minds/holdings"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+minds/buy/pay ab12cd34"));
        }

        [Test]
        public void Parser_ExtractsListingsDetailHoldingsEscrowsRenewalAndPrivateOffers()
        {
            var desk = TacSimEconomyParsers.ParseMindMarketLines(new[]
            {
                "Minds for sale here (term and Grace in IC days):",
                "  ab12cd34  Vanguard Escort           open-resale  class II        450.00cr  30+7 days  royalty 10%",
                "More: +minds/next ab12cd34",
                "Listing ab12cd34: Vanguard Escort, open-resale, class II and above.",
                "One seat for 30 IC days plus 7 days of Grace; the license may be resold.",
                "Price 450.00cr: Registry 5%, charter owner the rest.",
                "Your quote: 450.00cr, good for 540 more seconds. Pay it with +minds/buy/pay ab12cd34.",
                "Your mind licenses:",
                "  filed 14        original   Kestrel Doctrine      active",
                "  license 77        paid       Vanguard Escort       open-resale  active",
                "Purchases waiting:",
                "  listing ef56gh78  paid into escrow: +minds/buy/complete ef56gh78 or +minds/buy/refund ef56gh78",
                "Licence 77 renews for 220.00cr (30+7 IC days); the offer is open 48 more IC hours.",
                "License 77 is offered to you for 125.50cr; the offer is open 60 more minutes.",
                "Accept it with +minds/resell/accept 77 price=125.50."
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(1, desk.Listings.Count);
            Assert.AreEqual("ab12cd34", desk.Listings[0].Code);
            Assert.AreEqual("II", desk.Listings[0].CoreClass);
            Assert.AreEqual("ab12cd34", desk.ListingsNextCode);
            Assert.IsNotNull(desk.Detail);
            Assert.AreEqual("live", desk.Detail.QuoteState);
            Assert.AreEqual(2, desk.Holdings.Count);
            Assert.AreEqual(1, desk.WaitingPurchases.Count);
            Assert.AreEqual("+minds/buy/complete ef56gh78", desk.WaitingPurchases[0].CompleteCommand);
            Assert.IsNotNull(desk.RenewalOffer);
            Assert.AreEqual("77", desk.RenewalOffer.LicenseId);
            Assert.AreEqual(1, desk.PrivateTradeOffers.Count);
            Assert.AreEqual("+minds/resell/accept 77 price=125.50", desk.PrivateTradeOffers[0].AcceptCommand);
        }

        [Test]
        public void EconomyPanels_DispatchesMindMarketPurchaseRenewalResaleAndPublishFlows()
        {
            var root = new GameObject("WaveOLRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetMindMarketOpen(true);
                Assert.IsTrue(panels.IsMindMarketOpen);

                panels.SetMindMarketInputsForTests(
                    orgName: "house_kestrel",
                    charterMode: false,
                    tradeSubject: "77",
                    tradePlayer: "Vex",
                    tradePrice: "125.50",
                    pubFiled: "14",
                    pubFormIndex: 2,
                    pubRoyalty: "150",
                    forkDraft: "Escort_V2");

                Assert.IsTrue(panels.TriggerMindMarketActionForTests("holdings"));
                Assert.AreEqual("+minds/holdings org=house_kestrel", emitted[emitted.Count - 1]);

                // 2-click armed resale offer & publish
                int beforeOffer = emitted.Count;
                Assert.IsTrue(panels.TriggerMindMarketActionForTests("trade_offer"));
                Assert.AreEqual(beforeOffer, emitted.Count);
                Assert.IsTrue(panels.TriggerMindMarketActionForTests("trade_offer"));
                Assert.AreEqual("+minds/resell 77=Vex price=125.50", emitted[emitted.Count - 1]);

                int beforePub = emitted.Count;
                Assert.IsTrue(panels.TriggerMindMarketActionForTests("publish"));
                Assert.AreEqual(beforePub, emitted.Count);
                Assert.IsTrue(panels.TriggerMindMarketActionForTests("publish"));
                Assert.AreEqual("@mind/publish 14 form=open-resale royalty=150", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerMindMarketActionForTests("fork"));
                Assert.AreEqual("@mind/fork 14=Escort_V2", emitted[emitted.Count - 1]);

                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Listing ab12cd34: Vanguard Escort, open-resale, class II and above.",
                    "Your quote: 450.00cr, good for 540 more seconds. Pay it with +minds/buy/pay ab12cd34.",
                    "Licence 77 renews for 220.00cr (30+7 IC days); the offer is open 48 more IC hours.",
                    "License 77 is offered to you for 125.50cr; the offer is open 60 more minutes.",
                    "Accept it with +minds/resell/accept 77 price=125.50."
                });

                Assert.IsTrue(panels.HasPendingMindRenewalOffer);

                int beforePay = emitted.Count;
                Assert.IsTrue(panels.TriggerMindMarketActionForTests("detail_pay"));
                Assert.AreEqual(beforePay, emitted.Count);
                Assert.IsTrue(panels.TriggerMindMarketActionForTests("detail_pay"));
                Assert.AreEqual("+minds/buy/pay ab12cd34 org=house_kestrel", emitted[emitted.Count - 1]);

                int beforeRen = emitted.Count;
                Assert.IsTrue(panels.TriggerMindMarketActionForTests("renew_pay"));
                Assert.AreEqual(beforeRen, emitted.Count);
                Assert.IsTrue(panels.TriggerMindMarketActionForTests("renew_pay"));
                Assert.AreEqual("+minds/renew/pay 77 org=house_kestrel", emitted[emitted.Count - 1]);

                int beforeAcc = emitted.Count;
                Assert.IsTrue(panels.TriggerMindMarketActionForTests("accept_trade", "resale:77"));
                Assert.AreEqual(beforeAcc, emitted.Count);
                Assert.IsTrue(panels.TriggerMindMarketActionForTests("accept_trade", "resale:77"));
                Assert.AreEqual("+minds/resell/accept 77 price=125.50", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
