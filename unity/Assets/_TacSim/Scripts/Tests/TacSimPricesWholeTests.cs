using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.Tests.PricesFrames;

namespace TacSim.Tests
{
    /// <summary>
    /// The tab Prices &amp; listings as a whole beside the recorded server: what each act sends and after how many presses, what each section asks for, that nothing of the
    /// tab is amber, and that no button moves at a first press. What the pages say is held by their own tests.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimPricesWholeTests
    {
        private static readonly string[] Pictures =
        {
            "trade-history", "prices-one-week", "prices-one-side", "trade-depth", "prices-goods", "prices-away", "trade-listings", "trade-listings-confirm", "trade-listings-refused", "yours-states", "yours-ship", "prices-lots", "offer-ask", "offer-ask-org", "offer-ship", "offer-bid", "offer-unread", "offer-away",
        };

        private static List<TacSimKitButton> Buttons(ScreenStage stage) => stage.Hud.Terminal.Root.GetComponentsInChildren<TacSimKitTouch>().Select(touch => touch.On).Where(button => button?.Id != null).Distinct().ToList();
        private static TacSimKitButton ButtonOf(ScreenStage stage, string id) => Buttons(stage).First(button => button.Id == id);

        private static string[] Press(ScreenStage stage, string id)
        {
            WorksOrdersStage.Wait(TacSimKitDesk.HoldSeconds + 0.1f);
            stage.Server.Commands.Clear();
            ButtonOf(stage, id).Button.onClick.Invoke();
            stage.Pass(1d);
            return stage.Server.Commands.ToArray();
        }

        // ---- The acts ---------------------------------------------------------------------------------------------------

        /// <summary>What spends or cannot be undone goes out on the second press, and the rest on the first. Each once.</summary>
        [TestCase("trade-history", "yours:88:withdraw", "+market/withdraw 88", true)]
        [TestCase("trade-history", "order:6:pay", "+market/accept #6", true)]
        [TestCase("trade-listings", "yours:88:withdraw", "+market/withdraw 88", true)]
        [TestCase("trade-listings", "order:6:pay", "+market/accept #6", true)]
        [TestCase("trade-listings", "sale:7:again", "+market/accept 7", true)]
        [TestCase("yours-states", "yours:92:withdraw", "+market/withdraw 92", true)]
        [TestCase("yours-states", "yours:85:withdraw", "+market/withdraw 85", true)]
        [TestCase("yours-ship", "order:9:pay", "+market/accept #9", true)]
        [TestCase("prices-lots", Metals + ":split", "@inv/split " + Metals + "=2", false)]
        [TestCase("prices-lots", Metals + ":merge", "@inv/merge " + Metals + "," + MetalsToo, false)]
        [TestCase("prices-lots", Metals + ":dissolve", "@inv/dissolve " + Metals, true)]
        [TestCase("prices-lots", Metals + ":show", "@inv/lot " + Metals, false)]
        [TestCase("offer-ask", "offer:ask", "+market/post " + MyLot + " price=45000", true)]
        [TestCase("offer-ask-org", "offer:ask", "+market/post " + MyLot + " price=84900 to=Purser as=#30", true)]
        [TestCase("offer-ship", "offer:ask", "+market/post #564 price=45000000", true)]
        [TestCase("offer-bid", "offer:bid", "+market/bid tacsim:volatiles qty=10 price=20000 into=161", true)]
        [TestCase("offer-ask", "offer:locker", "+locker/open", false)]
        [TestCase("offer-away", "offer:ashore", "+ship/leave", false)]
        public void EachAct_SendsItsCommand(string picture, string id, string command, bool takesTwo) => TacSimTerminalTabsTests.With(picture, stage =>
        {
            // The picture can have pressed once already.
            TacSimSecondPress.DropWaiting();
            stage.Hud.Prices.Draw();
            if (takesTwo) CollectionAssert.IsEmpty(Press(stage, id), "the first press sends nothing");
            CollectionAssert.AreEqual(new[] { command }, Press(stage, id));
            Assert.AreEqual(TacSimKitState.Sent, ButtonOf(stage, id).State);
            CollectionAssert.IsEmpty(Press(stage, id), "once");
        });

        /// <summary>Several orders go out one after another: the next one when the list shows that the one before it is paid. Meanwhile every other act waits.</summary>
        [Test]
        public void PayAll_PaysInTurn() => TacSimTerminalTabsTests.With("yours-states", stage =>
        {
            CollectionAssert.IsEmpty(Press(stage, "orders:pay"));
            StringAssert.Contains("pays 2 orders, 1,350 cr in all", stage.Hud.Prices.Host.Words);
            CollectionAssert.AreEqual(new[] { "+market/accept #9" }, Press(stage, "orders:pay"));
            stage.Hud.Prices.Draw();
            StringAssert.Contains(TacSimListingRows.RunOut, stage.Hud.Prices.Host.Words);
            Assert.IsFalse(ButtonOf(stage, "yours:88:withdraw").Button.interactable);
            var orders = Finance(stage.Server)["my_orders"]["rows"];
            orders[0]["state"] = Text("paid");
            stage.Server.Change("port.finance/my_orders");
            stage.Pass(ScreenStage.SettleMs);
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { "+market/accept #8" }, stage.Server.Commands.Skip(1));
        });

