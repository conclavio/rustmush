using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>
    /// Every quest of the game that trades, step by step, with the player and the ship at each place and with nothing, a part or all of the load aboard.
    /// The band, the marked rows, the line of the ship, the notes in the hold and the picked trip have to name the same good, port and amount.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimTradeQuestsTests
    {
        private const string Stores = "provisions", Fuel = "propellant";
        private static readonly string[] TradeKinds = { "trade", "market_purchase", "market_sale" };

        /// <summary>Where the player and the ship are. The third port buys and sells everything, and no quest trades there.</summary>
        private sealed class Place
        {
            public string Name, Venue, ShipPort, Aboard = string.Empty, State = "docked", Voyage = "null";
            public override string ToString() => Name;
        }

        private static readonly Place[] Places =
        {
            new Place { Name = "at Ceres", Venue = "ceres", ShipPort = "ceres_port" }, new Place { Name = "at Stickney", Venue = "stickney", ShipPort = "stickney_port" },
            new Place { Name = "at a third port", Venue = "luna", ShipPort = "luna_port" },
            new Place { Name = "aboard at Ceres", ShipPort = "ceres_port", Aboard = "Ceres Freeport" }, new Place { Name = "aboard at Stickney", ShipPort = "stickney_port", Aboard = "Stickney Yards" },
            new Place { Name = "at Ceres, the ship at Stickney", Venue = "ceres", ShipPort = "stickney_port" },
            new Place { Name = "cleared at Ceres", Venue = "ceres", ShipPort = "ceres_port", Voyage = @"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}" },
            new Place { Name = "under way", State = "under_way", Voyage = @"{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""leg"":1,""legs"":1,""eta_real_seconds"":60}" },
        };

        /// <summary>What was done for the step: what lies in the hold, what of all that was bought since the quest was accepted, and what was sold at its port.</summary>
        private sealed class Load
        {
            public string Name;
            public Func<int, int> Held, Bought, Sold = _ => 0;
        }

        private static readonly Load[] Loads =
        {
            new Load { Name = "nothing", Held = _ => 0, Bought = _ => 0 },
            new Load { Name = "an older load of it", Held = all => all, Bought = _ => 0 },
            new Load { Name = "a part", Held = all => (all + 1) / 2, Bought = all => (all + 1) / 2 },
            new Load { Name = "a part, and an older load", Held = all => all, Bought = all => (all + 1) / 2 },
            new Load { Name = "all", Held = all => all, Bought = all => all },
            new Load { Name = "all, and a part of it is sold", Held = all => all - all / 2, Bought = all => all, Sold = all => all / 2 },
        };

        private static JsonNode Number(long number) => JsonNode.FromLong(number);

        /// <summary>What the server counts of a step (`quest/progress.rs`), or null for one that is met.</summary>
        private static JsonNode ProgressOf(JsonNode step, Load load, int aboard)
        {
            string kind = step["objective"].Str("kind"), good = step["objective"].Str("commodity");
            int all = step["objective"].Int("quantity", 0), bought = load.Bought(all), sold = load.Sold(all), have;
            string stage = null;
            if (kind == "market_purchase") have = good == Stores || good == Fuel ? aboard : bought;
            else if (kind == "market_sale") have = sold;
            else (have, stage) = bought >= all ? (sold, "sell") : (bought, "buy");
            return have >= all ? null : RecordedPortServer.Object(("have", Number(have)), ("need", Number(all)), ("pending", Number(0)), ("stage", stage == null ? JsonNode.Null : JsonNode.FromString(stage)));
        }

        private sealed class Step
        {
            public string Pack, Entry, Kind, Good, BoughtAt, SoldAt;
            public int At, All;
            public override string ToString() => $"{Entry} step {At + 1}";
        }

        private static readonly Lazy<List<Step>> Steps = new Lazy<List<Step>>(() => QuestFrames.All.SelectMany(quest =>
            QuestFrames.InHand(quest.Pack, quest.Entry, 0)["checkpoints"].AsArray().Select((step, at) => (Objective: step["objective"], At: at)).Where(step => TradeKinds.Contains(step.Objective.Str("kind"))).Select(step => new Step
            {
                Pack = quest.Pack, Entry = quest.Entry, At = step.At, Kind = step.Objective.Str("kind"), Good = step.Objective.Str("commodity"), All = step.Objective.Int("quantity", 0),
                BoughtAt = step.Objective.Str("kind") == "market_purchase" ? step.Objective.Str("market") : step.Objective.Str("origin", string.Empty),
                SoldAt = step.Objective.Str("kind") == "market_sale" ? step.Objective.Str("market") : step.Objective.Str("destination", string.Empty),
            })).ToList());

        private static string Port(string id) => TacSimTradeAndShipState.FormatArrivalPortDisplayName(id);
        private static string NameOf(TradeCallStage stage, string good) => TacSimShops.ShortLabel(TacSimTradeWords.NameOf(stage.Trade, good, null, isAsset: false));
        private static string Unit(string good) => TacSimReference.Text("goods", good, "unit");
        private static string Goods(TradeCallStage stage, string good, int amount) => TacSimTradeWords.Goods(amount, Unit(good), NameOf(stage, good));

        /// <summary>The quest as the server has it while this step is open and what comes before it is recorded.</summary>
        private static JsonNode QuestOf(Step step, Load load, int tank, int stores)
        {
            var steps = QuestFrames.InHand(step.Pack, step.Entry, step.At)["checkpoints"].AsArray();
            var met = new List<string>();
            var counts = new Dictionary<int, JsonNode>();
            for (int i = step.At; i < steps.Count; i++)
            {
                if (!TradeKinds.Contains(steps[i]["objective"].Str("kind"))) continue;
                // The load is that of the open step.
                bool isOfLoad = steps[i]["objective"].Str("commodity") == step.Good;
                string good = steps[i]["objective"].Str("commodity");
                var progress = ProgressOf(steps[i], isOfLoad ? load : Loads[0], good == Fuel ? tank : good == Stores ? stores : 0);
                if (progress == null) met.Add(steps[i].Str("id"));
                else counts[i] = progress;
            }
            var quest = QuestFrames.InHand(step.Pack, step.Entry, step.At, alsoMet: met.ToArray());
            foreach (var one in counts) quest["checkpoints"][one.Key]["progress"] = one.Value;
            return quest;
        }

        private static void Put(TradeCallStage stage, Place place, IEnumerable<string> goods, string aboard, int held, int tank, int stores)
        {
            (stage.Venue, stage.ShipPort, stage.Aboard, stage.State, stage.Voyage) = (place.Venue, place.ShipPort, place.Aboard, place.State, place.Voyage);
            (stage.Tank, stage.Stores, stage.Limit, stage.Credits) = (tank, stores, 900, 90_000_000L);
            bool isMarket = place.Venue != null;
            stage.Shops = isMarket ? $"{TradeCallStage.Ore},{TradeCallStage.Ice}" : string.Empty;
            int id = 60;
            // Everything is bought and sold everywhere, so that a mark at the wrong port shows.
            stage.Listings = !isMarket ? string.Empty : string.Join(",", goods.SelectMany(good =>
            {
                string shop = good == Fuel || good == Stores ? "ice" : "metals";
                return new[] { TradeCallStage.Ask(++id, good, 40, shop: shop), TradeCallStage.Bid(++id, good, 30, shop: shop) };
            }));
            stage.Cargo = held;
            stage.Items = held == 0 ? string.Empty : TradeCallStage.Lot(aboard, aboard, held, isMarket && place.ShipPort == $"{place.Venue}_port" ? 30 : 0);
            stage.Feed();
        }

        /// <summary>What the band says, taken from its own words.</summary>
        private sealed class Said
        {
            public string Does, Amount, Good, Port;
            private static readonly (string Does, string Pattern)[] Forms =
            {
                ("buy", @"^buy (?<a>[\d,]+ [\w-]+) (?:of|×) (?<g>.+?)(?: before the flight)?(?: · |$)"), ("sell", @"^sell (?<a>[\d,]+ [\w-]+) (?:of|×) (?<g>.+?)(?: here)?(?: · |$)"),
                ("bought at", @"^(?<a>[\d,]+ [\w-]+) (?:of|×) (?<g>.+?), bought at (?<p>.+?)(?: · |$)"), ("sold at", @"^(?<a>[\d,]+ [\w-]+) (?:of|×) (?<g>.+?), sold at (?<p>.+?)(?: · |$)"),
                ("haul", @"^(?<a>[\d,]+ [\w-]+) (?:of|×) (?<g>.+?) aboard for (?<p>[\w ]+?)(?:, the purchase is not recorded yet)?\."),
            };

            internal static Said Of(string words)
            {
                foreach (var (does, pattern) in Forms)
                    if (Regex.Match(words, pattern) is { Success: true } found) return new Said { Does = does, Amount = found.Groups["a"].Value, Good = found.Groups["g"].Value, Port = found.Groups["p"].Value };
                return null;
            }
        }

        private static void Check(TradeCallStage stage, Step step, Place place, string at, List<string> faults, string title)
        {
            var hud = stage.Hud;
            // A shop that is open lists its own rows alone. Then a line over them leads to the shop of the goods.
            var open = stage.Trade.OpenShop;
            var led = open == null ? null : hud.QuestRow(open.Id);
            bool IsLed(bool isBid, string good) => led != null && led.Shop != open.Id && led.IsWantedBid == isBid && led.GoodCode == good;
            void Fault(string what) => faults.Add($"{at}: {what}");
            hud.Exchange.Pick(TacSimTradeView.ForSale);
            var call = stage.Now;
            var said = call == null ? null : Said.Of(call.Words);
            string here = place.Venue ?? (place.Aboard.Length > 0 ? place.ShipPort.Replace("_port", string.Empty) : string.Empty);
            bool isShipHere = place.Venue != null && place.ShipPort == $"{place.Venue}_port", isWay = place.Voyage != "null";

            // The marked rows. Each of them stands in the band with its own amount.
            var marked = new List<(bool IsBid, string Good)>();
            foreach (var view in new[] { TacSimTradeView.ForSale, TacSimTradeView.Wanted })
            {
                hud.Exchange.Pick(view);
                var board = hud.Sale.Shown;
                foreach (var row in board?.Rows.Where(row => row.IsOfQuest) ?? Enumerable.Empty<TacSimKitTableRow>())
                {
                    var listing = board.Listings.First(one => row.Key == TacSimSaleBoard.RowName + one.ListingId);
                    marked.Add((listing.IsWantedBid, listing.GoodCode));
                    string words = Regex.Match(row.Second ?? string.Empty, @"for the quest: [^·]+").Value.Trim(), name = NameOf(stage, listing.GoodCode);
                    var amount = Regex.Match(words, @"^for the quest: ([\d,]+ [\w-]+) to (buy|sell)");
                    if (!amount.Success) Fault($"the row of {name} says no amount: {words}");
                    else if (call == null || !Regex.IsMatch(call.Words, $@"\b{Regex.Escape(amount.Groups[1].Value)} (of|×) (voyage )?{Regex.Escape(name.Replace("voyage ", string.Empty))}\b")) Fault($"the row says '{words}' of {name}, and the band '{call?.Words}'");
                    else if (said != null && said.Good == name && said.Does != amount.Groups[2].Value) Fault($"the row says '{words}' of {name}, and the band '{call.Words}'");
                }
            }
            var ports = Steps.Value.Where(one => one.Entry == step.Entry && one.Good == step.Good).ToList();
            // The counter of a talk with the keeper marks the same, or nothing.
            var (counterGood, counterSells, counterAmount) = hud.QuestOfTheCounter(open == null ? stage.Trade.Listings : stage.Trade.RowsOf(open), open?.Id);
            if (counterGood.Length > 0 && (said == null || said.Does != (counterSells ? "sell" : "buy") || said.Good != NameOf(stage, counterGood) || !counterSells && said.Amount != TacSimTradeWords.Amount(counterAmount, Unit(counterGood))))
                Fault($"the counter {(counterSells ? "sells" : $"buys {counterAmount} of")} {counterGood}, and the band says '{call?.Words}'");
            if (counterGood.Length == 0 && marked.Exists(row => said != null && row.Good == step.Good)) Fault($"the counter marks nothing for '{call.Words}'");
            string code = said == null ? null : TacSimReference.At("goods").AsObject().Keys.FirstOrDefault(good => NameOf(stage, good) == said.Good);
            if (said != null && code == null) Fault($"no good is called {said.Good}");
            if (said != null && place.Venue != null && said.Does is "buy" && !marked.Contains((false, code)) && !IsLed(false, code)) Fault($"nothing is marked for '{call.Words}'");
            if (said != null && isShipHere && said.Does is "sell" && !marked.Contains((true, code)) && !IsLed(true, code)) Fault($"no buyer is marked for '{call.Words}'");
            if (said != null && said.Port.Length > 0 && said.Port == Port(here)) Fault($"'{call.Words}' names the port where the player is");

            if (said != null && code == step.Good && (said.Does == "buy" && !ports.Exists(one => one.BoughtAt == here) || said.Does == "sell" && !ports.Exists(one => one.SoldAt == here))) Fault($"'{call.Words}' at the wrong port, or without its port");

            // The line of the ship is amber for what the band wants aboard, and for nothing else.
            var need = hud.NeedOfTheShip;
            var head = TacSimTerminalWords.Of(TradeTerminalTab.Exchange, TacSimTradeView.ForSale, default, stage.Trade, need, 0f);
            string part = head.QuestPart is { } range ? head.ShipLine.Substring(range.From, range.Length) : null;
            string wants = part == null ? null : NameOf(stage, need.Value.CommoditySlug);
            if (part != null && !(call != null && Regex.IsMatch(call.Words, $@"(buy|lacks) {Regex.Escape(TacSimTradeWords.Amount(need.Value.StillNeeded(stage.Trade), Unit(need.Value.CommoditySlug)))} (of|×) (voyage )?{Regex.Escape(wants.Replace("voyage ", string.Empty))}\b")))
                Fault($"the line of the ship marks '{part}' for {wants}, and the band says '{call?.Words}'");
            if (part == null && said?.Does == "buy" && !stage.Trade.IsShipElsewhere) Fault($"the line of the ship marks nothing for '{call.Words}'");

            // The hold.
            hud.Exchange.Pick(TacSimTradeView.InHold);
            foreach (var row in hud.HoldView.Rows)
            {
                string note = row.Quest == null ? "nothing" : $"{row.Quest} {row.QuestPort}";
                if (row.Quest == TacSimHoldNote.SellsHere && (said == null || said.Does != "sell" || said.Good != TacSimShops.ShortLabel(row.Name)) && call?.Title == title) Fault($"the hold sells {row.Name} here, and the band says '{call?.Words}'");
                if (said == null || row.Good != code) continue;
                if (said.Does == "sell" && isShipHere && row.Quest != TacSimHoldNote.SellsHere) Fault($"the band says '{call.Words}', and the hold {note}");
                if (said.Does is "sold at" or "haul" && (row.Quest != TacSimHoldNote.SellThere || Port(row.QuestPort) != said.Port)) Fault($"the band says '{call.Words}', and the hold {note}");
                if (row.Quest == TacSimHoldNote.SellThere && row.InSellAll) Fault($"Sell all takes {row.Name}, which the quest wants at {row.QuestPort}");
            }
            if (place.Venue != null && hud.QuestOnlySellsHere && said?.Does != "sell") Fault($"the window opens on the hold, and the band says '{call?.Words}'");

            // The way on.
            if (call?.Act?.Id == "call:sail" && call.Case != TacSimTradeCallCase.Record && (said == null || call.Act.Label != $"Sail to {said.Port}")) Fault($"'{call.Act.Label}' beside '{call.Words}'");
            if (said != null && said.Port.Length > 0 && !isWay && TacSimTradeTrip.Of(hud) is { } trip && trip.Name != said.Port) Fault($"the trip goes to {trip.Name}, and the band says '{call.Words}'");
            if (said?.Does == "haul" && !isWay && isShipHere && TacSimTradeTrip.Of(hud)?.TopUp is { Names: { } buys } && Regex.Match(call.Words, @"lacks (.+)\.") is var lacks && !buys.Contains(lacks.Success ? lacks.Groups[1].Value : "nothing"))
                Fault($"the supplies are '{buys}', and the band says '{call.Words}'");
        }

        private static void Show(TradeCallStage stage, params JsonNode[] quests)
        {
            stage.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(QuestFrames.Frame(quests)));
            stage.Hud.QuestJournal.TrackQuest(quests[0].Str("key"));
            if (!stage.Hud.IsTradePanelOpen) stage.Open();
        }

        private static string[] ShopsAt(Place place) => place.Venue == null ? new string[] { null } : new[] { null, "ice", "metals" };

        private static void None(List<string> faults, int checks) => Assert.IsEmpty(faults, $"{faults.Count} faults in {checks} checks\n{string.Join("\n", faults.Take(60))}");

        /// <summary>The quests that go to a landing site ask for what the flight lacks, whatever is short and whichever shop is open.</summary>
        [Test]
        public void BeforeAnExpeditionTheBandTheRowsAndTheSuppliesSayTheSameAmounts()
        {
            foreach (string site in new[] { "ahuna", "commons" }) PassageFeed.Need(site, 6, 8);
            var faults = new List<string>();
            int asked = 0, checks = 0;
            using var stage = new TradeCallStage();
            foreach (var (pack, entry) in QuestFrames.All)
            {
                var quest = QuestFrames.InHand(pack, entry, 0);
                int at = quest["checkpoints"].AsArray().FindIndex(step => step["objective"].Str("kind") is "survey" or "surface_mine");
                if (at < 0) continue;
                var step = new Step { Pack = pack, Entry = entry, At = at, Good = "none", BoughtAt = string.Empty, SoldAt = string.Empty };
                foreach (var place in Places)
                foreach (var (tank, stores) in new[] { (80, 90), (0, 90), (2, 90), (80, 0), (80, 3), (0, 0), (2, 3), (0, 3), (2, 0) })
                {
                    Put(stage, place, new[] { "metals", Fuel, Stores }, "metals", 0, tank, stores);
                    Show(stage, quest);
                    // With the lot of the quest picked there is nothing to set.
                    stage.Hud.Exchange.SetLot(25);
                    foreach (string shop in ShopsAt(place))
                    {
                        stage.Hud.ShowShop(shop);
                        checks++;
                        string where = $"{step}, {place}, {tank} t and {stores} crew-days, {shop ?? "the whole port"}";
                        Check(stage, step, place, where, faults, quest.Str("title"));
                        stage.Hud.Exchange.Pick(TacSimTradeView.ForSale);
                        var call = stage.Now;
                        if (call?.Case != TacSimTradeCallCase.Restock) continue;
                        asked++;
                        // The way to the goods is the act of the band, or the line over the rows of another shop.
                        if (place.Venue != null && call.Act == null && stage.Hud.QuestRow(shop)?.Shop is var led && (led == null || shop == null || led == shop)) faults.Add($"{where}: no way to what '{call.Words}' names");
                        if (place.Venue != null && !(TacSimTradeTrip.Of(stage.Hud)?.TopUp is { Names: { } buys } && Regex.Matches(call.Words, @"(?:buy|also) ([\d,]+ [\w-]+) of (?:voyage )?(reaction mass|provisions)").All(one => buys.Contains($"{one.Groups[1].Value} of {one.Groups[2].Value}"))))
                            faults.Add($"{where}: the supplies are '{TacSimTradeTrip.Of(stage.Hud)?.TopUp?.Names}', and the band says '{call.Words}'");
                    }
                }
            }
            Assert.Greater(asked, 100);
            None(faults, checks);
        }

        /// <summary>The refit wants an empty hold, and the load of metals is wanted at Stickney.</summary>
        [Test]
        public void ForTheRefitNoRowAsksForWhatAnotherQuestKeeps()
        {
            using var stage = new TradeCallStage();
            var refit = QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Refit, 0);
            int Marked()
            {
                stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
                stage.Hud.DrawTerminal();
                return stage.Hud.HighlightedQuestListingCount;
            }
            Put(stage, Places[0], new[] { "metals", Fuel, Stores }, "metals", 60, 80, 90);
            Show(stage, refit);
            Assert.AreEqual((TacSimTradeCallCase.EmptyHold, 1), (stage.Now.Case, Marked()));
            Show(stage, refit, QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Metals, 1));
            StringAssert.Contains("\"Sell all\" leaves metal concentrate: for the quest", stage.Now.Words);
            Assert.AreEqual(0, Marked());
            stage.Hud.Exchange.Pick(TacSimTradeView.InHold);
            stage.Hud.DrawTerminal();
            Assert.AreEqual((TacSimHoldNote.SellThere, "stickney"), (stage.Hud.HoldView.Rows[0].Quest, stage.Hud.HoldView.Rows[0].QuestPort));
        }

        [Test]
        public void ItCoversTheQuestsThatTrade() => CollectionAssert.AreEquivalent(
            new[] { "quest.guide_08_preflight", "quest.guide_07_sell_mined_ore", "quest.guide_02_provisions_fuel", "quest.guide_03_metals_delivery", "quest.guide_04_return_haul", "quest.dov_milling", "quest.dov_smelling_salt", "quest.ma_bone_phosphate" },
            Steps.Value.Select(step => step.Entry).Distinct());

        private static IEnumerable<string> Entries => Steps.Value.Select(step => step.Entry).Distinct();

        [TestCaseSource(nameof(Entries))]
        public void EveryPlaceNamesTheSameGoodPortAndAmount(string entry) => Sweep(entry, null);

        /// <summary>Beside it the player has the quest of the works, which wants the metals too, or the load of metals.</summary>
        [TestCaseSource(nameof(Entries))]
        public void WithASecondQuestThatWantsTheSameGoodsToo(string entry) =>
            Sweep(entry, entry == QuestFrames.Milling ? QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Metals, 1) : QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Milling, 1));

        private static void Sweep(string entry, JsonNode second)
        {
            PassageFeed.Need("stickney", 51, 10);
            PassageFeed.Need("ceres", 48, 9);
            PassageFeed.Need("luna", 20, 4);
            var faults = new List<string>();
            int checks = 0;
            using var stage = new TradeCallStage();
            foreach (var step in Steps.Value.Where(step => step.Entry == entry))
            {
                bool isSupply = step.Good == Fuel || step.Good == Stores;
                var goods = new[] { step.Good, "metals", "volatiles", Fuel, Stores }.Distinct().ToList();
                foreach (var place in Places)
                foreach (var load in isSupply ? Loads.Take(1) : Loads)
                foreach (bool isFull in new[] { true, false })
                {
                    if (step.Kind != "trade" && step.Kind != "market_sale" && load.Sold(step.All) > 0) continue;
                    int held = load.Held(step.All), tank = isFull ? 80 : 3, stores = isFull ? 90 : 2;
                    Put(stage, place, goods, step.Good, isSupply ? 0 : held, tank, stores);
                    var quest = QuestOf(step, load, tank, stores);
                    Show(stage, second == null ? new[] { quest } : new[] { quest, second });
                    foreach (string shop in ShopsAt(place))
                    {
                        stage.Hud.ShowShop(shop);
                        checks++;
                        Check(stage, step, place, $"{step}, {place}, {load.Name}{(isFull ? string.Empty : ", short of supplies")}, {shop ?? "the whole port"}", faults, quest.Str("title"));
                    }
                }
            }
            Assert.Greater(checks, 30);
            None(faults, checks);
        }
    }
}
