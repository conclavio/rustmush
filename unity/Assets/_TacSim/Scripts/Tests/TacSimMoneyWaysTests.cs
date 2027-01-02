using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The tabs Money and Prices &amp; listings in the head of the trade window, and every way in. Each of them is there once all of its sections have a page, and
    /// until then the older body stands under the older name. The pages are stand-ins.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimMoneyWaysTests
    {
        private static readonly Vector2 Board = new Vector2(1600f, 900f);

        /// <summary>The client beside the recorded server, in the Exchange Hall, with the window closed.</summary>
        private static void With(Action<ScreenStage, Dictionary<string, DeskStandIn>, Dictionary<string, DeskStandIn>> check, bool money = true, bool prices = true)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "money-ways" });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            var ofMoney = money ? DeskStandIn.Fill(stage.Hud.Money, TacSimMoneySections.Ids(TacSimMoneySection.Overview)) : null;
            var ofPrices = prices ? DeskStandIn.Fill(stage.Hud.Prices, TacSimMoneySections.Ids(TacSimPricesSection.Prices)) : null;
            ((RectTransform)stage.Hud.Terminal.Root.transform.parent).sizeDelta = Board;
            stage.Hud.Terminal.LayOut(Board);
            check(stage, ofMoney, ofPrices);
        }

        private static T Part<T>(ScreenStage stage, string name) where T : Component => stage.Hud.Terminal.Root.GetComponentsInChildren<T>(true).First(one => one.name == name);
        private static string[] Tabs(ScreenStage stage) => stage.Hud.Terminal.Root.GetComponentsInChildren<Button>().Where(one => one.name.StartsWith(TacSimTerminal.TabName)).OrderBy(one => ((RectTransform)one.transform).offsetMin.x)
            .Select(one => one.GetComponentInChildren<Text>().text).ToArray();
        private static string Body(ScreenStage stage) => stage.Hud.Terminal.Root.transform.Cast<Transform>().Single(one => one.name.EndsWith("TabBody") && one.gameObject.activeSelf).name;

        private static string Does(ScreenStage stage, Action way)
        {
            way();
            stage.Pass(ScreenStage.SettleMs);
            return $"{Body(stage)} {(Body(stage) == TacSimHudController.MoneyBodyName ? stage.Hud.Money.OpenSection : Body(stage) == TacSimHudController.PricesBodyName ? stage.Hud.Prices.OpenSection : string.Empty)}".Trim();
        }

        /// <summary>`CHECK DEBTS` in the window of the cargo.</summary>
        private static void AskForDebts(ScreenStage stage)
        {
            stage.Hud.InventoryModal.SetOpen(true);
            stage.Hud.GetComponentsInChildren<Button>(true).First(one => one.GetComponentInChildren<Text>(true)?.text == "CHECK DEBTS").onClick.Invoke();
            Assert.IsFalse(stage.Hud.InventoryModal.IsOpen);
        }

        [Test]
        public void UntilEachSectionHasAPage_NothingIsNew() => With((stage, _, __) =>
        {
            stage.Hud.Money.Put("Overview", new DeskStandIn(stage.Hud.Money.Host));
            stage.Hud.Prices.Put("Prices", new DeskStandIn(stage.Hud.Prices.Host));
            Assert.AreEqual("HistoryTabBody", Does(stage, () => AskForDebts(stage)));
            CollectionAssert.AreEqual(new[] { "Exchange", "24-week history", "Jobs & crew", "Works & yard", "Sailing plan" }, Tabs(stage));
            Assert.AreEqual("24-week history", stage.Hud.TradeTitleSnapshot);
            Assert.IsFalse(Part<Transform>(stage, TacSimTerminal.CreditsName).gameObject.activeSelf, "the credits lead nowhere");
            Assert.IsFalse(Part<Transform>(stage, TacSimTerminal.RefreshName).gameObject.activeSelf);
            foreach (var way in new Action[] { () => stage.Hud.OpenMoney(), () => stage.Hud.OpenMoney(TacSimMoneySection.Contracts, "18"), () => stage.Hud.OpenPrices(TacSimPricesSection.Yours) })
            {
                stage.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Exchange);
                Assert.AreEqual("HistoryTabBody", Does(stage, way));
            }
            Assert.IsTrue(stage.Server.Asked.Any(ask => ask.Contains("market_history")), "the older tab asks as before");
        }, money: false, prices: false);

        /// <summary>The money can be there before the prices are.</summary>
        [Test]
        public void TheMoneyAlone_LeavesTheOlderTabAsItIs() => With((stage, _, __) =>
        {
            Assert.AreEqual("MoneyTabBody Overview", Does(stage, () => stage.Hud.OpenMoney()));
            CollectionAssert.AreEqual(new[] { "Exchange", "24-week history", "Jobs & crew", "Works & yard", "Money", "Sailing plan" }, Tabs(stage));
            Assert.AreEqual("HistoryTabBody", Does(stage, () => stage.PressNamed("TradeTab_History")));
        }, prices: false);

        [Test]
        public void TheSixTabs_StandInTheirOrder_WithRoomForHelpAndRefresh() => With((stage, _, __) =>
        {
            stage.Hud.OpenPrices();
            CollectionAssert.AreEqual(new[] { "Exchange", "Prices & listings", "Jobs & crew", "Works & yard", "Money", "Sailing plan" }, Tabs(stage));
            Assert.AreEqual("Prices and listings", stage.Hud.TradeTitleSnapshot);
            stage.PressNamed("TradeTab_Money");
            Assert.AreEqual("Money", stage.Hud.TradeTitleSnapshot);
            Assert.IsTrue(Part<Transform>(stage, TacSimTerminal.RefreshName).gameObject.activeSelf);
            var row = stage.Hud.Terminal.Root.GetComponentsInChildren<Button>().Select(one => (RectTransform)one.transform)
                .Where(one => one.name.StartsWith(TacSimTerminal.TabName) || one.name == TacSimTerminal.HelpName || one.name == TacSimTerminal.RefreshName).OrderBy(one => one.offsetMin.x).ToList();
            Assert.AreEqual(8, row.Count);
            for (int i = 1; i < row.Count; i++) Assert.LessOrEqual(row[i - 1].offsetMax.x, row[i].offsetMin.x, $"{row[i - 1].name} and {row[i].name}");
        });

        [Test]
        public void EachWayIn_OpensItsSection_AndElseTheLastOne() => With((stage, _, __) =>
        {
            var hud = stage.Hud;
            Assert.AreEqual("PricesTabBody Prices", Does(stage, () => hud.OpenPrices()), "the first time");
            Assert.AreEqual("MoneyTabBody Overview", Does(stage, () => stage.PressNamed("TradeTab_Money")));
            Assert.AreEqual("MoneyTabBody Debts", Does(stage, () => AskForDebts(stage)));
            hud.CloseTradeTerminal();
            Assert.AreEqual("MoneyTabBody Debts", Does(stage, () => hud.OpenTerminal(TradeTerminalTab.Money)), "the last one of this session");
            Assert.AreEqual("MoneyTabBody Debts", Does(stage, () => hud.OpenMoney(null)));
            Assert.AreEqual("PricesTabBody Yours", Does(stage, () => hud.OpenPrices(TacSimPricesSection.Yours)));
            Assert.AreEqual("PricesTabBody Yours", Does(stage, () => hud.OpenPrices()));
            Assert.AreEqual("MoneyTabBody Overview", Does(stage, () => stage.PressNamed(TacSimTerminal.CreditsName)), "the credits in the head");
            Assert.AreEqual("MoneyTabBody Vaults", Does(stage, () => stage.PressNamed("Side_Vaults")));
            // A good goes to the Exchange, as before.
            Assert.AreEqual("ExchangeTabBody", Does(stage, () => hud.JumpFromHistoryToExchange("metals")));
            CollectionAssert.IsEmpty(stage.Server.Commands.Where(line => !line.StartsWith("+quest/")), "a way in sends nothing");
        });

        [Test]
        public void TheCredits_AreUnderlinedUnderTheMouseAlone() => With((stage, _, __) =>
        {
            stage.Hud.OpenMoney();
            var link = Part<RectTransform>(stage, TacSimTerminal.CreditsName);
            var line = (RectTransform)link.Find("Underline");
            var credits = stage.Hud.Terminal.CreditsText.rectTransform;
            Assert.AreEqual((credits.offsetMin.x, credits.offsetMax.x), (link.offsetMin.x, link.offsetMax.x));
            Assert.IsFalse(line.gameObject.activeSelf);
            link.GetComponent<TacSimLogTouch>().OnPointerEnter(null);
            Assert.IsTrue(line.gameObject.activeSelf);
            Assert.AreEqual(TacSimPalette.Green, stage.Hud.Terminal.CreditsText.color, "they stay green");
            link.GetComponent<TacSimLogTouch>().OnPointerExit(null);
            Assert.IsFalse(line.gameObject.activeSelf);
        });

        [Test]
        public void Esc_ClosesTheListFirst_AndThenTheWindow() => With((stage, money, prices) =>
        {
            foreach (var (open, page) in new (Action, DeskStandIn)[] { (() => stage.Hud.OpenMoney(), money["Overview"]), (() => stage.Hud.OpenPrices(), prices["Prices"]) })
            {
                open();
                page.IsOpen = true;
                stage.Hud.LeaveTradeTerminal();
                Assert.AreEqual((false, true), (page.IsOpen, stage.Hud.IsTradePanelOpen));
                stage.Hud.LeaveTradeTerminal();
                Assert.IsFalse(stage.Hud.IsTradePanelOpen);
                // A list closes with its tab, with the help and with the window.
                foreach (var leaves in new Action[] { () => stage.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs), () => stage.PressNamed(TacSimTerminal.HelpName), stage.Hud.CloseTradeTerminal })
                {
                    open();
                    page.IsOpen = true;
                    leaves();
                    Assert.IsFalse(page.IsOpen);
                }
            }
        });

        [Test]
        public void AFirstPress_DoesNotLiveOn_BehindAnotherTab() => With((stage, _, __) =>
        {
            var act = new TacSimAct { Id = "hold:16:release", Label = "Release", Command = "@hold/release #16", Names = "gives 150 cr back" };
            foreach (var leaves in new Action[] { () => stage.PressNamed("TradeTab_Jobs"), () => stage.PressNamed(TacSimTerminal.HelpName), stage.Hud.CloseTradeTerminal })
            {
                stage.Hud.OpenMoney();
                ScreenStage.AMoment();
                stage.Hud.Money.Acts.Press(act);
                Assert.IsTrue(stage.Hud.Money.Acts.IsArmed(act));
                leaves();
                Assert.IsFalse(stage.Hud.Money.Acts.IsArmed(act));
                stage.Hud.CloseTradeTerminal();
            }
            CollectionAssert.DoesNotContain(stage.Server.Commands, act.Command);
        });

        [Test]
        public void OnlyTheOpenPageIsShown_Followed_AndAskedAgain() => With((stage, money, prices) =>
        {
            string Shown() => string.Join(" ", money.Concat(prices).Where(page => page.Value.IsShown).Select(page => page.Key));
            Assert.AreEqual(string.Empty, Shown());
            foreach (var (open, name, page) in new (Action, string, DeskStandIn)[] { (() => stage.Hud.OpenMoney(TacSimMoneySection.Accounts), "Accounts", money["Accounts"]), (() => stage.Hud.OpenPrices(TacSimPricesSection.Lots), "Lots", prices["Lots"]) })
            {
                open();
                stage.Pass(ScreenStage.SettleMs);
                Assert.AreEqual(name, Shown());
                typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage.Hud, null);
                Assert.AreEqual(1, page.Follows);
                int asks = page.Asks;
                stage.PressNamed(TacSimTerminal.RefreshName);
                Assert.AreEqual(asks + 1, page.Asks);
                // The board is another one: names, money and prices of both come from it.
                int draws = page.Draws;
                stage.Server.Change("port.trade/listings");
                stage.Pass(ScreenStage.SettleMs);
                Assert.Greater(page.Draws, draws);
            }
            stage.Hud.CloseTradeTerminal();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(string.Empty, Shown());
        });

        /// <summary>The older body is not built up behind the new one, and asks for nothing.</summary>
        [Test]
        public void TheOlderTabAsksForNothing_OnceThePricesStand() => With((stage, _, __) =>
        {
            stage.Server.Asked.Clear();
            stage.Hud.OpenPrices();
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.IsEmpty(stage.Server.Asked.Where(ask => ask.Contains("market_history") || ask.Contains("my_listings")));
        });

        [Test]
        public void TheServersWords_AndAnotherRoom_ReachBothTabs() => With((stage, _, __) =>
        {
            int rooms = 0;
            foreach (var tab in new[] { stage.Hud.Money, stage.Hud.Prices })
            {
                tab.OnRoom += () => rooms++;
                tab.Refusals.Later(line => line.StartsWith("Number 7") ? "seven" : null);
            }
            stage.Game.SimulateServerSystemLineForTests("Number 7 is off.");
            stage.Game.SimulateServerSystemLineForTests("Number 7 is off, says somebody.", playerText: true);
            foreach (var tab in new[] { stage.Hud.Money, stage.Hud.Prices }) Assert.AreEqual("Number 7 is off.", tab.Refusals.LateOf("seven"));
            var room = stage.Parts["rooms"]["exchange"].Clone();
            room["id"] = JsonNode.FromString("#911");
            stage.Tell("room", room);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(2, rooms);
        });

        [Test]
        public void AnotherCharacter_FindsNothingOfTheLastOne() => With((stage, money, prices) =>
        {
            stage.Hud.OpenPrices(TacSimPricesSection.Lots);
            stage.Hud.OpenMoney(TacSimMoneySection.Vaults);
            stage.Hud.ResetSessionState();
            Assert.AreEqual(("Overview", "Prices"), (stage.Hud.Money.OpenSection, stage.Hud.Prices.OpenSection));
            Assert.IsTrue(money.Values.Concat(prices.Values).All(page => page.Resets == 1 && !page.IsShown));
        });

        [Test]
        public void TheSidebars_NameTheirSections() => With((stage, _, __) =>
        {
            stage.Hud.OpenMoney();
            Assert.AreEqual("[Overview]\nAccounts\nSignatures\nContracts\nDebts\nThings and loans\nVaults", stage.Hud.Money.Host.Side.Shown);
            stage.Hud.OpenPrices();
            Assert.AreEqual("Yours\n[Prices]\nLots\nPost an offer", stage.Hud.Prices.Host.Side.Shown);
        });
    }
}