        /// <summary>A refusal stands under the row of its act, whole, until the next press.</summary>
        [Test]
        public void ARefusal_StandsAtItsAct() => TacSimTerminalTabsTests.With("trade-listings", stage =>
        {
            Press(stage, "yours:88:withdraw");
            Press(stage, "yours:88:withdraw");
            stage.Server.Deliver("sys", @"[{""text"":""That one is being sold right now."",""tag"":""error""}]");
            stage.Pass(1d);
            StringAssert.Contains("That one is being sold right now.", stage.Hud.PricePage<TacSimYoursView>().List.Table.Shown.First(row => row.Contains("grade 4")));
        });

        [Test]
        public void MakeALot_TakesAStoreAGoodAndAnAmount() => TacSimTerminalTabsTests.With("prices-lots", stage =>
        {
            var view = stage.Hud.PricePage<TacSimLotsView>();
            Assert.IsFalse(view.Make.Button.interactable);
            stage.PressNamed(TacSimLotsView.GoodName);
            stage.PressNamed($"{TacSimLotsView.GoodsName}_metals");
            (view.Amount.Input.text, view.Grade.Input.text) = ("2", "5");
            CollectionAssert.AreEqual(new[] { "@inv/crystallize 167/metals=2/5" }, Press(stage, "lot:make"));
            StringAssert.Contains("Pick a good that lies loose there, and an amount.", stage.Hud.Prices.Host.Words, "the next press makes no second one");
        });

        [Test]
        public void SellIt_OpensTheFormWithTheLot_AndSendsNothing() => TacSimTerminalTabsTests.With("prices-lots", stage =>
        {
            CollectionAssert.IsEmpty(Press(stage, $"{Metals}:sell"));
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("Offer", stage.Hud.Prices.OpenSection);
            StringAssert.Contains("4 t metal concentrate, gr", stage.Hud.Prices.Host.Words);
        });

        // ---- The forms --------------------------------------------------------------------------------------------------

        /// <summary>A price button writes into the field and sends nothing. Another price is another act, so the button that waits falls back.</summary>
        [Test]
        public void AnotherPrice_IsAnotherAct() => TacSimTerminalTabsTests.With("offer-ask", stage =>
        {
            var view = stage.Hud.PricePage<TacSimOfferView>();
            Assert.AreEqual(TacSimKitState.Armed, ButtonOf(stage, "offer:ask").State);
            CollectionAssert.IsEmpty(Press(stage, TacSimOfferForms.BidPriceId));
            Assert.AreEqual(("449", TacSimKitState.Rest), (view.AskFields.Price.Input.text, ButtonOf(stage, "offer:ask").State));
            CollectionAssert.Contains(view.AskSums.Says, "It asks 8,980 cr");
            view.Sell(Metals);
            Assert.AreEqual(string.Empty, view.AskFields.Price.Input.text, "a price of one thing is none of another");
        });

