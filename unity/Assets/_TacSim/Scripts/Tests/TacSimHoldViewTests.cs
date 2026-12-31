using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The hold as a view of the Exchange, on a client that plays against the recorded server: what each lot says, that a sale goes out once, and
    /// that nothing but two presses, a moment apart and for the same thing, sells all of it.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimHoldViewTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Fittings = "+market/sell 18=all", Ice = "+market/sell 31=all", Carbon = "+market/sell 3=all";

        private static void With(string id, Action<ScreenStage> before, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            var with = new ScreenPicture { Id = picture.Id, Room = picture.Room, At = picture.At, Go = picture.Go, Before = picture.Before + before };
            using var stage = new ScreenStage(with);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in with.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            stage.Server.Commands.Clear();
            Moment(stage);
            check(stage);
        }

        /// <summary>At the Exchange of Ceres with the four lots of the board: three of them sell here.</summary>
        private static void InHold(Action<ScreenStage> check) => With("trade-hold", null, check);

        /// <summary>A second goes by, and the client draws what is new, as at the end of each frame.</summary>
        private static void Moment(ScreenStage stage, int times = 1)
        {
            for (int i = 0; i < times; i++)
            {
                ScreenStage.AMoment();
                stage.Pass(ScreenStage.SettleMs);
                stage.Hud.HoldView.List.Follow();
                stage.Hud.HoldView.Follow();
            }
        }

        /// <summary>So many frames go by, a sixtieth of a second each, and nothing else.</summary>
        private static void Frames(int count) => typeof(UnityEngine.Time).GetProperty(nameof(UnityEngine.Time.frameCount)).GetSetMethod(true).Invoke(null, new object[] { UnityEngine.Time.frameCount + count });

        private static JsonNode TradeFrame(ScreenStage stage) => stage.Server.Frames["port.trade"];

        private static void HoldIsNow(ScreenStage stage, params JsonNode[] lots)
        {
            FullHoldFeed.Load(TradeFrame(stage), 200, lots);
            stage.Server.Change("port.trade/ship");
            Moment(stage);
        }

        private static List<string> Sales(ScreenStage stage) => stage.Server.Commands.Where(TacSimTradeActs.IsTrade).ToList();
        private static string All(ScreenStage stage) => stage.Hud.HoldView.SellAll.Says;
        private static void PressAll(ScreenStage stage) => stage.Hud.HoldView.SellAll.Button.onClick.Invoke();
        private static string Words(ScreenStage stage) => stage.Hud.HoldView.Words.Replace("\n", " ");
        private static string Row(ScreenStage stage, string good) => stage.Hud.HoldView.List.Table.Shown.Single(row => row.Contains(good)).Replace(" | ", " ").Replace(" / ", " ");

        private static TacSimKitButton Button(ScreenStage stage, string good, bool all) => stage.Hud.HoldView.ButtonOf(good, all);

        /// <summary>The words of the two buttons of a lot.</summary>
        private static string Buttons(ScreenStage stage, string good) => string.Join("|", new[] { false, true }.Select(all => Button(stage, good, all)).Where(button => button != null).Select(button => $"{button.Says}{(button.Button.interactable ? "" : " off")}"));

        private static string Shown(ScreenStage stage) => string.Join(",", stage.Hud.HoldView.List.Table.Shown.Count);

        // ---- What it shows ------------------------------------------------------------------------------------

        [Test]
        public void ARowForEachLot_WithWhatItBringsAndWhoElseBuysIt() => InHold(stage =>
        {
            StringAssert.Contains("20 t 520 cr 600 cr +1,200 cr you get about 11,600 cr no other buyer in the bulletin", Row(stage, "yard fittings"));
            StringAssert.Contains("10 t 100 cr 97 cr −30 cr you get about 970 cr", Row(stage, "water ice"));
            StringAssert.Contains("18 t not known 50 cr you get about 900 cr", Row(stage, "carbon ore"));
            StringAssert.Contains("3 t 200 cr no buyer here Aitken 270 cr, takes 800 Stickney 280 cr, takes 2,142", Row(stage, "metal concentrate"));
            Assert.AreEqual("Sell 1|Sell all", Buttons(stage, "volatiles"));
            Assert.AreEqual("", Buttons(stage, "metals"));
            Assert.AreEqual("Sell all 3 lots +13,470 cr", All(stage));
            StringAssert.Contains(FullHoldFeed.StaysAboard, Words(stage), "the words of the server, whole");
            StringAssert.Contains("Gain is what you keep after the Co-op's share, less what you paid.", Words(stage));
        });

        [Test]
        public void EveryNoteStandsWithItsLot() => With("trade-hold-crowded", null, stage =>
        {
            foreach (var (good, says) in new[]
            {
                ("yard fittings", "5 t going out"), ("metal concentrate", "for the quest: sell it at Stickney Yards"), ("metal ore", "for the quest: for the works"), ("metal ore", "takes 24 t"),
                ("carbon ore", "the quest sells it here"), ("carbon ore", "partly mined"), ("structural alloy", "Ceres Freeport does not let you trade this good, so nothing was sold."), ("strategic ore", FullHoldFeed.TooManySales),
                ("water ice", "6 t loose"), ("autocannon", "sold one at a time"), ("survey rover", "a find is sold by itself"), ("star iron", "a sealed lot"), ("boot clay", "sold, and still in the hold"), ("anti-armor", "no buyer here"),
            }) StringAssert.Contains(says, Row(stage, good));
            StringAssert.DoesNotContain("no buyer here", Row(stage, "star iron"), "nobody says so of what is not loose");
            CollectionAssert.AreEqual(new[] { "Sell 1|Sell 24", "Sell 1 off|Sell all off", "Sell 1 off|Sell all off", "Sell 1|Sell 6", "Sell 1", "Sell 1", "", "" },
                new[] { "metal_ore", "structural_alloys", "strategic_ore", "volatiles", "tacsim.part.weapon.autocannon_30", "survey_rover", "star_iron_ore", "boot_clay_ore" }.Select(good => Buttons(stage, good)));
            // The quest is said in words, and marked. Nothing else is.
            CollectionAssert.AreEquivalent(new[] { "HoldRow_metals", "HoldRow_metal_ore", "HoldRow_carbon_ore" },
                stage.Hud.GetComponentsInChildren<Image>().Where(image => image.name == "Diamond" && image.transform.parent.name.StartsWith(TacSimHoldView.RowName)).Select(image => image.transform.parent.name));
            StringAssert.StartsWith("Sell all 4 lots", All(stage));
            foreach (string never in new[] { "weapon", "best", "he " , "tacsim." }) StringAssert.DoesNotContain($" {never}", Words(stage));
        });

        [Test]
        public void AnOpenShopHidesNothingOfTheHold() => InHold(stage =>
        {
            string whole = Words(stage);
            foreach (string shop in stage.Hud.Trade.Shops.Select(shop => shop.Id))
            {
                stage.PressNamed("ExchangeFilter_ForSale");
                stage.Hud.ShowShop(shop);
                stage.PressNamed("ExchangeFilter_InHold");
                Assert.AreEqual((shop, whole), (stage.Hud.Trade.OpenShopId, Words(stage)));
            }
        });

        // ---- One lot ------------------------------------------------------------------------------------------

        [TestCase(false, "+market/sell 31=1")]
        [TestCase(true, Ice)]
        public void ALotIsSoldOnOnePress_AndOnce(bool all, string line) => InHold(stage =>
        {
            var button = Button(stage, "volatiles", all);
            button.Button.onClick.Invoke();
            button.Button.onClick.Invoke();
            Assert.AreEqual("Sent off|Sent off", Buttons(stage, "volatiles"), "the other button sells the same lot");
            Button(stage, "volatiles", !all).Button.onClick.Invoke();
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            stage.Hud.SendTrade("+market/sell 31=5");
            stage.Hud.Exchange.Pick(TacSimTradeView.InHold);
            Assert.AreEqual("Sell 1|Sell all", Buttons(stage, "industrial_parts"), "another lot is another trade");
            Assert.IsFalse(stage.Hud.HoldView.SellAll.Button.interactable, "all of it would sell this lot again");
            stage.Server.Pass(1);
            CollectionAssert.AreEqual(new[] { line }, Sales(stage));
            Moment(stage, 3);
            Assert.AreEqual("Sell 1|Sell all", Buttons(stage, "volatiles"), "the board and the hold were read again");
        });

        /// <summary>The line says `all` whatever the amount is, and the button has no price. So what it sells is told by the amount alone.</summary>
        [TestCase(60, 20, 60, 40, "Sell 20", "Sell 40")]
        [TestCase(10, 400, 18, 400, "Sell all", "Sell all")]
        public void WhenTheAmountChangesWhileTheMouseIsDownNothingGoes(int held, int takes, int heldThen, int takesThen, string read, string readsThen) => InHold(stage =>
        {
            JsonNode Lot(int tonnes, int wanted) => FullHoldFeed.Held("volatiles", tonnes, 10_000, FullHoldFeed.Bid(31, 9_700, wanted));
            void Clicks(Action meanwhile)
            {
                var button = Button(stage, "volatiles", true).Button;
                var touch = button.GetComponent<TacSimKitTouch>();
                touch.OnPointerDown(null);
                meanwhile?.Invoke();
                touch.OnPointerUp(null);
                button.onClick.Invoke();
                stage.Server.Pass(1);
            }
            HoldIsNow(stage, Lot(held, takes));
            Assert.AreEqual($"Sell 1|{read}", Buttons(stage, "volatiles"));
            Clicks(() => HoldIsNow(stage, Lot(heldThen, takesThen)));
            Assert.AreEqual($"Sell 1|{readsThen}", Buttons(stage, "volatiles"));
            CollectionAssert.IsEmpty(Sales(stage));
            Clicks(() => HoldIsNow(stage, Lot(heldThen, takesThen)));
            CollectionAssert.AreEqual(new[] { Ice }, Sales(stage), "an answer that says the same stops no sale");
        });

        [Test]
        public void ALotThatWantedHasSoldInPartGoesOutFromNoOtherWindow() => InHold(stage =>
        {
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            stage.Hud.SendTrade("+market/sell 18=20");
            stage.Hud.Exchange.Pick(TacSimTradeView.InHold);
            Assert.AreEqual("Sent off|Sent off", Buttons(stage, "industrial_parts"));
            Button(stage, "industrial_parts", true).Button.onClick.Invoke();
            typeof(TacSimHudController).GetMethod("Sell", Hidden).Invoke(stage.Hud, new object[] { stage.Hud.HoldView.Rows[0].Bid, 20, true });
            stage.Server.Pass(1);
            CollectionAssert.AreEqual(new[] { "+market/sell 18=20" }, Sales(stage), "the cargo window sells through the same gate");
        });

        [Test]
        public void WhatTheServerRefusesStandsUnderItsLot_UntilTheNextPress() => InHold(stage =>
        {
            Button(stage, "volatiles", true).Button.onClick.Invoke();
            stage.Tell("sys", QuestFrames.Refusal("The law of Ceres Freeport forbids it, so nothing was sold."));
            stage.Server.Pass(0);
            StringAssert.Contains("The law of Ceres Freeport forbids it, so nothing was sold.", Row(stage, "water ice"));
            StringAssert.DoesNotContain("forbids", Row(stage, "yard fittings"));
            Moment(stage, 3);
            Button(stage, "industrial_parts", false).Button.onClick.Invoke();
            StringAssert.DoesNotContain("forbids", Words(stage));
        });

        [Test]
        public void WhenARowIsGoneTheNextOneUnderTheMouseTakesNoPressForAMoment() => InHold(stage =>
        {
            Button(stage, "industrial_parts", true).Button.onClick.Invoke();
            FullHoldFeed.Load(TradeFrame(stage), 200, FullHoldFeed.FourLots().Skip(1).ToArray());
            stage.Server.Change("port.trade/ship");
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsNull(Button(stage, "industrial_parts", true));
            Button(stage, "volatiles", true).Button.onClick.Invoke();
            stage.Server.Pass(1);
            CollectionAssert.AreEqual(new[] { Fittings }, Sales(stage), "a double click sells no second lot");
            Moment(stage);
            Button(stage, "volatiles", true).Button.onClick.Invoke();
            stage.Server.Pass(1);
            CollectionAssert.AreEqual(new[] { Fittings, Ice }, Sales(stage));
        });

        // ---- All of it ----------------------------------------------------------------------------------------

        [Test]
        public void AllOfItTakesTwoPresses_AndADoubleClickIsOne() => InHold(stage =>
        {
            var before = (stage.Hud.HoldView.SellAll.Root.anchoredPosition, stage.Hud.HoldView.SellAll.Root.sizeDelta);
            for (int press = 0; press < 4; press++)
            {
                PressAll(stage);
                Assert.AreEqual("Confirm sell all (3) +13,470 cr", All(stage), "four clicks at once ask, and sell nothing");
            }
            Assert.AreEqual(before, (stage.Hud.HoldView.SellAll.Root.anchoredPosition, stage.Hud.HoldView.SellAll.Root.sizeDelta), "the button stands still");
            StringAssert.Contains("Press again to send: sells 20 t of yard fittings, 10 t of water ice and 18 t of carbon ore here. You get about 13,470 cr. The metal concentrate stays aboard.", Words(stage));
            CollectionAssert.IsEmpty(Sales(stage));
            Moment(stage);
            Assert.AreEqual("Confirm sell all (3) +13,470 cr", All(stage), "it still waits");
            PressAll(stage);
            Assert.AreEqual("Selling 1 of 3 lots...", All(stage));
            stage.Server.Pass(1);
            CollectionAssert.AreEqual(new[] { Fittings }, Sales(stage), "one after another");
        });

        [Test]
        public void TheWaitForTheSecondPressEndsByItself() => InHold(stage =>
        {
            PressAll(stage);
            Moment(stage, 9);
            Assert.AreEqual("Sell all 3 lots +13,470 cr", All(stage));
            PressAll(stage);
            Assert.AreEqual("Confirm sell all (3) +13,470 cr", All(stage));
            CollectionAssert.IsEmpty(Sales(stage));
        });

        private static void Armed(ScreenStage stage)
        {
            PressAll(stage);
            Assert.AreEqual(TacSimKitState.Armed, stage.Hud.HoldView.SellAll.State);
            Moment(stage);
        }

        private static readonly (string Name, Action<ScreenStage> Do)[] Changes =
        {
            ("another price", stage => HoldIsNow(stage, FullHoldFeed.FourLots().Select((lot, at) => at != 0 ? lot : FullHoldFeed.Held("industrial_parts", 20, 52_000, FullHoldFeed.Bid(18, 59_900, 5_166))).ToArray())),
            ("another bid of the same price", stage => HoldIsNow(stage, FullHoldFeed.FourLots().Select((lot, at) => at != 0 ? lot : FullHoldFeed.Held("industrial_parts", 20, 52_000, FullHoldFeed.Bid(19, 60_000, 5_166))).ToArray())),
            ("less aboard", stage => HoldIsNow(stage, FullHoldFeed.FourLots().Skip(1).ToArray())),
            ("a lot that came", stage => HoldIsNow(stage, FullHoldFeed.FourLots().Append(FullHoldFeed.Held("star_iron_ore", 4, null)).ToArray())),
            ("a quest that wants the ore elsewhere", stage =>
            {
                stage.Push("tacsim.quests", JsonNode.Parse(@"{""schema"":1,""available"":[],""completed"":[],""active"":[{""key"":""a"",""title"":""A"",""checkpoints"":[{""id"":""s"",""title"":""S"",""checked"":false,""live_ready"":false,
                    ""objective"":{""kind"":""trade"",""origin"":""ceres"",""destination"":""stickney"",""commodity"":""carbon_ore"",""quantity"":1}}]}]}"));
                Moment(stage);
            }),
            ("the ship that is cleared to leave", stage =>
            {
                TradeFrame(stage)["ship"]["voyage"] = JsonNode.Parse(@"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}");
                stage.Server.Change("port.trade/ship");
                Moment(stage);
            }),
            ("a wreck", stage => { stage.Game.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }")); Moment(stage); }),
            ("another view and back", stage => { stage.Hud.Exchange.Pick(TacSimTradeView.ForSale); stage.Hud.Exchange.Pick(TacSimTradeView.InHold); Moment(stage); }),
            ("a window over it", stage =>
            {
                ((RectTransform)stage.Hud.Terminal.Root.transform.parent).sizeDelta = new Vector2(1600f, 900f);
                foreach (bool open in new[] { true, false })
                {
                    stage.Hud.InventoryModal.SetOpen(open);
                    typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);
                    Assert.AreEqual(!open, stage.Hud.Terminal.IsSeen);
                    Moment(stage);
                }
            }),
            ("the window that closed", stage => { stage.Hud.CloseTradeTerminal(); stage.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.InHold); Moment(stage); }),
            ("a lost connection", stage => { stage.SetConnection(MushWsConnectionState.Reconnecting, 5.0); Moment(stage); }),
        };

        private static IEnumerable<string> ChangeNames => Changes.Select(one => one.Name);

        [TestCaseSource(nameof(ChangeNames))]
        public void ASecondPressForSomethingElseSellsNothing(string change) => InHold(stage =>
        {
            Armed(stage);
            Changes.Single(one => one.Name == change).Do(stage);
            Assert.AreNotEqual(TacSimKitState.Armed, stage.Hud.HoldView.SellAll.State);
            PressAll(stage);
            stage.Server.Pass(1);
            CollectionAssert.IsEmpty(Sales(stage));
        });

        /// <summary>The button was drawn before, and says what is no longer so.</summary>
        [Test]
        public void ThePressItselfLooksOnceMore_BeforeAllOfItIsSold()
        {
            foreach (var change in new Action<ScreenStage>[]
            {
                stage => stage.Hud.Trade.CargoLots[0].BidHere.UnitPriceMinor = 100,
                stage => stage.Hud.Trade.CargoLots[0].HandingOverQuantity = 3,
                stage => stage.Hud.Trade.CargoLots[0].BidHere.ListingId = 19,
                stage => stage.Hud.Trade.CargoLots[1].SaleBlockedText = "No.",
                stage => stage.Game.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }")),
            })
                InHold(stage =>
                {
                    Armed(stage);
                    change(stage);
                    PressAll(stage);
                    stage.Server.Pass(1);
                    CollectionAssert.IsEmpty(Sales(stage));
                    Assert.AreEqual((false, false), (stage.Hud.BatchQueue.IsInFlight, stage.Hud.HoldView.SellAll.State == TacSimKitState.Armed));
                });
            InHold(stage =>
            {
                stage.Game.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                Button(stage, "volatiles", true).Button.onClick.Invoke();
                stage.Server.Pass(1);
                CollectionAssert.IsEmpty(Sales(stage));
            });
        }

        [Test]
        public void HoweverOftenThePlayerClicksInARow_NothingIsSold() => InHold(stage =>
        {
            for (int press = 0; press < 12; press++)
            {
                PressAll(stage);
                Frames(20);
            }
            Assert.AreEqual(TacSimKitState.Armed, stage.Hud.HoldView.SellAll.State);
            CollectionAssert.IsEmpty(Sales(stage));
            Frames(20);
            PressAll(stage);
            stage.Server.Pass(1);
            CollectionAssert.AreEqual(new[] { Fittings }, Sales(stage));
        });

        [Test]
        public void ForOneLotThereIsNoSaleOfAll_AndWhatStandsInItsPlaceTakesNoPressForAMoment() => InHold(stage =>
        {
            FullHoldFeed.Load(TradeFrame(stage), 200, FullHoldFeed.FourLots().Skip(2).ToArray());
            stage.Server.Change("port.trade/ship");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("", All(stage));
            stage.PressNamed(TacSimHoldView.CargoName);
            Assert.IsFalse(stage.Hud.InventoryModal.IsOpen);
            Moment(stage);
            stage.PressNamed(TacSimHoldView.CargoName);
            Assert.IsTrue(stage.Hud.InventoryModal.IsOpen);
        });

        [Test]
        public void TheWayOutOfTheWholeHoldLetsNoneOutTwice() => InHold(stage =>
        {
            var sales = new Dictionary<string, TacSimBatchCommandQueue.HoldSale> { [Fittings] = new TacSimBatchCommandQueue.HoldSale { Good = "industrial_parts", Label = "a" }, [Ice] = new TacSimBatchCommandQueue.HoldSale { Good = "volatiles", Label = "b" } };
            Button(stage, "volatiles", false).Button.onClick.Invoke();
            stage.Hud.SellWholeHold($"{Fittings}\n{Ice}", sales, _ => { });
            Assert.IsFalse(stage.Hud.BatchQueue.IsInFlight, "one of them is on its way");
            Moment(stage, 3);
            for (int press = 0; press < 2; press++) stage.Hud.SellWholeHold($"{Fittings}\n{Ice}", sales, _ => { });
            Assert.AreEqual(2, stage.Hud.BatchQueue.CommandsForTests.Count());
        });

        [Test]
        public void ADoubleClickIsOneAlsoWhereTheLineOverTheFootHidesRows() => With("trade-hold-crowded", null, stage =>
        {
            for (int press = 0; press < 3; press++) PressAll(stage);
            Assert.AreEqual(TacSimKitState.Armed, stage.Hud.HoldView.SellAll.State);
            CollectionAssert.IsEmpty(Sales(stage));
        });

        [Test]
        public void AFeedThatSaysTheSameLeavesTheFirstPress() => InHold(stage =>
        {
            Armed(stage);
            HoldIsNow(stage, FullHoldFeed.FourLots());
            Assert.AreEqual(TacSimKitState.Armed, stage.Hud.HoldView.SellAll.State);
        });

        private static void Sell(ScreenStage stage)
        {
            Armed(stage);
            PressAll(stage);
            Moment(stage);
        }

        [Test]
        public void EachLotGoesWhenTheOneBeforeItIsSold_AndTheEndStandsThere() => InHold(stage =>
        {
            Sell(stage);
            StringAssert.Contains("The hold is being sold. No other sale goes out until that is over.", Words(stage));
            StringAssert.Contains("If this window closes, the rest stays aboard.", Words(stage));
            Assert.AreEqual("Sell 1 off|Sell all off", Buttons(stage, "volatiles"), "off, and not sent: nobody has sold it yet");
            Button(stage, "volatiles", true).Button.onClick.Invoke();
            var lots = FullHoldFeed.FourLots();
            HoldIsNow(stage, lots.Skip(1).ToArray());
            CollectionAssert.AreEqual(new[] { Fittings, Ice }, Sales(stage));
            Assert.AreEqual("Selling 2 of 3 lots...", All(stage));
            HoldIsNow(stage, lots.Skip(2).ToArray());
            Assert.AreEqual("Selling 3 of 3 lots...", All(stage), "it counts lots, and one is left with a bid");
            TradeFrame(stage)["ship"]["stowage"]["sales"] = JsonNode.Parse(@"[{""id"":901,""net_minor"":1160000},{""id"":902,""net_minor"":97000},{""id"":903,""net_minor"":90000}]");
            HoldIsNow(stage, lots.Skip(3).ToArray());
            CollectionAssert.AreEqual(new[] { Fittings, Ice, Carbon }, Sales(stage));
            StringAssert.Contains("All 3 lots are sold.", Words(stage));
            Assert.AreEqual("", All(stage), "one lot is left, and nobody buys it");
            Moment(stage, 3);
            HoldIsNow(stage, FullHoldFeed.FourLots());
            Moment(stage);
            StringAssert.Contains("All 3 lots are sold.", Words(stage), "until the next trade");
            Button(stage, "volatiles", false).Button.onClick.Invoke();
            StringAssert.DoesNotContain("All 3 lots are sold.", Words(stage));
        });

        [Test]
        public void ALotThatCannotGoOutIsLeftOut_AndTheOthersGoOn() => InHold(stage =>
        {
            Sell(stage);
            var lots = FullHoldFeed.FourLots();
            lots[1] = FullHoldFeed.Held("volatiles", 10, 10_000, FullHoldFeed.Bid(31, 9_700, 400, "The law of Ceres Freeport forbids it, so nothing was sold."));
            HoldIsNow(stage, lots.Skip(1).ToArray());
            CollectionAssert.AreEqual(new[] { Fittings, Carbon }, Sales(stage));
            Assert.AreEqual("Selling 3 of 3 lots...", All(stage));
            HoldIsNow(stage, lots[1], lots[3]);
            StringAssert.Contains("Not sold: water ice. The law of Ceres Freeport forbids it, so nothing was sold.", Words(stage));
            Assert.IsFalse(stage.Hud.BatchQueue.IsInFlight);
        });

        [Test]
        public void WhenTheWindowClosesTheRestStaysAboard_AndTheNextTimeNothingOfItStandsThere() => InHold(stage =>
        {
            Sell(stage);
            stage.Hud.CloseTradeTerminal();
            HoldIsNow(stage, FullHoldFeed.FourLots().Skip(1).ToArray());
            CollectionAssert.AreEqual(new[] { Fittings }, Sales(stage));
            stage.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.InHold);
            Moment(stage, 3);
            StringAssert.StartsWith("Sell all 2 lots", All(stage));
            StringAssert.DoesNotContain("went out", Words(stage));
        });

        [Test]
        public void TheWordsOfARunThatIsOverGoWithTheWindow() => InHold(stage =>
        {
            Sell(stage);
            stage.Hud.BatchQueue.Stop("The game did not answer.");
            stage.Hud.HoldView.Follow();
            StringAssert.Contains("The game did not answer. 1 of 3 went out.", Words(stage), "no answer has come since");
            // The engine calls it when the window goes off.
            foreach (var frame in stage.Hud.Terminal.Root.GetComponents<TacSimHoldFrame>()) frame.OnDisable();
            stage.Hud.DrawTerminal();
            StringAssert.DoesNotContain("went out", Words(stage));
        });

        [Test]
        public void TheRunGoesOnUnderTheCargoWindow() => InHold(stage =>
        {
            Sell(stage);
            stage.PressNamed(TacSimHoldView.CargoName);
            Assert.IsTrue(stage.Hud.InventoryModal.IsOpen && stage.Hud.Terminal.IsOpen, "nothing closes");
            HoldIsNow(stage, FullHoldFeed.FourLots().Skip(1).ToArray());
            CollectionAssert.AreEqual(new[] { Fittings, Ice }, Sales(stage));
            Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
            Assert.IsTrue(stage.Hud.Terminal.IsOpen && stage.Hud.BatchQueue.IsInFlight);
        });

        [Test]
        public void ARunThatHasToWaitSaysSo_AndTheHoldIsReadAgain() => With("trade-hold-waits", null, stage =>
        {
            StringAssert.Contains("Waiting: too many sales are open. It goes on by itself.", Words(stage));
            StringAssert.DoesNotContain(FullHoldFeed.TooManySales, Words(stage), "once is enough");
            Assert.AreEqual("Selling 2 of 3 lots...", All(stage));
        });

        [Test]
        public void ALotThatHasToWaitIsReadAgainEachFewSeconds_WhileItIsSeen() => InHold(stage =>
        {
            JsonNode[] Lots(string blocked) => new[] { FullHoldFeed.Held("volatiles", 10, 10_000, FullHoldFeed.Bid(31, 9_700, 400, blocked, waits: blocked != null)), FullHoldFeed.Held("carbon_ore", 18, null, FullHoldFeed.Bid(3, 5_000, 120)) };
            HoldIsNow(stage, Lots(FullHoldFeed.TooManySales));
            Assert.AreEqual("Sell 1 off|Sell all off", Buttons(stage, "volatiles"));
            StringAssert.StartsWith("Sell all 2 lots", All(stage), "the run waits by itself");
            int Asked() => stage.Server.Asked.Count(ask => ask == @"port.trade {""sections"":[""ship""]}");
            int before = Asked();
            FullHoldFeed.Load(TradeFrame(stage), 200, Lots(null));
            Moment(stage, 3);
            Assert.AreEqual(before, Asked());
            Moment(stage, 4);
            Assert.AreEqual(before + 1, Asked(), "no hint tells of it");
            Assert.AreEqual("Sell 1|Sell all", Buttons(stage, "volatiles"));
            Moment(stage, 12);
            Assert.AreEqual(before + 1, Asked());
            HoldIsNow(stage, Lots(FullHoldFeed.TooManySales));
            stage.Hud.CloseTradeTerminal();
            before = Asked();
            Moment(stage, 12);
            Assert.AreEqual(before, Asked(), "nobody looks");
        });

        [Test]
        public void TheRefitCanBeginWithASaleOfAll() => InHold(stage =>
        {
            stage.Push("tacsim.quests", QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Refit, 0) }));
            Moment(stage);
            StringAssert.StartsWith("Sell all 3 lots", All(stage));
        });

        // ---- The search ---------------------------------------------------------------------------------------

        [Test]
        public void ASearchHidesRows_AndTheSaleOfAllStaysWhatItIs() => InHold(stage =>
        {
            stage.Hud.Exchange.Find("ORE");
            Assert.AreEqual("1", Shown(stage));
            StringAssert.Contains("3 lots do not match \"ORE\". [Show all]", Words(stage));
            Assert.AreEqual("Sell all 3 lots +13,470 cr", All(stage));
            stage.Hud.Exchange.Find("moonbeams");
            StringAssert.Contains("No lot matches \"moonbeams\".", Words(stage));
            Moment(stage);
            stage.Hud.GetComponentsInChildren<Button>().Single(button => button.name == "ListEmptyAct").onClick.Invoke();
            Assert.AreEqual(("4", ""), (Shown(stage), stage.Hud.Exchange.Search));
            stage.Hud.Exchange.Find("ice");
            Moment(stage);
            stage.PressNamed(TacSimHoldView.ShowAllName);
            Assert.AreEqual(("4", ""), (Shown(stage), stage.Hud.Exchange.Search));
        });

        /// <summary>The search is one for all views, so what the history puts there has to find the good in each of them.</summary>
        [TestCase("metal_ore")]
        [TestCase("industrial_parts")]
        [TestCase("volatiles")]
        public void TheGoodOfTheHistoryIsFoundInEveryView_ByItsName(string good) => With("trade-hold-crowded", null, stage =>
        {
            string name = stage.Hud.HoldView.Rows.Single(row => row.Good == good).Name;
            typeof(TacSimEconomyPanels).GetField("_historyLiveGoodSlug", Hidden).SetValue(stage.Hud.EconomyPanels, good);
            Assert.IsTrue(stage.Hud.EconomyPanels.TriggerHistoryJumpToExchangeForTests(preferSellBids: true));
            Assert.AreEqual((TacSimTradeView.Wanted, name), (stage.Hud.Exchange.View, stage.Hud.Exchange.Search));
            stage.Hud.Exchange.Pick(TacSimTradeView.InHold);
            Assert.AreEqual("1", Shown(stage));
            // Who types the code finds it as well, as on the board.
            stage.Hud.Exchange.Find(good);
            Assert.AreEqual("1", Shown(stage));
        });

        /// <summary>The names of the ports are as long as they are, and the column is narrow at 1600.</summary>
        [Test]
        public void WhatAQuestWantsOfALotTakesTwoLinesAtMost() => With("trade-hold-crowded", null, stage =>
        {
            // So many letters stood on one line of the real font.
            const int letters = 30;
            string note = Row(stage, "metal ore");
            StringAssert.Contains("for the quest: for the works", note);
            StringAssert.DoesNotContain("needs it", note);
            foreach (string port in TacSimReference.MarketPortIds.Select(TacSimTradeAndShipState.FormatArrivalPortDisplayName))
            {
                var text = new GameObject("Line").AddComponent<Text>();
                Assert.LessOrEqual(TacSimKitWords.Broken(text, $"for the quest: for the works at {port}", 8f * letters).Count, 2, port);
                UnityEngine.Object.DestroyImmediate(text.gameObject);
            }
        });

        // ---- Where nothing is sold ----------------------------------------------------------------------------

        private static void Aboard(Action<ScreenStage> check) => With("trade-hold-aboard", null, check);

        [Test]
        public void AboardThePlayerStepsAshoreToTrade() => Aboard(stage =>
        {
            Assert.AreEqual((TacSimTradeView.InHold, "", ""), (stage.Hud.Exchange.View, All(stage), Buttons(stage, "industrial_parts")));
            StringAssert.Contains("You are aboard. [Step ashore to trade]", Words(stage));
            StringAssert.Contains("Ceres 600 cr, takes 5,166, here", Row(stage, "yard fittings"));
            var goes = new List<string>();
            stage.Hud.OnCommandSubmitted += goes.Add;
            stage.PressNamed(TacSimHoldView.AshoreName);
            Assert.Throws<InvalidOperationException>(() => stage.PressNamed(TacSimHoldView.AshoreName), "it goes once");
            CollectionAssert.AreEqual(new[] { "+ship/leave" }, goes);
        });

        [Test]
        public void NobodyStepsOutOfAWreck() => Aboard(stage =>
        {
            stage.Game.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
            Moment(stage);
            StringAssert.Contains("You are aboard. Hull wrecked. [Step ashore to trade]", Words(stage));
            Assert.Throws<InvalidOperationException>(() => stage.PressNamed(TacSimHoldView.AshoreName));
        });

        private static void ShipIs(ScreenStage stage, string port, string state, string venue)
        {
            var trade = TradeFrame(stage);
            trade["ship"]["port"] = trade["ship"]["port_name"] = port == null ? JsonNode.Null : JsonNode.FromString(port);
            trade["ship"]["docked"] = JsonNode.FromBool(port != null);
            trade["ship"]["berth_state"] = JsonNode.FromString(state);
            trade["venue"] = venue == null ? JsonNode.Null : JsonNode.FromString(venue);
            stage.Server.Change("port.trade/ship");
            Moment(stage);
        }

        [Test]
        public void ItSaysWhyNothingIsSoldHere()
        {
            InHold(stage =>
            {
                ShipIs(stage, null, "under_way", null);
                StringAssert.Contains("Sold only in a port.", Words(stage));
                StringAssert.DoesNotContain("Step ashore", Words(stage));
                Assert.AreEqual("4", Shown(stage));
            });
            InHold(stage =>
            {
                ShipIs(stage, "Stickney Yards", "docked", "ceres");
                StringAssert.Contains("The cargo lies aboard the Salt Moth at Stickney Yards.", Words(stage));
                StringAssert.Contains("Stickney 60 cr, takes 20, where the ship lies", Row(stage, "carbon ore"));
                Assert.AreEqual(("", ""), (All(stage), Buttons(stage, "volatiles")));
                ShipIs(stage, null, "under_way", "ceres");
                StringAssert.Contains("The cargo lies aboard the Salt Moth, which is in no port now.", Words(stage));
            });
            InHold(stage =>
            {
                Changes.Single(one => one.Name.Contains("cleared to leave")).Do(stage);
                StringAssert.Contains("The Salt Moth is cleared to leave, so nothing is sold out of the hold now.", Words(stage));
                StringAssert.DoesNotContain("no buyer here", Words(stage), "nobody has asked");
            });
        }

        [Test]
        public void WithoutAShipAndWithoutCargoTheWordsAreItsOwn() => InHold(stage =>
        {
            HoldIsNow(stage);
            StringAssert.Contains("The hold is empty.", Words(stage));
            StringAssert.Contains("Cargo and locker", Words(stage), "the locker can have something");
            TradeFrame(stage)["ship"]["stowage"] = JsonNode.Null;
            stage.Server.Change("port.trade/ship");
            Moment(stage);
            StringAssert.Contains("What is in the hold of the Salt Moth is not known.", Words(stage));
            TradeFrame(stage)["ship"] = JsonNode.Null;
            stage.Server.Change("port.trade/ship");
            Moment(stage);
            StringAssert.Contains("You have no ship here.", Words(stage));
            StringAssert.DoesNotContain("nothing here for you", Words(stage));
            Assert.AreEqual("", All(stage));
        });

        [Test]
        public void WhileTheHoldIsNotReadNothingIsForSale() => With("trade-hold", stage => stage.Server.Silent = true, stage =>
        {
            stage.Hud.Exchange.Pick(TacSimTradeView.InHold);
            StringAssert.Contains("Loading...", Words(stage));
            Assert.AreEqual("", All(stage));
            stage.Pass(12_000);
            StringAssert.Contains("No answer from the game.", Words(stage));
            StringAssert.DoesNotContain("empty", Words(stage));
        });

        [Test]
        public void ABulletinThatWasNotReadIsNoPortWithoutBuyers() => With("trade-hold", stage => TradeFrame(stage)["market_bulletins"] = JsonNode.Null, stage =>
            StringAssert.Contains("the bulletin was not read", Row(stage, "water ice")));

        /// <summary>One sale reads the same in every window that the terminal leads to.</summary>
        [Test]
        public void TheCargoWindowSaysWhatThePlayerGets_AsTheHoldDoes() => InHold(stage =>
        {
            StringAssert.Contains("you get about 11,600 cr", Row(stage, "yard fittings"));
            stage.Hud.InventoryModal.SetOpen(true);
            stage.Pass(ScreenStage.SettleMs);
            var says = stage.Hud.InventoryModal.GetComponentsInChildren<Text>().Select(text => text.text).ToList();
            CollectionAssert.Contains(says, "SELL 20 (+11600cr)");
            CollectionAssert.Contains(says, "SELL 10 (+970cr)");
        });

        /// <summary>The bid of the yard fittings under Wanted: its button, and whether it is on.</summary>
        private static (string Says, bool IsOn) InWanted(ScreenStage stage)
        {
            Moment(stage);
            return SaleRig.Reads(stage.Hud, 18);
        }

        [Test]
        public void WantedAndTheHoldSayTheSameOfAShipThatCannotSell() => InHold(stage =>
        {
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            stage.Hud.ShowShop(null);
            stage.Hud.Exchange.SetMax();
            Assert.AreEqual(("Sell all +11,600 cr", true), InWanted(stage));
            // The sailing plan clears her by itself, while the player stands at the market.
            JsonNode was = TradeFrame(stage)["ship"]["voyage"];
            TradeFrame(stage)["ship"]["voyage"] = JsonNode.Parse(@"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}");
            stage.Server.Change("port.trade/ship");
            Assert.AreEqual(("Cleared to leave", false), InWanted(stage));
            SaleRig.Press(stage.Hud, 18);
            stage.Hud.Exchange.Pick(TacSimTradeView.InHold);
            Moment(stage);
            StringAssert.Contains("is cleared to leave, so nothing is sold out of the hold now", Words(stage));
            Assert.AreEqual("", Buttons(stage, "industrial_parts"));
            stage.Hud.Exchange.Pick(TacSimTradeView.ForSale);
            Moment(stage);
            Assert.AreEqual(("Cleared to leave", false), SaleRig.Reads(stage.Hud, 65));
            CollectionAssert.IsEmpty(Sales(stage));

            TradeFrame(stage)["ship"]["voyage"] = was;
            stage.Server.Change("port.trade/ship");
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            Assert.AreEqual(("Sell all +11,600 cr", true), InWanted(stage));
            // No answer of the server says this one, and the window is drawn for it all the same.
            stage.Game.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
            stage.Hud.Sale.Follow();
            Assert.AreEqual(("Hull wrecked", false), SaleRig.Reads(stage.Hud, 18));
            SaleRig.Press(stage.Hud, 18);
            CollectionAssert.IsEmpty(Sales(stage));
        });

        [Test]
        public void AWreckSellsNothing_AndTheButtonSaysWhy() => InHold(stage =>
        {
            stage.Game.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
            stage.Hud.DrawTerminal();
            Assert.AreEqual("Hull wrecked", All(stage));
            Assert.IsFalse(stage.Hud.HoldView.SellAll.Button.interactable);
            StringAssert.Contains("Hull wrecked", Row(stage, "yard fittings"));
            Assert.AreEqual("", Buttons(stage, "volatiles"));
        });

        [Test]
        public void WithoutAConnectionItIsSaidOnce_AndEverySaleIsOff() => InHold(stage =>
        {
            stage.SetConnection(MushWsConnectionState.Reconnecting, 5.0);
            Moment(stage);
            Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(Words(stage), "Reconnecting. Nothing can be sent now.").Count);
            Assert.AreEqual(("Sell 1 off|Sell all off", false), (Buttons(stage, "volatiles"), stage.Hud.HoldView.SellAll.Button.interactable));
            stage.SetConnection(MushWsConnectionState.Online, 0.0);
            Moment(stage);
            Assert.AreEqual("Sell 1|Sell all", Buttons(stage, "volatiles"));
        });

        // ---- The way to a buyer -------------------------------------------------------------------------------

        [Test]
        public void EveryBuyerIsAWayToTheSailingDesk_WhereSheCanClearForIt() => InHold(stage =>
        {
            Assert.IsNull(stage.Hud.HoldView.List.Table.LinkOf("HoldRow_carbon_ore", "Ligeia 55 cr, takes 120"), "no route goes there");
            stage.Hud.HoldView.List.Table.LinkOf("HoldRow_volatiles", "Aitken 195 cr, takes 4,100").onClick.Invoke();
            Assert.AreEqual((TradeTerminalTab.Sailing, "luna"), (stage.Hud.ActiveTradeTab, stage.Hud.Trade.SelectedDestinationPort));
            CollectionAssert.IsEmpty(stage.Server.Commands);
        });

        [Test]
        public void TheLinksStayForAsLongAsThePlayerLooks() => InHold(stage =>
        {
            Moment(stage, 200);
            stage.Hud.DrawTerminal();
            Assert.IsNotNull(stage.Hud.HoldView.List.Table.LinkOf("HoldRow_volatiles", "Stickney 200 cr, takes 3,000"));
        });

        // ---- What does not live on ----------------------------------------------------------------------------

        [Test]
        public void AnotherCharacterFindsNothingOfTheOneBefore() => InHold(stage =>
        {
            Sell(stage);
            stage.Hud.BatchQueue.Stop("The game did not answer.");
            stage.Hud.ResetSessionState();
            stage.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.InHold);
            StringAssert.DoesNotContain("went out", Words(stage));
            Assert.AreNotEqual(TacSimKitState.Armed, stage.Hud.HoldView.SellAll.State);
        });

        // ---- The room -----------------------------------------------------------------------------------------

        [TestCase(1600f, 900f)]
        [TestCase(2133f, 900f)]
        [TestCase(1920f, 1080f)]
        public void NothingLiesOverAnything_AtEverySize(float width, float height) => With("trade-hold-crowded", null, stage =>
        {
            PressAll(stage);
            stage.Hud.Terminal.LayOut(new Vector2(width, height));
            stage.Hud.DrawTerminal();
            var view = stage.Hud.GetComponentsInChildren<RectTransform>().Single(one => one.name == "HoldView");
            // The callout of the quest can stand over the view.
            var size = stage.Hud.Exchange.Into.sizeDelta;
            Assert.AreEqual((size, stage.Hud.Terminal.BodyWidth), (view.sizeDelta, size.x));
            Rect At(RectTransform one) => new Rect(one.anchoredPosition.x, -one.anchoredPosition.y, one.sizeDelta.x, one.sizeDelta.y);
            Rect Stands(RectTransform one) => one.pivot == Vector2.up ? At(one) : Rect.MinMaxRect(one.offsetMin.x, -one.offsetMax.y, one.offsetMax.x, -one.offsetMin.y);
            var parts = view.Cast<Transform>().Where(one => one.gameObject.activeSelf).Select(one => (one.name, at: Stands((RectTransform)one))).ToList();
            foreach (var (name, at) in parts)
            {
                Assert.IsTrue(at.xMin >= -0.01f && at.yMin >= -0.01f && at.xMax <= size.x + 0.01f && at.yMax <= size.y + 0.01f, $"{name} at {at} in {size}");
                foreach (var other in parts.Where(one => one.name != name || !one.at.Equals(at))) Assert.IsFalse(at.Overlaps(other.at), $"{name} {at} and {other.name} {other.at}");
            }
            var all = parts.Single(one => one.name == $"{TacSimHoldView.AllName}_Box").at;
            Assert.AreEqual((size.x, size.y), (all.xMax, all.yMax), "at the lower right corner");
            Assert.Greater(parts.Single(one => one.name == "HoldList").at.height, 200f);
        });
    }
}
