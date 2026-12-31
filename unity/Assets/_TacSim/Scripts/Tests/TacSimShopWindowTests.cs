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
    /// A trade window for each shop of a port: what it lists, who opens it, and the counters of a station. The boards are what the
    /// houses of each port post, all on one page.
    /// </summary>
    public sealed class TacSimShopWindowTests
    {
        private const string Ceres = "neighborhood.ceres_freeport", Stickney = "neighborhood.stickney_yards";
        private const string Exchange = "room.c07_exchange", Chandlery = "room.c08_chandlery", Dockmaster = "room.c14_dockmaster", Registry = "room.c05_registry", Arrivals = "room.c03_arrivals";
        private const string Rosalind = "Rosalind Qureshi-Mbeki", Dov = "Dov Akintola", Margit = "Margit Søndergaard-Achebe", Ines = "Ines Zabala-Quinn", Wren = "Wren Castillo-Haugen";
        private const string Fuel = "propellant";

        private GameObject _root;
        private TacSimGameCoordinator _coord;
        private readonly List<string> _sent = new List<string>();

        private TacSimHudController Hud => _coord.Hud;
        private TacSimTradeAndShipState Trade => _coord.TradeState;

        [SetUp]
        public void Open()
        {
            TacSimSecondPress.DropWaiting();
            _sent.Clear();
            _root = new GameObject("ShopWindow");
            _coord = _root.AddComponent<TacSimGameCoordinator>();
            _coord.EnsureSubsystems();
            Hud.ShowLoginOverlay(false);
            _coord.StationWorld.BuildStation(null, Ceres);
            _coord.OnCommandDispatched += _sent.Add;
            Trade.StandAshore();
        }

        [TearDown]
        public void Close()
        {
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_root);
        }

        // ---- The world ----

        private static string KeeperId(string name) => "#9" + name.Length + name.Count(c => c == 'a') + (int)name[0];

        private static JsonNode Frame(string port, string hold = "", int tank = 20, int stores = 100, bool withShops = true)
        {
            string Text(string s) => JsonNode.FromString(s).ToJson();
            int id = 0;
            var rows = TacSimShops.PostedRows(port).Select(row =>
            {
                long price = row.IsWantedBid ? TacSimReference.PostedBid(port, row.GoodCode).PriceMinor : TacSimReference.PostedAsk(port, row.GoodCode);
                return $@"{{""id"":{++id},""side"":""{(row.IsWantedBid ? "bid" : "ask")}"",""good"":{Text(row.GoodCode)},""good_label"":{Text(row.ItemName)},""available_qty"":500,""funded"":true,
                    ""unit_price_minor"":{price},""net_unit_minor"":{price},""price_text"":""{price / 100}.00cr"",""vendor_name"":""A house"",""shop"":{(withShops ? Text(row.Shop) : "null")}}}";
            });
            var shops = TacSimReference.At("ports", port, "shops").AsArray().Select(shop => $@"{{""id"":{Text(shop.Str("id"))},""name"":{Text(shop.Str("name"))},
                ""keeper_id"":""{KeeperId(shop.Str("keeper_name"))}"",""keeper_name"":{Text(shop.Str("keeper_name"))},""is_here"":false,""own_list"":{(shop.Bool("own_list") ? "true" : "false")},
                ""rooms"":[{string.Join(",", shop["rooms"].AsArray().Select(room => $@"{{""room_id"":""#1"",""room_entry"":""{room.AsString()}"",""room_name"":""{RoomNames[room.AsString()]}""}}"))}]}}");
            return JsonNode.Parse($@"{{""enabled"":true,""venue"":""{port}"",""balance_minor"":10000000,""balance_text"":""100000.00cr"",""next_after"":null,""listings"":[{string.Join(",", rows)}]
                {(withShops ? $@",""shops"":[{string.Join(",", shops)}]" : string.Empty)},
                ""ship"":{{""hull_id"":""#77"",""unit"":""tacsim.unit.dray"",""docked"":true,""berth_state"":""docked"",""port"":""{port}"",""voyage"":null,
                ""stowage"":{{""cargo_kg"":0,""cargo_limit_kg"":100000,""tank_kg"":{tank * 1000},""tank_limit_kg"":80000,""stores_days"":{stores},""stores_limit_days"":120,""items"":[{hold}]}}}}}}");
        }

        private static readonly Dictionary<string, string> RoomNames = TacSimReference.MarketPortIds.SelectMany(port => TacSimReference.At("ports", port, "shops").AsArray())
            .SelectMany(shop => shop["rooms"].AsArray()).Select(room => room.AsString()).Distinct().ToDictionary(room => room, room =>
                room == Exchange ? "Exchange Hall" : room == Chandlery ? "Co-op Chandlery" : room == Dockmaster ? "Dockmaster's Office" : room == Registry ? "Registry & Co-op Desk" : room.Substring(9));

        private static string Lot(string good, int tonnes) =>
            $@"{{""good"":""{good}"",""label"":""{good}"",""qty"":{tonnes},""movable_qty"":{tonnes},""unit"":""t"",""unit_mass_kg"":1000,""total_mass_kg"":{tonnes * 1000}}}";

        private void IsAt(string port, string hold = "", int tank = 20, int stores = 100) => Trade.ApplyPortTradeFeed(Frame(port, hold, tank, stores));

        private void Wants(params (string Good, int Quantity)[] goods) => WantsOf("market_purchase", Trade.ActiveVenue, goods);

        private void WantsOf(string kind, string port, params (string Good, int Quantity)[] goods) => Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
            $@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{{""key"":""tacsim.quests.sample/quest.sample"",""title"":""A sample"",""category"":""optional"",
                ""giver_id"":""{KeeperId(Rosalind)}"",""giver_name"":""{Rosalind}"",""turn_in_id"":""{KeeperId(Rosalind)}"",""turn_in_name"":""{Rosalind}"",""checkpoints"":[{string.Join(",", goods.Select(good =>
                $@"{{""id"":""{good.Good}"",""title"":""Trade {good.Good}"",""instructions"":"""",""room_entry"":""{Exchange}"",""room_name"":""Exchange Hall"",""checked"":false,""live_ready"":false,
                ""objective"":{{""kind"":""{kind}"",""market"":""{port}"",""commodity"":""{good.Good}"",""quantity"":{good.Quantity}}}}}"))}]}}]}}")));

        private void StandsIn(string room, string pack = Ceres, params string[] people)
        {
            var contents = people.Select(name => $@"{{""id"":""{KeeperId(name)}"",""name"":""{name}""}}");
            var npcs = people.Select(name => $"\"{KeeperId(name)}\"");
            _coord.SimulateServerRoomViewForTests(MushProtocol.ParseRoomView(JsonNode.Parse($@"{{""id"":""#1"",""name"":""{room}"",""contents"":[{string.Join(",", contents)}],
                ""occupants"":{{""npcs"":[{string.Join(",", npcs)}],""players"":[]}},""ambient"":{{""atlas"":{{""entry"":""{room}"",""neighborhood_pack"":""{pack}""}}}}}}")));
        }

        // ---- What the player does and sees ----

        private void Invoke(string method, params object[] args) =>
            typeof(TacSimGameCoordinator).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(_coord, args);

        private void TalksTo(string name)
        {
            var who = new GameObject(name).AddComponent<WorldInteractable>();
            who.transform.SetParent(_root.transform, false);
            who.kind = InteractableKind.NpcActor;
            who.actorId = KeeperId(name);
            who.commandOrKey = name;
            Invoke("OpenNpcConversationModal", who);
        }

        private Transform Named(string name) => Hud.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
        private static string Label(Button button) => button.GetComponentInChildren<Text>(true).text;
        private Button[] Buttons => Hud.GetComponentsInChildren<Button>().ToArray();
        private string[] Talk => Hud.Talks.Panel.ActsPane.Column.Labeled().Select(one => one.Label).ToArray();
        private TacSimKitKind KindOf(string label) => Hud.DetailModalButton(label).GetComponent<TacSimKitTouch>().On.Kind;
        private void Press(string label)
        {
            Time.unscaledTime += TacSimKitDesk.HoldSeconds;
            Buttons.First(button => Label(button) == label).onClick.Invoke();
        }
        private void Asks(string command) => _coord.ExecutePlayerCommand(command);

        private string Pill(string filter) => Label(Named("ExchangeFilter_" + filter).GetComponent<Button>());
        private Button ShopButton => Named("ExchangeShopBtn").GetComponent<Button>();
        private string Strip => Named("ExchangeHiddenBanner").gameObject.activeSelf ? Named("ExchangeHiddenBanner").GetComponentInChildren<Text>().text : string.Empty;
        private Text[] Rows => Hud.ListingsScrollRectForTests.content.Cast<Transform>().Where(card => card.gameObject.activeSelf && card.name.StartsWith("Listing_"))
            .Select(card => card.GetComponentsInChildren<Text>().First(text => text.text.Contains("ASK #") || text.text.Contains("BID #"))).ToArray();
        private (string Shop, string Title, int Rows) Window => (Trade.OpenShop?.Id, Hud.TradeTitleSnapshot, Rows.Length);

        // ---- What a window lists ----

        private static readonly object[] Counts =
        {
            new object[] { "ceres", "metals 7, ice 3, stores 2, arms 17, assay 22" },
            new object[] { "stickney", "metals 8, parts 15, rounds 8, stores 1" },
            new object[] { "luna", "metals 3, instruments 2, ice 2, stores 2" },
            new object[] { "deimos", "reserve 4, bonded 2" },
            new object[] { "isidis", "fuel 1" },
            new object[] { "titan", "company 5, stores 1, townships 2" },
        };

        [TestCaseSource(nameof(Counts))]
        public void EachKeeperOpensTheirOwnShop_WithAllOfItsRows(string port, string expected)
        {
            IsAt(port);
            var seen = new List<string>();
            foreach (var shop in Trade.Shops.ToList())
            {
                TalksTo(shop.KeeperName);
                Press($"Open shop: {shop.Name}");
                Assert.AreEqual((shop.Id, shop.Title), (Window.Shop, Window.Title));
                Assert.AreEqual($"ALL ({Rows.Length})", Pill("All"));
                Assert.Greater(Rows.Length, 0);
                Assert.AreEqual(string.Empty, Strip);
                seen.Add($"{shop.Id} {Rows.Length}");
                Hud.TryCloseTopmostModal();
            }
            Assert.AreEqual(expected, string.Join(", ", seen));
        }

        [Test]
        public void AShopHasItsTitleAndCounts_AndOneButtonShowsTheWholePort()
        {
            IsAt("ceres");
            Invoke("OpenServiceDeskModal", "desk:shop:arms");
            Assert.AreEqual(("arms", "ARMS AND PARTS (INES ZABALA-QUINN)", 17), Window);
            Assert.AreEqual(("ALL (17)", "BUY (4)", "SELL (13)"), (Pill("All"), Pill("BuyAsks"), Pill("SellBids")));
            Assert.IsFalse(Named("ExchangeFilter_Spreads").gameObject.activeSelf);
            StringAssert.DoesNotContain("Dockmaster", Rows[0].text);

            Named("ExchangeFilter_BuyAsks").GetComponent<Button>().onClick.Invoke();
            StringAssert.Contains("13 bids to sell to are hidden", Strip, "rows of another shop are not hidden rows");

            Assert.AreEqual("WHOLE PORT", Label(ShopButton));
            ShopButton.onClick.Invoke();
            Assert.AreEqual(((string)null, "PORT EXCHANGE & SHIP LOGISTICS", 29), Window);
            Assert.AreEqual("ALL (29)", Pill("All"));
            Assert.IsTrue(Named("ExchangeFilter_Spreads").gameObject.activeSelf);
            Assert.IsTrue(Rows.Any(row => row.text.Contains("[A house · Ice and fuel, Exchange Hall]")), Rows[0].text);

            Assert.AreEqual("ARMS AND PARTS", Label(ShopButton));
            ShopButton.onClick.Invoke();
            Assert.AreEqual(("arms", 17), (Window.Shop, Window.Rows));
        }

        [Test]
        public void TheWholePortHasOneLineForTheMineralsThatAreNotAboard_AndItsButtonOpensTheirShop()
        {
            string Line() => string.Join("|", Hud.ListingsScrollRectForTests.content.Cast<Transform>().Where(row => row.gameObject.activeSelf && row.name == "FoldedShopRow")
                .Select(row => row.GetComponentsInChildren<Text>().First().text));
            string Titles() => string.Join("|", Rows.Select(row => row.text));
            IsAt("ceres");
            Asks(TacSimShops.OpenWholePort);
            Assert.AreEqual(29, Rows.Length);
            Assert.AreEqual("Minerals and finds: 22 bids at the Registry & Co-op Desk", Line());
            string sells = Pill("SellBids");
            Named("ExchangeFilter_BuyAsks").GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual(string.Empty, Line(), "they are bids");
            StringAssert.Contains(sells.Substring(6, sells.Length - 7) + " bids to sell to are hidden", Strip);

            IsAt("ceres", string.Join(",", Lot("star_iron_ore", 10), Lot("smelling_salt_ore", 5)));
            Asks(TacSimShops.OpenWholePort);
            Assert.AreEqual(("ALL (31)", 31), (Pill("All"), Rows.Length));
            StringAssert.Contains("STAR IRON", Rows[0].text + Rows[1].text);
            StringAssert.Contains("SMELLING SALT", Rows[0].text + Rows[1].text);
            StringAssert.DoesNotContain("RUST CAKE", Titles());
            Assert.AreEqual("Minerals and finds: 20 more bids at the Registry & Co-op Desk", Line());

            Press("OPEN SHOP");
            Assert.AreEqual(("assay", 22, string.Empty), (Window.Shop, Window.Rows, Line()));
            StringAssert.Contains("STAR IRON", Rows[0].text + Rows[1].text, "what is aboard stands first");
            StringAssert.Contains("SMELLING SALT", Rows[0].text + Rows[1].text);
        }

        [Test]
        public void AStripCountsCasesAsTheOtherClientsDo()
        {
            IsAt("ceres", Lot("star_iron_ore", 10).Replace(@"""unit"":""t""", @"""unit"":""case"""));
            Asks(TacSimShops.OpenWholePort);
            StringAssert.Contains("10 cases star iron", Named("ExchangeSellCargoBanner").GetComponentInChildren<Text>().text.ToLowerInvariant());
            Assert.IsTrue(Buttons.Select(Label).Any(label => label.StartsWith("SELL 10 cases (+")), string.Join("|", Buttons.Select(Label)));
            Assert.AreEqual("3|300.00cr each|70.00cr/t|1 case|2 boxes|1 crew-day|0 crew-days|51 t", string.Join("|", TacSimFeedWords.Amount(3, "each"), TacSimFeedWords.Rate("300.00cr", "each"), TacSimFeedWords.Rate("70.00cr", "t"), TacSimFeedWords.Amount(1, "case"), TacSimFeedWords.Amount(2, "box"),
                TacSimFeedWords.Amount(1, "crew_day"), TacSimFeedWords.Amount(0, "crew_day"), TacSimFeedWords.Amount(51, "t")));
        }

        [Test]
        public void AnOlderServerHasNoShops_AndTheWindowIsThatOfTheWholePort()
        {
            Trade.ApplyPortTradeFeed(Frame("ceres", withShops: false));
            Invoke("OpenServiceDeskModal", "desk:shop:arms");
            Assert.AreEqual(((string)null, "PORT EXCHANGE & SHIP LOGISTICS", 51), Window);
            Assert.IsFalse(ShopButton.gameObject.activeSelf);
            Assert.IsTrue(Named("ExchangeFilter_Spreads").gameObject.activeSelf);
            TalksTo(Dov);
            Assert.IsTrue(Talk.Contains("Open shop: Co-op Chandlery"), string.Join("|", Talk));
        }

        [Test]
        public void SellAllCountsTheWholeHoldInEveryShop()
        {
            IsAt("ceres", string.Join(",", Lot("ice_ore", 5), Lot("metal_ore", 10), Lot("carbon_ore", 5)));
            string all = null;
            foreach (string shop in new[] { "metals", "ice", "stores", "arms", null })
            {
                Hud.OpenTradeAndSailingModal("PORT", openSailingTab: false, shop);
                string label = Buttons.Select(Label).SingleOrDefault(one => one.StartsWith("SELL ALL 3 LOTS"));
                Assert.IsNotNull(label, shop);
                Assert.AreEqual(all ??= label, label, shop);
            }
        }

        [Test]
        public void TheLoaderOfCargoStandsInTheShopOfItsGood()
        {
            var frame = Frame("ceres");
            frame["market_bulletins"] = JsonNode.Parse(@"{""published_ic_day"":24,""age_ic_hours"":1,""cadence"":""daily"",""by_good"":{""metals"":[
                {""venue"":""stickney"",""port_id"":""stickney"",""port_name"":""Stickney Yards"",""best_bid_minor"":28000,""best_bid_text"":""280.00cr"",""best_bid_qty"":40,""is_current_port"":false}]}}");
            Trade.ApplyPortTradeFeed(frame);
            Hud.OpenTradeAndSailingModal("PORT", openSailingTab: false);
            Assert.IsTrue(Hud.IsExchangeProfitLoadVisible, "the whole port");
            Hud.ShowShop("metals");
            Assert.IsTrue(Hud.IsExchangeProfitLoadVisible, "metals");
            Hud.ShowShop("ice");
            Assert.IsFalse(Hud.IsExchangeProfitLoadVisible, "ice");
        }

        // ---- The quest ----

        [Test]
        public void AQuestForAnotherShopIsNamedByTheStrip_AndItsButtonOpensThatShop()
        {
            IsAt("ceres");
            Wants((Fuel, 40));
            Invoke("OpenServiceDeskModal", "desk:shop:stores");
            Assert.AreEqual("Your quest's reaction mass is at Ice and fuel, Exchange Hall.", Strip);
            Press("OPEN SHOP");
            Assert.AreEqual(("ice", 3, string.Empty), (Window.Shop, Window.Rows, Strip));
        }

        [Test]
        public void AQuestWithTwoGoodsGoesByTheGoodOfTheOpenShop()
        {
            IsAt("ceres", tank: 0, stores: 0);
            Wants(("metals", 60), (Fuel, 40), ("provisions", 30));
            Invoke("OpenServiceDeskModal", "desk:shop:stores");
            Assert.AreEqual(string.Empty, Strip);
            StringAssert.Contains("PROVISIONS", Named("ExchangeQuestNeedBanner").GetComponentInChildren<Text>().text);
            IsAt("ceres", tank: 0, stores: 30);
            StringAssert.StartsWith("Your quest's metal concentrate is at Metals and ore, Exchange Hall.", Strip);
        }

        [Test]
        public void AButtonWithoutAKeeperOpensTheShopOfTheQuest_ThenThatOfTheRoom_ThenTheWholePort()
        {
            IsAt("ceres");
            StandsIn(Dockmaster);
            Asks("ui:open_exchange");
            Assert.AreEqual("arms", Window.Shop);
            // The Chandlery has a counter for ice too, and its keeper stands in the Hall.
            StandsIn(Chandlery);
            Asks("ui:open_exchange");
            Assert.AreEqual("stores", Window.Shop);
            // Two keepers stand here.
            StandsIn(Exchange);
            Asks("ui:open_exchange");
            Assert.IsNull(Window.Shop);
            Wants((Fuel, 40));
            Asks("ui:open_exchange");
            Assert.AreEqual("ice", Window.Shop);
            Asks(TacSimShops.OpenWholePort);
            Assert.AreEqual(((string)null, 29), (Window.Shop, Window.Rows));
        }

        [Test]
        public void AKeeperOffersOnlyTheGoodsOfTheirShop()
        {
            IsAt("ceres", string.Join(",", Lot("ice_ore", 5), Lot("metal_ore", 10)));
            string Offers(string name)
            {
                TalksTo(name);
                return string.Join("|", Talk);
            }
            StringAssert.DoesNotContain("reaction mass", Offers(Dov));
            StringAssert.Contains("provisions", Offers(Dov));
            StringAssert.DoesNotContain("reaction mass", Offers(Margit));
            StringAssert.Contains("Sell 10 t metal ore", Offers(Margit));
            StringAssert.DoesNotContain("ice ore", Offers(Margit));
            StringAssert.Contains("reaction mass", Offers(Rosalind));
            StringAssert.Contains("Sell 5 t ice ore", Offers(Rosalind));
            StringAssert.DoesNotContain("metal", Offers(Rosalind));
        }

        [Test]
        public void AKeeperSaysWhereTheGoodOfTheQuestIs_AndOpensThatShop()
        {
            IsAt("ceres");
            Wants((Fuel, 40));
            TalksTo(Dov);
            Assert.IsFalse(Talk.Any(label => label.Contains("reaction mass")), string.Join("|", Talk));
            StringAssert.Contains("Your quest's reaction mass is at Ice and fuel, Exchange Hall.", Hud.DetailModalBodySnapshot);
            Assert.AreEqual(TacSimKitKind.Quest, KindOf("Open shop: Ice and fuel"));
            Press("Open shop: Ice and fuel");
            Assert.AreEqual("ice", Window.Shop);
            TalksTo(Rosalind);
            Assert.AreEqual(TacSimKitKind.Quest, KindOf(Talk.First(label => label.EndsWith("t reaction mass"))));
        }

        [TestCase("market_purchase", "provisions", "Bought at Ceres")]
        [TestCase("market_sale", "metals", "Sold at Ceres")]
        public void AStepOfAnotherPortLeadsToNoShopHere(string kind, string good, string where)
        {
            // What all keepers offer. For a sale the goods are aboard, and the stores for the trip.
            string Offers()
            {
                if (kind == "market_sale") IsAt("stickney", Lot(good, 30));
                else IsAt("stickney", stores: 0);
                return string.Join("|", Trade.Shops.ToList().SelectMany(shop =>
                {
                    TalksTo(shop.KeeperName);
                    return Talk.Select(label => $"{KindOf(label)} {label}");
                }));
            }
            IsAt("stickney", stores: 0);
            StandsIn("room.p01_arrivals", Stickney);
            Assert.IsTrue(Trade.Listings.Exists(row => row.GoodCode == good && row.IsWantedBid == (kind == "market_sale")), "Stickney trades it");
            WantsOf(kind, "stickney", (good, 30));
            Assert.IsNotNull(Hud.PickShop());
            StringAssert.Contains(kind == "market_sale" ? "Quest Sell " : "Quest Buy ", Offers());
            IsAt("stickney", stores: 0);
            WantsOf(kind, "ceres", (good, 30));
            Assert.IsNull(Hud.PickShop());
            Hud.OpenTradeAndSailingModal("PORT", openSailingTab: false, "rounds");
            Assert.AreEqual(string.Empty, Strip);
            Hud.ShowShop(null);
            Assert.AreEqual(0, Hud.HighlightedQuestListingCount);
            StringAssert.Contains(where, Named("ExchangeQuestNeedBanner").GetComponentInChildren<Text>().text);
            string offers = Offers();
            StringAssert.DoesNotContain("Quest ", offers);
            Assert.IsFalse(Hud.QuestJournal.TradesIn(Trade, "room.p08_exchange"));

            // Too little money to buy it here is not in the way.
            var poor = Frame("stickney", stores: 0);
            poor["balance_minor"] = JsonNode.FromLong(0);
            poor["market_bulletins"] = JsonNode.Parse($@"{{""published_ic_day"":24,""age_ic_hours"":1,""cadence"":""daily"",""by_good"":{{""{good}"":[
                {{""venue"":""stickney"",""port_id"":""stickney"",""port_name"":""Stickney Yards"",""best_ask_minor"":28000,""best_ask_text"":""280.00cr"",""best_ask_qty"":40,""is_current_port"":true}}]}}}}");
            Trade.ApplyPortTradeFeed(poor);
            Hud.OpenTradeAndSailingModal("PORT", openSailingTab: false);
            StringAssert.Contains(where, Named("ExchangeQuestNeedBanner").GetComponentInChildren<Text>().text);
            StringAssert.DoesNotContain("Short ", Hud.QuestJournal.TrackerDetailSnapshot);
        }

        [Test]
        public void AKeeperOpensTheirShop_AfterTheWindowWasOpenAtAnotherPort()
        {
            IsAt("ceres");
            Hud.OpenTradeAndSailingModal("PORT", openSailingTab: false);
            Hud.TryCloseTopmostModal();
            IsAt("stickney");
            Wants(("industrial_parts", 5));
            TalksTo(Wren);
            Press("Open shop: Fittings and parts");
            Assert.AreEqual(("parts", 15), (Window.Shop, Window.Rows));
        }

        [Test]
        public void AKeeperOfTwoShopsHasAButtonForEach_TheOneOfTheQuestFirst()
        {
            string[] Shops() => Talk.Where(label => label.StartsWith("Open shop")).ToArray();
            IsAt("stickney");
            TalksTo(Wren);
            CollectionAssert.AreEqual(new[] { "Open shop: Fittings and parts", "Open shop: Rounds and decoys" }, Shops());
            Wants(("ammo_ap_30", 40));
            TalksTo(Wren);
            CollectionAssert.AreEqual(new[] { "Open shop: Rounds and decoys", "Open shop: Fittings and parts" }, Shops());
        }

        [Test]
        public void TheQuestBoxOfAKeeperHasAButtonForTheirShop()
        {
            IsAt("ceres");
            Wants((Fuel, 40));
            Assert.IsTrue(Hud.QuestJournal.OpenNpcQuestDialog(KeeperId(Rosalind)));
            QuestPageRig.Later();
            Press("Open shop: Ice and fuel");
            Assert.AreEqual("ice", Window.Shop);
            Assert.IsFalse(Named("NpcQuestDialogModal").gameObject.activeSelf);

            Hud.QuestJournal.OpenQuestDialogByKey("tacsim.quests.sample/quest.sample");
            StringAssert.DoesNotContain("Open shop", Hud.QuestJournal.DialogBodySnapshot, "nobody stands there");
        }

        // ---- The station ----

        private WorldInteractable[] Desks(string room)
        {
            Assert.IsTrue(_coord.StationWorld.TryGetRoomCounterFootprint(room, out var counter));
            var mid = _coord.StationWorld.AtlasToUnity(counter.CenterAtlasX, 0f, counter.CenterAtlasY);
            return _coord.StationWorld.GetComponentsInChildren<WorldInteractable>(true)
                .Where(desk => desk.kind == InteractableKind.StationServiceDesk && Mathf.Abs(desk.transform.position.z - mid.z) < 0.1f &&
                    Mathf.Abs(desk.transform.position.x - mid.x) < counter.HalfWidthX && Mathf.Abs(desk.transform.position.y - counter.TopWorldY) < 1.2f)
                .OrderBy(desk => desk.transform.position.x).ToArray();
        }

        [TestCase(Ceres, Exchange, "desk:shop:metals|desk:shop:ice")]
        [TestCase(Ceres, Dockmaster, "desk:dockmaster|desk:shop:arms")]
        [TestCase(Ceres, "room.c05_registry", "desk:coop|desk:shop:assay")]
        [TestCase(Stickney, "room.p11_service", "desk:refit|desk:shop:parts|desk:shop:rounds")]
        [TestCase(Stickney, "room.p08_exchange", "desk:shop:metals|desk:shop:parts")]
        [TestCase("neighborhood.isidis_concession", "room.i04_tank_farm", "desk:shop:fuel")]
        public void ACounterHasAPartForEachUse_AndTogetherTheyHaveItsSize(string pack, string room, string uses)
        {
            _coord.StationWorld.BuildStation(null, pack);
            var desks = Desks(room);
            Assert.AreEqual(uses, string.Join("|", desks.Select(desk => desk.commandOrKey)));
            _coord.StationWorld.TryGetRoomCounterFootprint(room, out var counter);
            Assert.AreEqual(counter.HalfWidthX * 2f, desks.Sum(desk => desk.transform.localScale.x), 0.01f);
            for (int i = 1; i < desks.Length; i++)
                Assert.AreEqual(desks[i - 1].transform.position.x + desks[i - 1].transform.localScale.x, desks[i].transform.position.x, 0.01f);
        }

        [Test]
        public void AKeeperStandsAtTheirPart_AndNobodyElseThere()
        {
            StandsIn(Exchange, Ceres, "A visitor", Margit, Rosalind, "Another visitor");
            var figures = _coord.StationWorld.GetActiveRoomTargetables().Where(one => one.kind == InteractableKind.NpcActor).ToDictionary(one => one.commandOrKey, one => one.transform.position);
            var desks = Desks(Exchange);
            Assert.AreEqual(desks[0].transform.position.x, figures[Margit].x, 0.01f);
            Assert.AreEqual(desks[1].transform.position.x, figures[Rosalind].x, 0.01f);
            Assert.AreEqual(4, figures.Count);
            foreach (var one in figures)
                foreach (var other in figures.Where(other => other.Key != one.Key))
                    Assert.Greater(Vector3.Distance(one.Value, other.Value), 0.79f, $"{one.Key} and {other.Key}");
        }

        [Test]
        public void TheGoldMarkIsOverTheShopThatTradesTheGood()
        {
            float MarkX() => _coord.StationWorld.transform.Find("QuestDeskMark").position.x;
            IsAt("ceres");
            Wants((Fuel, 40));
            StandsIn(Exchange);
            var desks = Desks(Exchange);
            Assert.AreEqual(desks[1].transform.position.x, MarkX(), 0.01f);
            Wants(("metals", 40));
            StandsIn(Exchange);
            Assert.AreEqual(desks[0].transform.position.x, MarkX(), 0.01f);
            // A quest that is there for no good goes to the desk of the room itself.
            _coord.StationWorld.MarkQuestDesk(Dockmaster);
            Assert.AreEqual(Desks(Dockmaster)[0].transform.position.x, MarkX(), 0.01f);
            // Nobody in the Office trades metals, so the mark is over the middle.
            _coord.StationWorld.MarkQuestDesk(Dockmaster, "metals");
            Assert.AreEqual(Desks(Dockmaster).Average(desk => desk.transform.position.x), MarkX(), 0.01f);
        }
    }

    public sealed partial class TacSimPortFeedTests
    {
        /// <summary>The first page has 20 of the 29 rows of Ceres, and here the second has only rows of other shops.</summary>
        private void HasPages(params (string Good, string Shop)[] second)
        {
            var more = TradeFrame.Clone();
            var rows = JsonNode.NewArray();
            int id = 8;
            foreach (var (good, shop) in second)
            {
                var row = TradeFrame["listings"][0].Clone();
                row["id"] = JsonNode.FromLong(id--);
                row["good"] = row["good_label"] = JsonNode.FromString(good);
                row["shop"] = JsonNode.FromString(shop);
                rows.Add(row);
            }
            more["listings"] = rows;
            more["next_after"] = JsonNode.Null;
            _server.Frames["port.trade after"] = more;
            var first = JsonNode.NewArray();
            foreach (var row in TradeFrame["listings"].AsArray().Where(row => row.Str("shop") != "stores")) first.Add(row);
            TradeFrame["listings"] = first;
        }

        private string ShopWords => string.Join("|", _coord.Hud.ListingsScrollRectForTests.content.GetComponentsInChildren<Text>().Select(text => text.text));

        [Test]
        public void AShopSaysThatItHasNothingOnlyWhenTheBoardIsReadToItsEnd()
        {
            HasPages(("metal_ore", "metals"));
            OpenClient();
            Follow();
            _coord.Hud.OpenTradeAndSailingModal("PORT", openSailingTab: false, "stores");
            StringAssert.Contains("Reading the rest of the board...", ShopWords);
            Frames(3);
            StringAssert.Contains("This shop sells and buys nothing now.", ShopWords);
        }

        [Test]
        public void TheRowsOfOtherShopsDoNotStopTheReadingOfAShop()
        {
            HasPages(("provisions", "stores"));
            var many = TradeFrame["listings"];
            for (int id = 1000; id < 1100; id++)
            {
                var row = many[0].Clone();
                row["id"] = JsonNode.FromLong(id);
                many.Add(row);
            }
            OpenClient();
            Follow();
            _coord.Hud.OpenTradeAndSailingModal("PORT", openSailingTab: false);
            Frames(3);
            Assert.IsTrue(Trade.NextAfterListingId.HasValue, "the whole port is read to 100 rows");
            _coord.Hud.ShowShop("stores");
            Frames(3);
            Assert.IsFalse(Trade.NextAfterListingId.HasValue);
            StringAssert.Contains("PROVISIONS", ShopWords);
        }

        [Test]
        public void AGoodOnAPageThatIsNotReadHasItsShopAlready()
        {
            // The bids for ores are on the second page.
            OpenClient();
            Follow();
            Assert.IsFalse(Trade.Listings.Exists(row => row.GoodCode == "ice_ore"));
            HasQuests(QuestOf(Stock, @"{""id"":""sell_ice"",""title"":""Sell the ice ore"",""checked"":false,""live_ready"":false,""objective"":{""kind"":""market_sale"",""market"":""ceres"",""commodity"":""ice_ore"",""quantity"":5}}"));
            Assert.AreEqual("ice", _coord.Hud.PickShop());
        }

        [Test]
        public void TopUpAllBuysTheSameInAShopAsInTheWholePort()
        {
            HasEmptyTanks();
            OpenTrade(TradeTerminalTab.Exchange);
            ReadChart();
            Trade.SelectedDestinationPort = "stickney";
            Frames(3);
            string Label() => _coord.Hud.IsExchangeRouteTopUpAllVisible ? _coord.Hud.ExchangeRouteTopUpAllLabelSnapshot : null;
            _coord.Hud.ShowShop(null);
            string whole = Label();
            Assert.IsNotNull(whole);
            _coord.Hud.ShowShop("arms");
            Assert.AreEqual(whole, Label());
        }
    }
}