        /// <summary>A refusal is about the form that went out. With another price it goes.</summary>
        [Test]
        public void ARefusalOfTheForm_GoesWithTheNextChange() => TacSimTerminalTabsTests.With("offer-ask", stage =>
        {
            Press(stage, "offer:ask");
            stage.Server.Deliver("sys", @"[{""text"":""That lot is held for something else, so nothing was listed."",""tag"":""error""}]");
            stage.Pass(1d);
            StringAssert.Contains("That lot is held for something else", stage.Hud.Prices.Host.Words);
            stage.Hud.PricePage<TacSimOfferView>().AskFields.Price.Input.text = "451";
            StringAssert.DoesNotContain("That lot is held for something else", stage.Hud.Prices.Host.Words);
        });

        /// <summary>At the smallest window with the band of the quest: what stands under the mouse stays there, and the sums that have no room scroll.</summary>
        [Test]
        public void AFirstPress_MovesNoButton([Values("offer-ask", "offer-ask-org", "offer-ship", "offer-bid")] string picture) => TacSimTerminalTabsTests.With(picture, stage =>
        {
            stage.Hud.Terminal.LayOut(new Vector2(1600f, 900f));
            stage.Hud.Prices.Draw();
            var view = stage.Hud.PricePage<TacSimOfferView>();
            string id = picture == "offer-bid" ? "offer:bid" : "offer:ask";
            var (card, sums) = picture == "offer-bid" ? (view.BidCard, view.BidSums) : (view.AskCard, view.AskSums);
            (Vector2, Vector2, float) Place() => (ButtonOf(stage, id).Root.anchoredPosition, sums.Root.sizeDelta, card.Root.sizeDelta.y);
            Assert.AreEqual(TacSimKitState.Armed, ButtonOf(stage, id).State);
            var armed = Place();
            TacSimSecondPress.DropWaiting();
            stage.Hud.Prices.Draw();
            Assert.AreEqual(TacSimKitState.Rest, ButtonOf(stage, id).State);
            Assert.AreEqual(armed, Place());
            Assert.AreEqual(stage.Hud.Prices.Host.Size.y, card.Root.sizeDelta.y);
            Assert.GreaterOrEqual(sums.Root.sizeDelta.y, 44f, "both sums are in sight");
            Assert.LessOrEqual(-ButtonOf(stage, id).Root.anchoredPosition.y + TacSimKitButton.Normal, card.Root.sizeDelta.y);
        });

        // ---- What is asked for ------------------------------------------------------------------------------------------

        /// <summary>Each section asks for what it shows, each part once: when the tab opens on it, and when the player turns to it.</summary>
        [Test]
        public void EachPage_AsksForItsOwnFeeds([Values] TacSimPricesSection section)
        {
            var whole = new[] { "my_listings", "my_orders", "my_sales", "hulls" };
            var its = section == TacSimPricesSection.Prices ? new[] { "order_depth", "market_history of propellant" } : section == TacSimPricesSection.Yours ? new string[0]
                : section == TacSimPricesSection.Lots ? new[] { "lots", "assets", "vaults" } : new[] { "lots", "assets", "vaults", "order_depth" };
            using (var stage = new PricesStage(section))
                // The quest journal asks for the orders too, and has them already.
                CollectionAssert.AreEqual(whole.Concat(its).OrderBy(words => words, StringComparer.Ordinal), stage.Asked);
            foreach (TacSimPricesSection from in Enum.GetValues(typeof(TacSimPricesSection)))
            {
                if (from == section) continue;
                using var stage = new PricesStage(from);
                stage.Server.Asked.Clear();
                stage.Open(section);
                // A section that two pages show and that was read a moment ago is not asked for again.
                var known = from == TacSimPricesSection.Lots && section == TacSimPricesSection.Offer || from == TacSimPricesSection.Offer && section == TacSimPricesSection.Lots ? new[] { "lots", "assets", "vaults" }
                    : from == TacSimPricesSection.Prices && section == TacSimPricesSection.Offer || from == TacSimPricesSection.Offer && section == TacSimPricesSection.Prices ? new[] { "order_depth" } : new string[0];
                CollectionAssert.AreEqual(its.Except(known).OrderBy(words => words, StringComparer.Ordinal), stage.Asked, $"from {from}");
            }
        }

