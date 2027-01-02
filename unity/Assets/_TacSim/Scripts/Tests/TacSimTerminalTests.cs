using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The window of the trade terminal: its place and size, what its head says, each way in and out, what Esc does, and the row over the
    /// views of the Exchange. What the views show has tests of its own.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimTerminalTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Vector2 Board = new Vector2(1600f, 900f), Wide = new Vector2(2133f, 900f), Large = new Vector2(1920f, 1080f);

        private static void With(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            Frame(stage);
            check(stage);
        }

        /// <summary>What the client does at the end of each frame, on a screen of this size.</summary>
        private static void Frame(ScreenStage stage, Vector2? screen = null)
        {
            ((RectTransform)stage.Hud.Terminal.Root.transform.parent).sizeDelta = screen ?? Board;
            stage.Minds.SyncPresentationLayer();
            typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);
        }

        private static T Part<T>(ScreenStage stage, string name) where T : Component => stage.Hud.GetComponentsInChildren<T>(true).First(one => one.name == name);
        private static string Says(ScreenStage stage, string name) => Part<Text>(stage, name).text;
        private static string ShipLine(ScreenStage stage) => string.Join(" ", Enumerable.Range(0, 3).Select(part => Says(stage, $"TerminalShipLine_{part}")).Where(words => words.Length > 0));

        // ---- The place ----------------------------------------------------------------------------------------

        private static readonly object[] Screens = { new object[] { 1600f, 900f, 1116f, 802f }, new object[] { 2133f, 900f, 1649f, 802f }, new object[] { 1920f, 1080f, 1436f, 982f } };

        [TestCaseSource(nameof(Screens))]
        public void ItFillsTheRightArea_AndTellsItsTabsHowLargeTheyAre(float wide, float high, float width, float height) => With("trade-exchange", stage =>
        {
            var screen = new Vector2(wide, high);
            var terminal = stage.Hud.Terminal;
            stage.Hud.Exchange.Call = null;
            stage.Hud.DrawTerminal();
            Assert.AreEqual((1116f, 802f), (terminal.Width, terminal.Height));
            int sized = 0;
            terminal.OnSized += () => sized++;
            Frame(stage, screen);
            Frame(stage, screen);
            Assert.AreEqual((width, height, screen == Board ? 0 : 1), (terminal.Width, terminal.Height, sized), "told once");
            Assert.AreEqual(TacSimWindowRoom.RightArea(screen), stage.Hud.Room.Place((RectTransform)terminal.Root.transform, screen));
            Assert.AreEqual((width - 50f, height - 139f), (terminal.BodyWidth, terminal.BodyHeight));
            Assert.AreEqual(height - 139f, stage.Hud.EconomyPanels.BodyHeight);

            // Every part of the head lies in the window, and none over another.
            var names = new[] { "TerminalKicker", "TerminalTitle", "TerminalShip", "TerminalShipLine_0", "TerminalCreditsLabel", "TerminalCredits", TacSimTerminal.CloseName, "TradeTab_Exchange", "TradeTab_Prices", "TradeTab_Jobs", "TradeTab_Industry",
                "TradeTab_Money", "TradeTab_Sailing", TacSimTerminal.RefreshName, TacSimTerminal.HelpName };
            var places = names.Select(name => Part<RectTransform>(stage, name)).Select(at => Rect.MinMaxRect(at.offsetMin.x, at.offsetMin.y, at.offsetMax.x, at.offsetMax.y)).ToList();
            for (int i = 0; i < places.Count; i++)
            {
                Assert.IsTrue(places[i].xMin >= 25f && places[i].xMax <= width - 25f + 0.01f, $"{names[i]} at {places[i]}");
                for (int j = 0; j < i; j++) Assert.IsFalse(places[i].Overlaps(places[j]), $"{names[i]} and {names[j]}");
            }
            Assert.AreEqual(width - 25f, places.Last().xMax, 0.01f, "Help stands at the right edge");

            // The view gets what the row leaves.
            var into = stage.Hud.Exchange.Into;
            Assert.AreEqual(new Vector2(width - 50f, height - 139f - 46f), into.sizeDelta);
            var lots = Part<RectTransform>(stage, TacSimExchange.LotName);
            Assert.AreEqual(width - 50f, lots.anchoredPosition.x + lots.sizeDelta.x, 0.01f, "the lots end at the right edge");
        });

        [Test]
        public void CreditsThatNobodyHasToldAreGray_AndASumIsGreen() => With("trade-exchange", stage =>
        {
            var credits = Part<Text>(stage, "TerminalCredits");
            StringAssert.EndsWith(" cr", credits.text);
            Assert.AreEqual(TacSimPalette.Green, credits.color);
            stage.Hud.BindTradeState(new TacSimTradeAndShipState());
            stage.Hud.DrawTerminal();
            Assert.AreEqual((TacSimFeedWords.Unknown, TacSimPalette.TextMuted), (credits.text, credits.color));
        });

        /// <summary>The metal ore is the heaviest lot, and the works needs it. The metal concentrate is for Stickney.</summary>
        [Test]
        public void TheBandAndTheHoldKeepTheSameLotsForTheQuests() => With("trade-hold-crowded", stage =>
        {
            CollectionAssert.AreEquivalent(new[] { "metals", "metal_ore" }, stage.Hud.QuestJournal.CargoToKeep());
            StringAssert.Contains("Sell 15 t of yard fittings here first", stage.Hud.ExchangeQuestBannerText);
            StringAssert.Contains("for the quest: for the works", stage.Hud.HoldView.Words);
        });

        [Test]
        public void WithoutAMarketThereIsNoLotToPick() => With("trade-sale-aboard", stage =>
        {
            Assert.IsFalse(Part<Transform>(stage, TacSimExchange.LotName).gameObject.activeSelf);
            var search = stage.Hud.Exchange.SearchField.Root;
            Assert.AreEqual(1066f, search.anchoredPosition.x + search.sizeDelta.x, 0.01f, "the search takes the place at the right edge");
        });

        /// <summary>What the terminal could do before cut 6 of the board, and where that is now. `~` stands before the beginning of a longer label.</summary>
        [TestCase("trade-exchange-whole-port", "Close|Exchange|Prices & listings|Jobs & crew|Works & yard|Sailing plan|Refresh|Help|For sale|Wanted|~In hold · |Spreads|1|5|10|25|Max|Whole port|−|+|~Buy 5 |Load more")]
        [TestCase("trade-shop", "Whole port|Open shop|~Sell 3 ")]
        [TestCase("trade-sale-none", "Show all|Show|×")]
        [TestCase("trade-sale-aboard", "Step ashore to trade")]
        [TestCase("trade-sale-locker", "Open a locker")]
        [TestCase("trade-wanted", "Open shop|~Sell 15 ")]
        [TestCase("trade-hold", "Sell 1|Sell all|~Sell all 3 lots |Cargo and locker|~Stickney 280 cr")]
        [TestCase("trade-hold-crowded", "Sell 24")]
        [TestCase("trade-spreads", "Add to the plan|Runs from here|From here only|By good|By what is left an hour|metal concentrate|Stickney")]
        [TestCase("trade-quest-lot", "Set the lot to 5")]
        [TestCase("trade-exchange-full-hold", "Show what is aboard")]
        [TestCase("trade-quest-ready", "Turn in")]
        [TestCase("trade-quest-works", "Show the way")]
        [TestCase("trade-top-up", "~Confirm ")]
        [TestCase("trade-help", "Close help")]
        public void WhatTheOldTerminalCouldDoHasItsPlace(string id, string acts) => With(id, stage =>
        {
            var labels = stage.Hud.Terminal.Root.GetComponentsInChildren<Button>(false).Where(button => button.interactable)
                .Select(button => string.Join(" ", button.GetComponentsInChildren<Text>(false).Select(text => text.text).Where(words => words.Length > 0))).ToList();
            foreach (string act in acts.Split('|'))
                Assert.IsTrue(act[0] == '~' ? labels.Exists(label => label.StartsWith(act.Substring(1))) : labels.Exists(label => label == act || label == act + " Esc"), $"{act} in {string.Join(" | ", labels)}");
        });

        /// <summary>It is built before the canvas has its scale, and the letters have another width after that, also on a screen of the size of the boards.</summary>
        [Test]
        public void TheFirstScreenLaysTheTabsOutAnew()
        {
            var root = new GameObject("TerminalRoot", typeof(RectTransform));
            try
            {
                var terminal = new TacSimTerminal(root.transform, null, _ => { }, () => { }, () => { }, () => { });
                Assert.IsTrue(terminal.LayOut(Board));
                Assert.IsFalse(terminal.LayOut(Board), "and only when something changed after that");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void EachTabHasItsBodyInTheWindow() => With("trade-exchange", stage =>
        {
            foreach (var screen in new[] { Board, Wide, Large })
                foreach (var tab in (TradeTerminalTab[])Enum.GetValues(typeof(TradeTerminalTab)))
                {
                    stage.PressNamed(TacSimTerminal.TabName + tab);
                    stage.Pass(ScreenStage.SettleMs);
                    Frame(stage, screen);
                    var bodies = stage.Hud.Terminal.Root.transform.Cast<Transform>().Where(one => one.name.EndsWith("TabBody") || one.name == TacSimHudController.JobsBodyName).Cast<RectTransform>().ToList();
                    // The older one of the jobs lies there still, and is never open.
                    Assert.AreEqual(7, bodies.Count);
                    var open = bodies.Single(body => body.gameObject.activeSelf);
                    Assert.AreEqual(tab == TradeTerminalTab.Industry ? TacSimWorksTab.BodyName : tab == TradeTerminalTab.Jobs ? TacSimHudController.JobsBodyName : $"{tab}TabBody", open.name);
                    Assert.AreEqual((new Vector2(25f, 15f), new Vector2(-25f, -124f)), (open.offsetMin, open.offsetMax));
                    Assert.AreEqual(tab != TradeTerminalTab.Sailing, Part<Transform>(stage, TacSimTerminal.RefreshName).gameObject.activeSelf);
                }
        });

        [TestCase("main-no-ship", "SHIP", "No ship of yours is here")]
        [TestCase("main-bridge", "SALT MOTH", "hold ")]
        [TestCase("sailing-under-way", "SALT MOTH", "hold ")]
        public void EveryTabAndViewOpensWhereverThePlayerIs(string id, string ship, string line) => With(id, stage =>
        {
            foreach (var screen in new[] { Board, Wide, Large })
                foreach (TradeTerminalTab tab in Enum.GetValues(typeof(TradeTerminalTab)))
                {
                    stage.Hud.OpenTerminal(tab);
                    stage.Pass(ScreenStage.SettleMs);
                    Frame(stage, screen);
                    Assert.AreEqual((true, tab), (stage.Hud.Terminal.IsSeen, stage.Hud.ActiveTradeTab));
                    Assert.AreEqual(ship, Says(stage, "TerminalShip"));
                    StringAssert.StartsWith(line, ShipLine(stage));
                    if (tab != TradeTerminalTab.Exchange) continue;
                    foreach (TacSimTradeView view in Enum.GetValues(typeof(TacSimTradeView)))
                    {
                        stage.PressNamed($"{TacSimExchange.PillName}_{view}");
                        Assert.AreEqual(view, stage.Hud.Exchange.View);
                        Assert.IsNotEmpty(stage.Hud.Exchange.Words);
                    }
                }
        });

        [Test]
        public void TheWorldBehindItIsDark_WhileItIsSeen() => With("trade-exchange", stage =>
        {
            Color Behind() => Part<Image>(stage, TacSimWindowRoom.Shield).color;
            Assert.AreEqual(TacSimPalette.WorldDim, Behind());
            stage.Hud.CharacterSheet.SetOpen(true);
            Frame(stage);
            Assert.AreEqual(Color.clear, Behind(), "the other windows get that with their own cuts");
            stage.Hud.TryCloseTopmostModal();
            Frame(stage);
            Assert.AreEqual(TacSimPalette.WorldDim, Behind());
        });

        // ---- What the head says -------------------------------------------------------------------------------

        private const string Moth = @"""hull_id"":""#200"",""hull_name"":""Salt Moth""";

        private static JsonNode Port(string ship, string venue = "ceres", string more = "") => JsonNode.Parse($@"{{""enabled"":true,""venue"":{(venue == null ? "null" : $"\"{venue}\"")},
            ""port_name"":{(venue == "ceres" ? "\"Ceres Freeport\"" : venue == null ? "null" : "\"Stickney Yards\"")},""balance_minor"":1580000,""next_after"":null{(more.Contains("listings") ? string.Empty : @",""listings"":[]")},""ship"":{ship}{more}}}");

        private static string Ship(string port = "ceres_port", string state = "docked", string stowage = null, string voyage = "null", string items = "") => $@"{{{Moth},""docked"":{(state == "docked" ? "true" : "false")},""berth_state"":""{state}"",
            ""port"":{(port == null ? "null" : $"\"{port}\"")},""port_name"":{(port == null ? "null" : port == "ceres_port" ? "\"Ceres Freeport\"" : "\"Stickney Yards\"")},""voyage"":{voyage},""stowage"":{stowage ?? $@"{{""cargo_kg"":85000,""cargo_limit_kg"":86000,
            ""cargo_l"":34000,""cargo_limit_l"":120000,""tank_kg"":5000,""tank_limit_kg"":80000,""stores_days"":60,""stores_limit_days"":120,""items"":[{items}],""supplies"":[]}}"}}}";

        private static TacSimTradeAndShipState Trade(JsonNode frame)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(frame);
            return trade;
        }

        private static readonly TacSimPlaceLine Hall = TacSimPlaceLine.Ashore(new MushRoomView { Name = "Exchange Hall" }, TacSimContentLoader.LoadNeighborhoodPackById("neighborhood.ceres_freeport"), "room.c07_exchange");

        private static TacSimTerminalHead Head(TacSimTradeAndShipState trade, TradeTerminalTab tab = TradeTerminalTab.Exchange, TacSimTradeView view = TacSimTradeView.ForSale, TacSimPlaceLine? place = null, QuestTradeNeed? need = null) =>
            TacSimTerminalWords.Of(tab, view, place ?? Hall, trade, need, 0f);

        [Test]
        public void TheTitleGoesByTheTab_AndTheKickerByThePlace()
        {
            var trade = Trade(Port(Ship()));
            string Of(TradeTerminalTab tab) => $"{Head(trade, tab).Kicker} | {Head(trade, tab).Title}";
            CollectionAssert.AreEqual(new[]
            {
                "Ceres Freeport · Exchange Hall | Commodity Exchange", "Ceres Freeport · Exchange Hall | Prices and listings", "Ceres Freeport · Exchange Hall | Jobs and crew",
                "Ceres Freeport · Exchange Hall | Works and shipyard", "Salt Moth · docked at Ceres Freeport | Sailing plan",
            }, new[] { TradeTerminalTab.Exchange, TradeTerminalTab.Prices, TradeTerminalTab.Jobs, TradeTerminalTab.Industry, TradeTerminalTab.Sailing }.Select(Of));
            Assert.AreEqual("15,800 cr", Head(trade).Credits);
        }

        [Test]
        public void AnOpenShopNamesTheWindow_InTheTwoViewsThatStandByShop()
        {
            var trade = Trade(Port(Ship(), more: @",""shops"":[{""id"":""ice"",""name"":""Ice and fuel"",""keeper_id"":""#5"",""keeper_name"":""Rosalind Qureshi-Mbeki"",""rooms"":[{""room_entry"":""room.c07_exchange"",""room_name"":""Exchange Hall""}]}]"));
            trade.OpenShopId = "ice";
            foreach (var view in new[] { TacSimTradeView.ForSale, TacSimTradeView.Wanted })
                Assert.AreEqual(("Ice and fuel", "Ceres Freeport · Rosalind Qureshi-Mbeki · Exchange Hall"), (Head(trade, view: view).Title, Head(trade, view: view).Kicker));
            Assert.AreEqual("Commodity Exchange", Head(trade, view: TacSimTradeView.InHold).Title);
            Assert.AreEqual("Prices and listings", Head(trade, TradeTerminalTab.Prices).Title);
        }

        [Test]
        public void AboardTheKickerSaysWhereTheShipIs()
        {
            var deck = TacSimPlaceLine.OnShip(new MushRoomView { Name = "Bridge" }, "Bridge");
            string Of(string ship) => Head(Trade(Port(ship, venue: null)), place: deck).Kicker;
            Assert.AreEqual("Salt Moth · docked at Ceres Freeport", Of(Ship()));
            Assert.AreEqual("Salt Moth · settled on the pad at Stickney Yards", Of(Ship("ahuna_pad", "settled")));
            Assert.AreEqual("Salt Moth · in free flight", Of(Ship(null, "free_flight")));
            Assert.AreEqual("hold 85/86 t · 34/120 m³ · tank 5/80 t · stores 60 d", Head(Trade(Port(Ship(), venue: null)), place: deck).ShipLine);
        }

        [Test]
        public void TheLineOfTheShipSaysWhatHasRoom_AndNeverNothingForWhatNobodySaid()
        {
            var head = Head(Trade(Port(Ship())));
            Assert.AreEqual(("Salt Moth", "hold 85/86 t · 34/120 m³ · tank 5/80 t · stores 60 d"), (head.ShipName, head.ShipLine));
            string Of(string stowage) => Head(Trade(Port(Ship(stowage: stowage)))).ShipLine;
            Assert.AreEqual("hold 0.3/86 t · 0.9/120 m³ · tank 0.1/80 t · stores 60 d",
                Of(@"{""cargo_kg"":300,""cargo_limit_kg"":86000,""cargo_l"":990,""cargo_limit_l"":120000,""tank_kg"":4,""tank_limit_kg"":80000,""stores_days"":60,""stores_limit_days"":120}"), "less than a tonne is not empty");
            Assert.AreEqual("hold 85/86 t · tank unknown · stores unknown", Of(@"{""cargo_kg"":85000,""cargo_limit_kg"":86000}"), "what is unknown is not 0");
            Assert.AreEqual("hold unknown · tank unknown · stores unknown", Head(new TacSimTradeAndShipState()).ShipLine);
            Assert.AreEqual(TacSimFeedWords.Unknown, Head(new TacSimTradeAndShipState()).Credits);
        }

        [TestCase(null, "Ship", "No ship of yours is here", Description = "nobody has read the locker")]
        [TestCase(@"{""open"":false,""venue"":""ceres""}", "Ship", "No ship of yours is here")]
        [TestCase(@"{""open"":true,""venue"":""ceres"",""mass_kg"":3000,""mass_limit_kg"":20000}", "Locker", "Buys go to your locker here · 3/20 t")]
        [TestCase(@"{""open"":true,""venue"":""stickney"",""mass_kg"":3000}", "Ship", "No ship of yours is here", Description = "that one is at another port")]
        public void WithoutAShipHereTheLineIsAboutTheLocker(string locker, string name, string line)
        {
            foreach (string ship in new[] { "null", Ship("stickney_port") })
            {
                var head = Head(Trade(Port(ship, more: locker == null ? string.Empty : $@",""locker"":{locker}")));
                Assert.AreEqual((name, line), (head.ShipName, head.ShipLine), ship);
            }
        }

        [Test]
        public void GoodsHaveAPlaceHereWithTheShipOrAnOpenLocker_AndNobodyKnowsBeforeItWasRead()
        {
            bool? Of(string ship, string locker, string venue = "ceres") => Trade(Port(ship, venue, locker == null ? string.Empty : $@",""locker"":{locker}")).CanTakeGoodsHere;
            Assert.AreEqual(true, Of(Ship(), null));
            Assert.AreEqual(null, Of("null", null));
            Assert.AreEqual(false, Of("null", @"{""open"":false}"));
            Assert.AreEqual(true, Of("null", @"{""open"":true}"));
            Assert.AreEqual(false, Of(Ship(), null, venue: null), "there is no market aboard");

            var trade = Trade(Port("null", more: @",""locker"":{""open"":true,""mass_kg"":3000,""volume_l"":38000}"));
            Assert.AreEqual((17, 5, 2), (trade.LockerRoomFor("propellant") is { } fuel ? Math.Min(17, fuel + 15) : -1, trade.LockerRoomFor("metals"), trade.LockerRoomFor("propellant")), "2 m³ are left, and 17 t");
            Assert.IsNull(trade.LockerRoomFor("hull.dray"));
            Assert.IsNull(Trade(Port("null", more: @",""locker"":{""open"":false}")).LockerRoomFor("metals"));
        }

        [Test]
        public void WhatTheQuestNeedsIsAmber_WhileSomeOfItIsMissing()
        {
            var trade = Trade(Port(Ship()));
            QuestTradeNeed Buys(string good, int amount) => new QuestTradeNeed("A quest", "Buy it", good, amount, wantsBuy: true, wantsSell: false);
            string Marked(QuestTradeNeed need) => Head(trade, need: need) is { QuestPart: { } part } head ? head.ShipLine.Substring(part.From, part.Length) : null;
            Assert.AreEqual("tank 5/80 t", Marked(Buys("propellant", 10)));
            Assert.AreEqual("stores 60 d", Marked(Buys("provisions", 70)));
            Assert.AreEqual("hold 85/86 t", Marked(Buys("metals", 10)));
            Assert.IsNull(Marked(Buys("propellant", 5)), "all of it is aboard");
        }

        [Test]
        public void ALongTitleGivesWay_AndTheFiguresStayWhole()
        {
            var root = new GameObject("Hud", typeof(RectTransform));
            try
            {
                var terminal = new TacSimTerminal(root.transform, TacSimFonts.Base, _ => { }, () => { }, () => { }, () => { });
                var head = new TacSimTerminalHead { Title = new string('W', 200), Kicker = "Port", Credits = "15,800 cr", ShipName = "Salt Moth", ShipLine = "hold 85/86 t · tank 5/80 t", QuestPart = (15, 11) };
                terminal.Show(head, TradeTerminalTab.Exchange, false, canRefresh: true);
                StringAssert.EndsWith("…", terminal.TitleText.text);
                Text Line(int part) => root.GetComponentsInChildren<Text>(true).First(text => text.name == $"TerminalShipLine_{part}");
                Assert.AreEqual(("hold 85/86 t ·", "tank 5/80 t", ""), (Line(0).text, Line(1).text, Line(2).text));
                Assert.Less(terminal.TitleText.rectTransform.offsetMax.x, Line(0).rectTransform.offsetMin.x);
                var mark = root.GetComponentsInChildren<Image>(true).First(image => image.name == "TerminalShipQuest");
                Assert.IsTrue(mark.gameObject.activeSelf);
                Assert.IsTrue(mark.rectTransform.offsetMin.x >= Line(0).rectTransform.offsetMax.x && mark.rectTransform.offsetMax.x <= Line(1).rectTransform.offsetMin.x);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void WhoeverOpensIt_ItSaysTheSame() => With("trade-exchange", stage =>
        {
            stage.Hud.OpenTradeAndSailingModal("A TITLE OF THE CALLER", openSailingTab: false);
            Assert.AreEqual("Commodity Exchange", Says(stage, "TerminalTitle"));
            Assert.AreEqual("CERES FREEPORT · EXCHANGE HALL", Says(stage, "TerminalKicker"));
            stage.PressNamed("TradeTab_Industry");
            Assert.AreEqual("Works and shipyard", Says(stage, "TerminalTitle"));
            StringAssert.StartsWith("hold ", ShipLine(stage));
            stage.PressNamed(TacSimTerminal.HelpName);
            stage.Pass(ScreenStage.SettleMs);
        });

        // ---- The ways out -------------------------------------------------------------------------------------

        private static readonly (string Name, Action<ScreenStage> Do)[] WaysOut =
        {
            ("the button", stage => stage.PressNamed(TacSimTerminal.CloseName)),
            ("Esc", stage => Assert.IsTrue(stage.Hud.TryCloseTopmostModal())),
            ("a talk", stage => stage.Hud.ShowDetailModal("A thing", "Words")),
            ("a line to finish", stage => stage.Hud.EconomyPanels.FillInputLine("+market/post ")),
            ("the desk of a ship that has left", stage => { stage.PressNamed("TradeTab_Sailing"); stage.Hud.CloseSailingDesk(); }),
            ("another character", stage => stage.Hud.ResetSessionState()),
        };

        private static IEnumerable<string> WayNames => WaysOut.Select(way => way.Name);

        [TestCaseSource(nameof(WayNames))]
        public void EachWayOutStopsTheRun(string name) => With("trade-exchange", stage =>
        {
            stage.Hud.BatchQueue.Enqueue(new[] { "+market/buy #63=1 go max=20000", "+market/buy #64=1 go max=9700" }, _ => { });
            Assert.IsTrue(stage.Hud.BatchQueue.IsInFlight);
            WaysOut.Single(way => way.Name == name).Do(stage);
            Assert.IsFalse(stage.Hud.IsTradePanelOpen);
            Assert.IsFalse(stage.Hud.BatchQueue.IsInFlight);
        });

        [Test]
        public void NoPlaceInTheClientHidesItInAnotherWay()
        {
            string runtime = Path.GetDirectoryName(Path.GetDirectoryName(ScriptPath("Runtime/UI/TacSimTerminal.cs")));
            foreach (string file in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
                StringAssert.DoesNotContain("_tradePanel.SetActive(", File.ReadAllText(file), Path.GetFileName(file));
        }

        private static string ScriptPath(string relative)
        {
            string file = Path.Combine("unity", "Assets", "_TacSim", "Scripts", relative);
            var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, file))) dir = dir.Parent;
            Assert.IsNotNull(dir, file);
            return Path.Combine(dir.FullName, file);
        }

        // ---- What lies over it --------------------------------------------------------------------------------

        [Test]
        public void AnyWindowOverItHidesItWhole_TheRunGoesOn_AndEscBringsItBack() => With("trade-exchange", stage =>
        {
            var hud = stage.Hud;
            var twice = new TacSimSecondPress(() => hud.Terminal.IsSeen);
            foreach (var (open, name) in new (Action, string)[]
            {
                (() => hud.Cargo.SetOpen(true), "the cargo"), (() => hud.CharacterSheet.SetOpen(true), "the sheet"), (() => hud.QuestJournal.SetOpen(true), "a side panel"), (hud.OpenMinds, "the minds"),
                (() => { hud.QuestJournal.SetOpen(true); hud.Cargo.SetOpen(true); }, "the cargo over a side panel"),
            })
            {
                foreach (var screen in new[] { Board, Wide })
                {
                    twice.Press("+market/buy #63=1 go max=20000");
                    hud.BatchQueue.Enqueue(new[] { "+market/buy #63=1 go max=20000", "+market/buy #64=1 go max=9700" }, _ => { });
                    open();
                    Frame(stage, screen);
                    Frame(stage, screen);
                    Assert.AreEqual((true, false), (hud.IsTradePanelOpen, hud.Terminal.IsSeen), $"{name} at {screen.x}");
                    Assert.IsFalse(twice.Waits, "a first press does not live on behind it");
                    Assert.IsTrue(hud.BatchQueue.IsInFlight, name);
                    while (hud.WindowStack.TopName != TacSimTerminal.Name) Assert.IsTrue(hud.TryCloseTopmostModal());
                    Frame(stage, screen);
                    Assert.IsTrue(hud.Terminal.IsSeen, $"{name} at {screen.x}");
                    hud.BatchQueue.Stop(null);
                    TacSimSecondPress.DropWaiting();
                }
            }
        });

        // ---- The keys -----------------------------------------------------------------------------------------

        [Test]
        public void EscGoesFromTheFieldToTheListToTheHelpToTheWindow() => With("trade-exchange", stage =>
        {
            var hud = stage.Hud;
            var before = EventSystem.current;
            var events = new GameObject("Events").AddComponent<EventSystem>();
            EventSystem.current = events;
            try
            {
                stage.PressNamed(TacSimExchange.ShopName);
                Assert.IsTrue(Part<Transform>(stage, $"{TacSimExchange.ShopName}_List").gameObject.activeSelf);
                var search = hud.ExchangeSearchInputForTests;
                search.ActivateInputField();
                search.text = "ore";
                hud.NoteWhoHasTheKeys();
                Frame(stage);

                hud.HandleEscape();
                Assert.AreEqual((false, "ore", true), (search.isFocused, hud.Exchange.Search, hud.IsTradePanelOpen), "the field gives the keys back, and keeps its words");
                Assert.IsTrue(Part<Transform>(stage, $"{TacSimExchange.ShopName}_Panel").gameObject.activeSelf);
                hud.HandleEscape();
                Assert.AreEqual((false, true), (Part<Transform>(stage, $"{TacSimExchange.ShopName}_Panel").gameObject.activeSelf, hud.IsTradePanelOpen));
                stage.PressNamed(TacSimTerminal.HelpName);
                stage.Pass(ScreenStage.SettleMs);
                var page = Part<Transform>(stage, TacSimTerminalHelp.Name).gameObject;
                Assert.IsTrue(page.activeSelf);
                hud.HandleEscape();
                Assert.AreEqual((false, true), (page.activeSelf, hud.IsTradePanelOpen));
                hud.HandleEscape();
                Assert.IsFalse(hud.IsTradePanelOpen);
            }
            finally
            {
                EventSystem.current = before;
                UnityEngine.Object.DestroyImmediate(events.gameObject);
            }
        });

        [Test]
        public void TheKeysOfTheQuickBarDoNothingMeanwhile() => With("trade-exchange", stage =>
        {
            Assert.IsTrue(stage.Hud.HoldsControls);
            stage.Hud.Cargo.SetOpen(true);
            Assert.IsTrue(stage.Hud.HoldsControls);
        });

        // ---- The row over the views ---------------------------------------------------------------------------

        [Test]
        public void TheSearchIsOneForAllViews_AndItsHintSaysWhatItFinds() => With("trade-exchange", stage =>
        {
            var exchange = stage.Hud.Exchange;
            string Hint() => ((Text)exchange.SearchField.Input.placeholder).text;
            Assert.AreEqual("good, seller or #id", Hint());
            exchange.SearchField.Input.text = " ore ";
            Assert.AreEqual("ore", exchange.Search);
            stage.PressNamed("ExchangeFilter_InHold");
            Assert.AreEqual((TacSimTradeView.InHold, "ore", "good"), (exchange.View, exchange.Search, Hint()));
            stage.PressNamed("ExchangeFilter_Wanted");
            stage.PressNamed($"{TacSimExchange.SearchName}_Clear");
            Assert.AreEqual(("", ""), (exchange.Search, exchange.SearchField.Input.text));
            Assert.IsFalse(Part<Transform>(stage, $"{TacSimExchange.SearchName}_Clear").gameObject.activeSelf);
        });

        [Test]
        public void TheToolsStandWhereTheyAreUsed() => With("trade-exchange", stage =>
        {
            var exchange = stage.Hud.Exchange;
            bool IsThere(string name) => Part<Transform>(stage, name).gameObject.activeInHierarchy;
            exchange.ShowShop(null);
            foreach (var (view, trades) in new[] { (TacSimTradeView.ForSale, true), (TacSimTradeView.Wanted, true), (TacSimTradeView.InHold, false), (TacSimTradeView.Spreads, false) })
            {
                exchange.Pick(view);
                Assert.AreEqual((trades, trades, true), (IsThere(TacSimExchange.LotName), IsThere(TacSimExchange.ShopName), IsThere(TacSimExchange.SearchName)), view.ToString());
            }
            // One shop has no runs between ports, and its rows are for sale or wanted. So the pill of the runs leads out of the shop, from each view.
            var spreads = Part<Button>(stage, "ExchangeFilter_Spreads");
            foreach (var from in new[] { TacSimTradeView.ForSale, TacSimTradeView.Wanted, TacSimTradeView.InHold })
            {
                exchange.ShowShop("metals");
                Assert.AreEqual(TacSimTradeView.ForSale, exchange.View);
                exchange.Pick(from);
                Assert.AreEqual(("metals", true, true), (stage.Hud.Trade.OpenShopId, spreads.gameObject.activeInHierarchy, spreads.interactable), from.ToString());
                spreads.onClick.Invoke();
                Assert.AreEqual((TacSimTradeView.Spreads, (string)null), (exchange.View, stage.Hud.Trade.OpenShopId));
            }
            int lots = stage.Hud.Trade.CargoLots.Count;
            Assert.AreEqual($"In hold · {lots} {(lots == 1 ? "lot" : "lots")}", Part<Button>(stage, "ExchangeFilter_InHold").GetComponentInChildren<Text>().text);
        });

        [Test]
        public void AViewThatIsPutInTakesThePlaceOfTheOldOne_AndIsToldItsSize() => With("trade-exchange", stage =>
        {
            var exchange = stage.Hud.Exchange;
            var mine = new Sample();
            exchange.Call = null;
            exchange.Put(mine, TacSimTradeView.InHold, TacSimTradeView.Spreads);
            Assert.IsFalse(mine.IsShown);
            exchange.Pick(TacSimTradeView.InHold);
            Assert.AreEqual((true, new Vector2(1066f, 617f), TacSimTradeView.InHold), (mine.IsShown, mine.Size, mine.View));
            Assert.IsFalse(Part<Transform>(stage, "HoldView").gameObject.activeSelf);
            exchange.Pick(TacSimTradeView.Spreads);
            Assert.AreEqual((1, 0), (mine.Shows, mine.Resets), "one part for two views stays");

            // The callout takes its room over every view, and the tools stand at the right of the search.
            var call = new SampleCall { Height = 44f };
            exchange.Call = call;
            exchange.Tools = (view, right) => view == TacSimTradeView.Spreads ? right - 200f : right;
            Assert.AreEqual(0, mine.Moves);
            stage.Hud.DrawTerminal();
            stage.Hud.DrawTerminal();
            Assert.AreEqual(1, mine.Moves, "it is told once that another row lies under the mouse");
            Assert.AreEqual(new Vector2(1066f, 617f - 54f), mine.Size);
            Assert.AreEqual(-100f, exchange.Into.offsetMax.y);
            Assert.AreEqual(1066f - 200f - TacSimExchange.Gap - TacSimExchange.SearchWidth, exchange.SearchField.Root.anchoredPosition.x);
            Assert.AreEqual("the callout\nthe view", exchange.Words);
            call.Height = 0f;
            stage.Hud.DrawTerminal();
            Assert.AreEqual((new Vector2(1066f, 617f), 2), (mine.Size, mine.Moves));
            call.Height = 44f;
            exchange.Pick(TacSimTradeView.ForSale);
            exchange.Pick(TacSimTradeView.InHold);
            Assert.AreEqual(2, mine.Moves, "a view that comes has not moved");
            call.Height = 0f;

            stage.Hud.ResetSessionState();
            Assert.AreEqual((TacSimTradeView.ForSale, 1), (exchange.View, mine.Resets));
        });

        private sealed class Sample : ITacSimTradeView
        {
            internal bool IsShown;
            internal int Shows, Resets, Moves, Tops;
            internal Vector2 Size;
            internal TacSimTradeView View;
            public void Draw(TacSimTradeView view, Vector2 size) => (View, Size) = (view, size);
            public void SetShown(bool on)
            {
                IsShown = on;
                if (on) Shows++;
            }
            public void Moved() => Moves++;
            public void ToTop() => Tops++;
            public void Reset() => Resets++;
            public string Words => "the view";
        }

        private sealed class SampleCall : ITacSimTradeCall
        {
            internal float Height;
            public float Draw(TacSimTradeView view, float width) => Height;
            public string Words => "the callout";
        }

        // ---- Which view opens ---------------------------------------------------------------------------------

        private const string Metals = @"{""good"":""metals"",""label"":""metal concentrate"",""unit"":""t"",""qty"":20,""movable_qty"":20}";

        private static void WithHud(Action<TacSimHudController, TacSimTradeAndShipState> check)
        {
            var root = new GameObject("TerminalHud");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                check(hud, trade);
            }
            finally
            {
                TacSimSecondPress.DropWaiting();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private const string Shops = @",""shops"":[{""id"":""metals"",""name"":""Metals and ore"",""rooms"":[]},{""id"":""assay"",""name"":""Minerals and finds"",""own_list"":true,""rooms"":[]}]";

        [Test]
        public void TheViewThatOpensGoesByHowThingsStand() => WithHud((hud, trade) =>
        {
            TacSimTradeView Opens(JsonNode frame, string shop = null)
            {
                if (frame != null) trade.ApplyPortTradeFeed(frame);
                hud.OpenTerminal(TradeTerminalTab.Exchange, shop);
                return hud.Exchange.View;
            }
            Assert.AreEqual(TacSimTradeView.ForSale, Opens(null), "nobody has said yet where the player is");
            Assert.AreEqual(TacSimTradeView.ForSale, Opens(Port(Ship(items: Metals), more: Shops)));
            Assert.AreEqual(TacSimTradeView.ForSale, Opens(null, "metals"));
            Assert.AreEqual(TacSimTradeView.Wanted, Opens(null, "assay"), "its list stands apart, and has bids alone");
            Assert.AreEqual(TacSimTradeView.InHold, Opens(Port(Ship(items: Metals), venue: null)), "aboard with cargo");
            Assert.AreEqual(TacSimTradeView.InHold, Opens(Port(Ship(null, "under_way", items: Metals), venue: null)), "at sea with cargo");
            Assert.AreEqual(TacSimTradeView.Spreads, Opens(Port(Ship(), venue: null)), "aboard with an empty hold");
            Assert.AreEqual(TacSimTradeView.Spreads, Opens(Port("null", venue: null)), "without a ship");
        });

        [Test]
        public void AQuestThatOnlySellsHereOpensTheHold() => WithHud((hud, trade) =>
        {
            void Wants(string kind) => hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                $@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{{""key"":""a/quest"",""title"":""A sample"",""checkpoints"":[{{""id"":""sell"",""title"":""Trade metals"",""checked"":false,""live_ready"":false,
                    ""objective"":{{""kind"":""{kind}"",""market"":""ceres"",""commodity"":""metals"",""quantity"":10}}}}]}}]}}")));
            string listings = @",""listings"":[{""id"":5,""side"":""bid"",""good"":""metals"",""good_label"":""metal concentrate"",""available_qty"":60,""funded"":true,""unit_price_minor"":28000,""price_text"":""280.00cr""}]";
            trade.ApplyPortTradeFeed(Port(Ship(items: Metals), more: listings));
            Wants("market_sale");
            hud.OpenTerminal(TradeTerminalTab.Exchange);
            Assert.AreEqual(TacSimTradeView.InHold, hud.Exchange.View);
            trade.ApplyPortTradeFeed(Port(Ship(), more: listings));
            hud.OpenTerminal(TradeTerminalTab.Exchange);
            Assert.AreEqual(TacSimTradeView.ForSale, hud.Exchange.View, "nothing of it is aboard");
            trade.ApplyPortTradeFeed(Port(Ship(items: Metals), more: listings));
            Wants("market_purchase");
            hud.OpenTerminal(TradeTerminalTab.Exchange);
            Assert.AreEqual(TacSimTradeView.ForSale, hud.Exchange.View);

            // A keeper's button names a shop, and that one opens. Only where the shop buys the good the hold is what the player needs.
            string withShops = listings.Replace(@"""side"":""bid""", @"""side"":""bid"",""shop"":""metals""") + Shops.Replace(@"{""id"":""metals""", @"{""id"":""stores"",""name"":""Ship's stores"",""rooms"":[]},{""id"":""metals""");
            trade.ApplyPortTradeFeed(Port(Ship(items: Metals), more: withShops));
            Wants("market_sale");
            foreach (var (shop, view, open) in new[]
            {
                (null, TacSimTradeView.InHold, null), ("metals", TacSimTradeView.InHold, null),
                ("stores", TacSimTradeView.ForSale, "stores"), ("assay", TacSimTradeView.Wanted, "assay"),
            })
            {
                hud.OpenTerminal(TradeTerminalTab.Exchange, shop);
                Assert.AreEqual((view, open), (hud.Exchange.View, trade.OpenShopId), shop ?? "the whole port");
            }
        });

        /// <summary>What was read the last time is no place to begin: the shop and the rows of the quest stand first.</summary>
        [TestCase("trade-exchange-whole-port", TacSimTradeView.ForSale)]
        [TestCase("trade-hold-crowded", TacSimTradeView.InHold)]
        [TestCase("trade-spreads", TacSimTradeView.Spreads)]
        public void EachListBeginsAtItsTopWhenTheWindowOpensAgain(string id, TacSimTradeView view) => With(id, stage =>
        {
            stage.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: view);
            string root = view == TacSimTradeView.ForSale ? "SaleView" : view == TacSimTradeView.InHold ? "HoldView" : "SpreadsView";
            var content = Part<Transform>(stage, root).GetComponentsInChildren<RectTransform>(true).First(one => one.name == "ListContent");
            content.anchoredPosition = new Vector2(content.anchoredPosition.x, 30f);
            stage.Hud.DrawTerminal();
            float down = content.anchoredPosition.y;
            Assert.Greater(down, 0f, "a draw alone leaves it where it is read");
            stage.Hud.CloseTradeTerminal();
            stage.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: view);
            Assert.AreEqual(0f, content.anchoredPosition.y);
        });

        [Test]
        public void AStepAboardMovesNobody_AndAnotherPortBeginsAnew() => WithHud((hud, trade) =>
        {
            trade.ApplyPortTradeFeed(Port(Ship(items: Metals), more: Shops));
            hud.OpenTerminal(TradeTerminalTab.Exchange, "metals");
            hud.Exchange.Pick(TacSimTradeView.Wanted);
            hud.Exchange.Find("ore");
            hud.Exchange.SetLot(10);
            trade.ApplyPortTradeFeed(Port(Ship(items: Metals), venue: null));
            Assert.AreEqual((TacSimTradeView.Wanted, "ore", 10), (hud.Exchange.View, hud.Exchange.Search, hud.Exchange.Lot));
            trade.ApplyPortTradeFeed(Port(Ship("stickney_port", items: Metals), venue: "stickney"));
            Assert.AreEqual((TacSimTradeView.ForSale, "", 1, (string)null), (hud.Exchange.View, hud.Exchange.Search, hud.Exchange.Lot, trade.OpenShopId));
        });

        [Test]
        public void AfterAnArrivalTheBoardBeginsAnewAtTheBerth_AndAStepAshoreMovesNobody() => WithHud((hud, trade) =>
        {
            const string berth = @",""aboard_docked_port"":""Stickney Yards""";
            (TacSimTradeView, string, int, string) Now() => (hud.Exchange.View, hud.Exchange.Search, hud.Exchange.Lot, trade.OpenShopId);
            trade.ApplyPortTradeFeed(Port(Ship(items: Metals), more: Shops));
            hud.OpenTerminal(TradeTerminalTab.Exchange, "metals");
            hud.Exchange.SetLot(10);
            hud.CloseTradeTerminal();
            trade.ApplyPortTradeFeed(Port(Ship(null, "under_way", items: Metals), venue: null));
            hud.OpenTerminal(TradeTerminalTab.Exchange);
            hud.Exchange.Find("ore");
            Assert.AreEqual((TacSimTradeView.InHold, "ore", 10, (string)null), Now(), "at sea nothing is over yet");
            hud.CloseTradeTerminal();

            trade.ApplyPortTradeFeed(Port(Ship("stickney_port", items: Metals), venue: null, more: berth));
            hud.OpenTerminal(TradeTerminalTab.Exchange);
            Assert.AreEqual((TacSimTradeView.InHold, "", 1, (string)null), Now());
            hud.Exchange.Find("metal");
            hud.Exchange.SetLot(5);
            trade.ApplyPortTradeFeed(Port(Ship("stickney_port", items: Metals), venue: "stickney", more: Shops));
            Assert.AreEqual((TacSimTradeView.InHold, "metal", 5, (string)null), Now());
            // A pad has no board, so she is still of the port before.
            trade.ApplyPortTradeFeed(Port(Ship("ahuna_port", "settled", items: Metals), venue: null, more: @",""aboard_docked_port"":""Ahuna Flats"""));
            Assert.AreEqual((TacSimTradeView.InHold, "metal", 5, (string)null), Now());
        });

        [Test]
        public void AViewThatDoesNotStandByShopOpensWithoutOne() => WithHud((hud, trade) =>
        {
            trade.ApplyPortTradeFeed(Port(Ship(items: Metals), more: Shops));
            hud.OpenTerminal(TradeTerminalTab.Exchange, "metals", TacSimTradeView.InHold);
            Assert.AreEqual((TacSimTradeView.InHold, (string)null), (hud.Exchange.View, trade.OpenShopId));
            Assert.IsTrue(hud.GetComponentsInChildren<Button>(true).Single(one => one.name == "ExchangeFilter_Spreads").gameObject.activeSelf);
            hud.OpenTerminal(TradeTerminalTab.Exchange, "metals");
            Assert.AreEqual((TacSimTradeView.ForSale, "metals"), (hud.Exchange.View, trade.OpenShopId));
            trade.ApplyPortTradeFeed(Port(Ship(items: Metals), venue: null, more: Shops));
            hud.OpenTerminal(TradeTerminalTab.Exchange, "metals");
            Assert.AreEqual((TacSimTradeView.InHold, (string)null), (hud.Exchange.View, trade.OpenShopId), "the window picked the view");
        });

        [Test]
        public void TheQuickBarTopsUpForThePortOfThePress() => WithHud((hud, trade) =>
        {
            PassageFeed.Need("stickney", 50, 5);
            PassageFeed.Need("luna", 60, 6);
            var sent = new List<string>();
            hud.OnCommandSubmitted += sent.Add;
            trade.ApplyPortTradeFeed(Port(Ship(stowage: @"{""cargo_kg"":0,""cargo_limit_kg"":100000,""tank_kg"":10000,""tank_limit_kg"":80000,""stores_days"":2,""stores_limit_days"":120,""items"":[]}")));
            hud.RefreshContextualQuickActions("room.c01_berth_gallery", isSeatedAtHelm: false);
            Assert.AreNotEqual("[!] Top up supplies", hud.GetQuickActionLabelForTests(0), "nobody picked a port");
            trade.PickTrip("stickney");
            hud.RefreshContextualQuickActions(string.Empty, isSeatedAtHelm: false);
            hud.RefreshContextualQuickActions("room.c01_berth_gallery", isSeatedAtHelm: false);
            Assert.AreEqual("[!] Top up supplies", hud.GetQuickActionLabelForTests(0));
            Assert.IsTrue(hud.TriggerQuickActionSlot(0));
            trade.SelectedDestinationPort = "luna";
            hud.RefreshTradeTerminal();
            Assert.IsTrue(hud.TriggerQuickActionSlot(0));
            CollectionAssert.AreEqual(new[] { "ui:top_up stickney", "ui:top_up luna" }, sent);
        });

        [Test]
        public void EachWayInOpensItsView() => WithHud((hud, trade) =>
        {
            trade.ApplyPortTradeFeed(Port(Ship(items: Metals), more: Shops));
            (TacSimTradeView, int, string) Now() => (hud.Exchange.View, hud.Exchange.Lot, trade.OpenShopId);
            hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.Wanted, lot: 7);
            Assert.AreEqual((TacSimTradeView.Wanted, 7, (string)null), Now());
            hud.OpenTerminal(TradeTerminalTab.Exchange, lot: 25, shopId: "assay");
            Assert.AreEqual((TacSimTradeView.Wanted, 25, "assay"), Now());
            hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.Spreads, shopId: "metals");
            Assert.AreEqual((TacSimTradeView.Spreads, 25, (string)null), Now());
            hud.JumpFromHistoryToExchange("metals");
            Assert.AreEqual((TacSimTradeView.ForSale, "metals"), (hud.Exchange.View, hud.Exchange.Search));
            hud.OpenTerminal(TradeTerminalTab.Sailing);
            Assert.AreEqual((TradeTerminalTab.Sailing, TacSimTradeView.ForSale, ""), (hud.ActiveTradeTab, hud.Exchange.View, hud.Exchange.Search), "the Exchange behind it is as if it had opened");
        });

        [TestCase(TacSimShops.OpenHold, TacSimTradeView.InHold, null)]
        [TestCase(TacSimShops.OpenWholePort, TacSimTradeView.ForSale, null)]
        [TestCase("ui:top_up stickney", TacSimTradeView.ForSale, "stickney")]
        [TestCase("ui:open_exchange", TacSimTradeView.ForSale, null)]
        public void TheWaysOfTheClientGoThroughOneCommandEach(string command, TacSimTradeView view, string trip) => With("main-log", stage =>
        {
            stage.Game.ExecutePlayerCommand(command);
            Assert.AreEqual((true, TradeTerminalTab.Exchange, view, trip), (stage.Hud.IsTradePanelOpen, stage.Hud.ActiveTradeTab, stage.Hud.Exchange.View, stage.Hud.Trade.PickedTrip));
            if (trip != null) Assert.AreEqual(trip, stage.Hud.Trade.SelectedDestinationPort);
        });

        [Test]
        public void NoTripIsPickedByItself()
        {
            var trade = new TacSimTradeAndShipState();
            Assert.AreEqual(("", (string)null), (trade.SelectedDestinationPort, trade.PickedTrip));
            trade.SelectedDestinationPort = "luna";
            Assert.IsNull(trade.PickedTrip);
            trade.PickTrip("deimos");
            Assert.AreEqual(("deimos", "deimos"), (trade.SelectedDestinationPort, trade.PickedTrip));
            trade.PickTrip(null);
            Assert.AreEqual(("", (string)null), (trade.SelectedDestinationPort, trade.PickedTrip));
            trade.PickTrip("deimos");
            trade.ResetSessionState();
            Assert.AreEqual(("", (string)null), (trade.SelectedDestinationPort, trade.PickedTrip));
        }
    }

    public sealed partial class TacSimPortFeedTests
    {
        [Test]
        public void ABoardOfTwoPagesIsToldOnce()
        {
            OpenClient();
            var first = _server.Frames["port.trade"];
            var page = _server.Frames["port.trade after"] = first.Clone();
            page["listings"] = JsonNode.NewArray();
            page["listings"].Add(first["listings"][0].Clone());
            page["listings"][0]["id"] = JsonNode.FromLong(8);
            page["next_after"] = JsonNode.Null;
            OpenTrade(TradeTerminalTab.Exchange);
            Follow();
            Assert.AreEqual(21, Trade.Listings.Count);
            var seen = new List<int>();
            Trade.OnStateChanged += () => seen.Add(Trade.Listings.Count);
            // The hint has the board, the ship and the money read anew, and the second page with them.
            _server.Change("port.trade/listings", "port.trade/ship", "port.trade/balance");
            Follow();
            Follow();
            Assert.AreEqual(21, Trade.Listings.Count);
            CollectionAssert.IsNotEmpty(seen);
            CollectionAssert.DoesNotContain(seen, 20, "no window is drawn with the first page alone");
        }
    }
}