        /// <summary>The book and the board change with an act of this tab, and no hint tells of that.</summary>
        [Test]
        public void AfterAnAct_TheTabAsksAgain()
        {
            using var stage = new PricesStage(TacSimPricesSection.Prices);
            stage.Open(TacSimPricesSection.Prices, Alloy);
            stage.Press("yours:88:withdraw");
            stage.Server.Asked.Clear();
            stage.Press("yours:88:withdraw");
            CollectionAssert.IsSubsetOf(new[] { "my_listings", "order_depth", "market_history of structural_alloys" }, stage.Asked);
            Assert.IsTrue(stage.Server.Asked.Any(ask => ask.StartsWith("port.trade")));
        }

        /// <summary>What the player changes stands on the Exchange too: the board is read again after the second press, and not after the first.</summary>
        [TestCase("trade-listings", "yours:88:withdraw")]
        [TestCase("trade-listings", "order:6:pay")]
        [TestCase("offer-ask", "offer:ask")]
        [TestCase("offer-bid", "offer:bid")]
        public void AfterAnAct_TheBoardIsReadAgain(string picture, string id) => TacSimTerminalTabsTests.With(picture, stage =>
        {
            TacSimSecondPress.DropWaiting();
            stage.Hud.Prices.Draw();
            int Boards()
            {
                stage.Server.Asked.Clear();
                Press(stage, id);
                stage.Pass(ScreenStage.SettleMs);
                return stage.Server.Asked.Count(ask => ask.StartsWith("port.trade"));
            }
            Assert.AreEqual((0, 1), (Boards(), Boards()));
        });

        [Test]
        public void AListingThatRunsOut_IsReadAgainOnce()
        {
            using var stage = new PricesStage(TacSimPricesSection.Yours, it =>
            {
                AtCeres(it.Server);
                Finance(it.Server)["my_orders"]["rows"][0]["expires_utc"] = Num(292_883 + 30);
            });
            stage.Server.Asked.Clear();
            WorksOrdersStage.Wait(25f);
            stage.Stage.Pass(300d);
            CollectionAssert.IsEmpty(stage.Asked);
            WorksOrdersStage.Wait(8f);
            stage.Stage.Pass(300d);
            CollectionAssert.AreEqual(new[] { "my_orders" }, stage.Asked);
        }

        [Test]
        public void WhileTheTabIsClosed_NothingIsAsked()
        {
            using var stage = new PricesStage(TacSimPricesSection.Lots);
            stage.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Exchange);
            stage.Settle();
            stage.Server.Asked.Clear();
            stage.Server.Change("port.finance/lots", "port.finance/my_listings", "port.finance/order_depth");
            stage.Settle();
            CollectionAssert.IsEmpty(stage.Server.Asked.Where(ask => ask.StartsWith("port.finance")));
        }

        // ---- The tab ----------------------------------------------------------------------------------------------------

        [Test]
        public void TheSidebar_CountsWhatIsOpen_AndNothingBeforeTheAnswer()
        {
            using var stage = new PricesStage(TacSimPricesSection.Prices);
            int? Count() => stage.Hud.Prices.Sides().SelectMany(group => group.Rows).First(row => row.Id == "Yours").Count;
            Assert.AreEqual(3, Count(), "one listing, one order that is open, one sale");
            stage.Open(TacSimPricesSection.Yours);
            Assert.AreEqual("3 open or paid for, at every port", stage.Yours.Line);
            Assert.IsTrue(stage.Hud.Prices.Sides().SelectMany(group => group.Rows).Where(row => row.Id != "Yours").All(row => row.Count == null));
            using var silent = new PricesStage(TacSimPricesSection.Prices, then: server => server.Silent = true);
            Assert.IsNull(silent.Hud.Prices.Sides().SelectMany(group => group.Rows).First(row => row.Id == "Yours").Count);
        }

        /// <summary>Outside the band of the quest nothing is amber, and without a quest nothing at all.</summary>
        [TestCaseSource(nameof(Pictures))]
        public void NothingOfTheTabIsAmber(string picture) => TacSimTerminalTabsTests.With(picture, stage =>
        {
            var band = ((TacSimQuestBand)stage.Hud.Prices.Host.Band).Button;
            var amber = Buttons(stage).Where(button => button.Kind == TacSimKitKind.Quest || button.Kind == TacSimKitKind.Way).ToList();
            Assert.LessOrEqual(amber.Count, picture == "prices-away" ? 0 : 1);
            Assert.IsTrue(amber.All(button => button == band), string.Join(", ", amber.Select(button => button.Says)));
            foreach (var table in stage.Hud.Prices.Host.Into.GetComponentsInChildren<Image>()) Assert.AreNotEqual(TacSimPalette.Amber, table.color, table.name);
        });

        /// <summary>No word of the client speaks of a person as he or she, shouts on a button, or calls a price good or bad.</summary>
        [TestCaseSource(nameof(Pictures))]
        public void TheWords(string picture) => TacSimTerminalTabsTests.With(picture, stage =>
        {
            string words = stage.Hud.Prices.Host.Words.Replace("HE rounds", string.Empty);
            StringAssert.DoesNotMatch(@"(?i)\b(she|her|hers|he|his|him|escrow|undercut|best|signal|cheap|stale|affordable|weapon|quote)\b", words);
            StringAssert.DoesNotMatch(@"[0-9]{5,}|cr/|[0-9]cr\b", words.Replace("450000", string.Empty).Replace(MyLot, string.Empty).Replace(Metals, string.Empty));
            foreach (var button in Buttons(stage)) StringAssert.DoesNotMatch("^[A-Z ]{4,}", button.Says, "a name of a button in capitals");
        });

        [Test]
        public void Esc_ClosesTheListFirst_AndThenTheWindow()
        {
            using var stage = new PricesStage(TacSimPricesSection.Prices);
            stage.Prices.Box.Button.onClick.Invoke();
            Assert.IsTrue(stage.Prices.Picker.IsOpen);
            stage.Hud.LeaveTradeTerminal();
            Assert.AreEqual((false, true), (stage.Prices.Picker.IsOpen, stage.Hud.IsTradePanelOpen));
            stage.Hud.LeaveTradeTerminal();
            Assert.IsFalse(stage.Hud.IsTradePanelOpen);
        }

        [Test]
        public void AnotherCharacter_FindsEmptyForms() => TacSimTerminalTabsTests.With("offer-ask-org", stage =>
        {
            var view = stage.Hud.PricePage<TacSimOfferView>();
            stage.Hud.Prices.Reset();
            stage.Hud.OpenPrices(TacSimPricesSection.Offer);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual((string.Empty, string.Empty, TacSimKitState.Off), (view.AskFields.Price.Input.text, view.AskFields.To.Input.text, ButtonOf(stage, "offer:ask").State));
            StringAssert.Contains("Pick what to sell", stage.Hud.Prices.Host.Words);
        });

        // ---- Where the player is ----------------------------------------------------------------------------------------

        [Test]
        public void AwayFromAPort_NoOfferIsPosted_AndTheOwnRowsStay()
        {
            void AtSea(ScreenStage stage)
            {
                NoMarket(stage.Server);
                stage.AtSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth.");
            }
            using var stage = new PricesStage(TacSimPricesSection.Offer, AtSea, "bridge");
            StringAssert.Contains(TacSimOfferView.Away, stage.Words);
            Assert.IsFalse(stage.Buttons.Any(button => button.Id.StartsWith("offer:")), "no form, and no way ashore");
            stage.Open(TacSimPricesSection.Yours);
            StringAssert.Contains("Pay it at Stickney Yards.", stage.Words);
            stage.Open(TacSimPricesSection.Lots);
            Assert.AreEqual(3, stage.Lots.List.Table.Shown.Count);
            StringAssert.Contains(TacSimLotRows.NoneLoose, stage.Words);
        }

        [Test]
        public void OnlyLooseGoods_LeadToTheLots()
        {
            using var stage = new PricesStage(TacSimPricesSection.Offer, it =>
            {
                AtCeres(it.Server);
                (Finance(it.Server)["lots"], Finance(it.Server)["assets"]) = (List(), List());
            });
            StringAssert.Contains(TacSimOfferForms.LotsFirst, stage.Words);
            stage.Offer.AskCard.Root.GetComponentsInChildren<Button>().First(button => button.name == TacSimPagePen.LinkName).onClick.Invoke();
            stage.Settle();
            Assert.AreEqual("Lots", stage.Hud.Prices.OpenSection);
        }

        /// <summary>A record that does not read is no empty list: the form says so, and sends nobody to do something else.</summary>
        [Test]
        public void WhatCannotBeRead_IsNotNothing()
        {
            using var stage = new PricesStage(TacSimPricesSection.Offer, it =>
            {
                AtCeres(it.Server);
                foreach (string section in new[] { "lots", "assets" }) Finance(it.Server)[section] = Put(List(), ("record_unreadable", Yes(true)));
            });
            StringAssert.Contains("Lots: A record cannot be read, so there can be more.", stage.Words);
            StringAssert.Contains("Ships and facilities: A record cannot be read, so there can be more.", stage.Words);
            StringAssert.Contains(TacSimOfferForms.NotAllKnown, stage.Words);
            StringAssert.DoesNotContain("You have nothing to sell", stage.Words);
            StringAssert.DoesNotContain(TacSimOfferForms.LotsFirst, stage.Words);
            stage.Now(server => Finance(server)["lots"] = Put(List(LotRow(MyLot, Alloy, AlloyLabel, 20, 4, 167, "FPC-D-0401 hold")), ("total", Num(300)), ("truncated", Yes(true))), "lots");
            StringAssert.Contains("Lots: 299 more not shown.", stage.Words);
            StringAssert.Contains("Pick what to sell", stage.Words);
        }

        /// <summary>At the smallest window: the grade and the owner of a long lot stand under the box, since two lots can differ in them alone.</summary>
        [Test]
        public void WhatHasNoRoomInTheBox_StandsUnderIt() => TacSimTerminalTabsTests.With("offer-ask-org", stage =>
        {
            stage.Hud.Terminal.LayOut(new Vector2(1600f, 900f));
            stage.Hud.Prices.Draw();
            StringAssert.Contains("120 t strategic ore, run-of-mine, grade 4, of Larkline", stage.Hud.Prices.Host.Words.Replace("\u00a0", " "));
        });

        [Test]
        public void AnOwnBidForThatGood_LeadsToYours()
        {
            using var stage = new PricesStage(TacSimPricesSection.Offer, it =>
            {
                AtCeres(it.Server);
                Locker(it.Server);
                Finance(it.Server)["my_listings"] = Put(List(Mine(it.Server, 92, "bid", Ice, "water ice", 10, 20_000)), ("open_listing_count", Num(1)), ("max_listings", Num(32)));
            });
            stage.Offer.BidFor(Ice);
            StringAssert.Contains(TacSimOfferForms.Twice, stage.Words);
            stage.Offer.BidCard.Root.GetComponentsInChildren<Button>().First(button => button.name == TacSimPagePen.LinkName).onClick.Invoke();
            Assert.AreEqual("Yours", stage.Hud.Prices.OpenSection);
        }
    }
}
