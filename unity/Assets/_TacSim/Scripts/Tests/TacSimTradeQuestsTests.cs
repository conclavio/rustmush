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
    /// Every quest of the game that trades or has an order at the works, step by step, with the player and the ship at each place and with nothing, a
    /// part or all of the load aboard. The band, the marked rows, the line of the ship, the notes in the hold, the picked trip and the tracker have to
    /// name the same good, port and amount.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimTradeQuestsTests
    {
        private const string Stores = "provisions", Fuel = "propellant";
        private static readonly string[] TradeKinds = { "trade", "market_purchase", "market_sale" };

        private const string UnderWay = @"{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""leg"":1,""legs"":1,""eta_real_seconds"":60}";

        /// <summary>Where the player and the ship are. The third port buys and sells everything, and no quest trades there.</summary>
        private sealed class Place
        {
            public string Name, Venue, ShipPort, Aboard = string.Empty, State = "docked", Voyage = "null";
            /// <summary>The port where the player is, ashore or aboard, or nothing at sea.</summary>
            public string Port => Venue ?? (Aboard.Length > 0 ? ShipPort.Replace("_port", string.Empty) : string.Empty);
            public bool IsShipHere => Venue != null && ShipPort == $"{Venue}_port";
            /// <summary>What is aboard can be sold where the player stands.</summary>
            public bool Sells => IsShipHere && Voyage == "null";
            public override string ToString() => Name;
        }

        private static readonly Place[] Places =
        {
            new Place { Name = "at Ceres", Venue = "ceres", ShipPort = "ceres_port" }, new Place { Name = "at Stickney", Venue = "stickney", ShipPort = "stickney_port" },
            new Place { Name = "at a third port", Venue = "luna", ShipPort = "luna_port" },
            new Place { Name = "aboard at Ceres", ShipPort = "ceres_port", Aboard = "Ceres Freeport" }, new Place { Name = "aboard at Stickney", ShipPort = "stickney_port", Aboard = "Stickney Yards" },
            new Place { Name = "at Ceres, the ship at Stickney", Venue = "ceres", ShipPort = "stickney_port" }, new Place { Name = "at Stickney, the ship at Ceres", Venue = "stickney", ShipPort = "ceres_port" },
            new Place { Name = "at Ceres, the ship under way", Venue = "ceres", State = "under_way", Voyage = UnderWay }, new Place { Name = "at Stickney, the ship under way", Venue = "stickney", State = "under_way", Voyage = UnderWay },
            new Place { Name = "cleared at Ceres", Venue = "ceres", ShipPort = "ceres_port", Voyage = @"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}" },
            new Place { Name = "cleared at Stickney", Venue = "stickney", ShipPort = "stickney_port", Voyage = @"{""status"":""departing"",""origin"":""Stickney Yards"",""destination"":""Ceres Freeport""}" },
            new Place { Name = "aboard, cleared at Ceres", ShipPort = "ceres_port", Aboard = "Ceres Freeport", Voyage = @"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}" },
            new Place { Name = "under way", State = "under_way", Voyage = UnderWay },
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
            public string Pack, Entry, Kind, Good, BoughtAt, SoldAt, Room;
            public int At, All;
            public override string ToString() => $"{Entry} step {At + 1}";
        }

        private static readonly Lazy<List<Step>> Steps = new Lazy<List<Step>>(() => QuestFrames.All.SelectMany(quest =>
            QuestFrames.InHand(quest.Pack, quest.Entry, 0)["checkpoints"].AsArray().Select((step, at) => (Objective: step["objective"], At: at, Room: step.Str("room_entry"))).Where(step => TradeKinds.Contains(step.Objective.Str("kind"))).Select(step => new Step
            {
                Pack = quest.Pack, Entry = quest.Entry, At = step.At, Room = step.Room, Kind = step.Objective.Str("kind"), Good = step.Objective.Str("commodity"), All = step.Objective.Int("quantity", 0),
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

        /// <summary>Who trades at each port. A person asks less and pays more than a house, and what is traded with one counts for no quest.</summary>
        public enum Crowd { NobodySays, HousesAndPersons, PersonsAlone }

        private static void Put(TradeCallStage stage, Place place, IEnumerable<string> goods, string aboard, int held, int tank, int stores, Crowd crowd = Crowd.NobodySays)
        {
            (stage.Venue, stage.ShipPort, stage.Aboard, stage.State, stage.Voyage) = (place.Venue, place.ShipPort, place.Aboard, place.State, place.Voyage);
            (stage.Tank, stage.Stores, stage.Limit, stage.Credits) = (tank, stores, 900, 90_000_000L);
            bool isMarket = place.Venue != null;
            stage.Shops = isMarket ? $"{TradeCallStage.Ore},{TradeCallStage.Ice}" : string.Empty;
            int id = 60, best = 0;
            // Everything is bought and sold everywhere, so that a mark at the wrong port shows.
            stage.Listings = !isMarket ? string.Empty : string.Join(",", goods.SelectMany(good =>
            {
                string shop = good == Fuel || good == Stores ? "ice" : "metals";
                if (good == aboard) best = id + 4;
                string house = crowd == Crowd.NobodySays ? null : "house";
                string[] houses = { TradeCallStage.Ask(++id, good, 40, shop: shop, party: house), TradeCallStage.Bid(++id, good, 30, shop: shop, party: house) };
                string[] persons = { TradeCallStage.Ask(++id, good, 35, shop: shop, party: "person"), TradeCallStage.Bid(++id, good, 36, shop: shop, party: "person") };
                return crowd == Crowd.NobodySays ? houses : crowd == Crowd.PersonsAlone ? persons : houses.Concat(persons);
            }));
            stage.Cargo = held;
            bool isSold = isMarket && place.ShipPort == $"{place.Venue}_port";
            stage.Items = held == 0 ? string.Empty : crowd == Crowd.NobodySays ? TradeCallStage.Lot(aboard, aboard, held, isSold ? 30 : 0) : TradeCallStage.Lot(aboard, aboard, held, isSold ? 36 : 0, best, "person");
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
                ("bought here", @"^(?<a>[\d,]+ [\w-]+) (?:of|×) (?<g>.+?), bought here(?: once your ship is here|, but your ship is cleared to leave)(?: · |$)"),
                ("sold here", @"^(?<a>[\d,]+ [\w-]+) (?:of|×) (?<g>.+?), sold here(?: once your ship is here|, but your ship is cleared to leave|, but only a person buys now, and that does not count)(?: · |$)"),
                ("haul", @"^(?<a>[\d,]+ [\w-]+) (?:of|×) (?<g>.+?) aboard for (?<p>[\w ]+?)(?:, the purchase is not recorded yet)?\."),
            };

            internal static Said Of(string words)
            {
                foreach (var (does, pattern) in Forms)
                    if (Regex.Match(words, pattern) is { Success: true } found) return new Said { Does = does, Amount = found.Groups["a"].Value, Good = found.Groups["g"].Value, Port = found.Groups["p"].Value };
                return null;
            }
        }

        private static void Check(TradeCallStage stage, Step step, Place place, string at, List<string> faults, string title, Crowd crowd = Crowd.NobodySays)
        {
            // What a person trades is never for a quest, so with persons alone nothing is.
            bool isAlone = crowd == Crowd.PersonsAlone && place.Venue != null;
            var hud = stage.Hud;
            // A shop that is open lists its own rows alone. Then a line over them leads to the shop of the goods.
            var open = stage.Trade.OpenShop;
            var led = open == null ? null : hud.QuestRow(open.Id);
            bool IsLed(bool isBid, string good) => led != null && led.Shop != open.Id && led.IsWantedBid == isBid && led.GoodCode == good;
            void Fault(string what) => faults.Add($"{at}: {what}");
            hud.Exchange.Pick(TacSimTradeView.ForSale);
            var call = stage.Now;
            var said = call == null ? null : Said.Of(call.Words);
            string here = place.Port;
            bool isShipHere = place.IsShipHere, isWay = place.Voyage != "null";

            // The marked rows. Each of them stands in the band with its own amount.
            var marked = new List<(bool IsBid, string Good)>();
            foreach (var view in new[] { TacSimTradeView.ForSale, TacSimTradeView.Wanted })
            {
                foreach (var (listing, row) in MarkedIn(hud, view))
                {
                    marked.Add((listing.IsWantedBid, listing.GoodCode));
                    if (listing.IsOfPerson) Fault($"the row of a person is marked: {row.Second}");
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
            if (isAlone && said?.Does == "sell") Fault($"'{call.Words}' where only a person buys");
            if (isAlone && said?.Does == "buy" && (!call.Words.EndsWith("only a person sells it here now, and that does not count for the quest") || call.Act != null)) Fault($"'{call.Words}' where only a person sells");
            if (said != null && place.Venue != null && !isAlone && said.Does is "buy" && !marked.Contains((false, code)) && !IsLed(false, code)) Fault($"nothing is marked for '{call.Words}'");
            if (said != null && isShipHere && said.Does is "sell" && !marked.Contains((true, code)) && !IsLed(true, code)) Fault($"no buyer is marked for '{call.Words}'");
            if (said != null && said.Port.Length > 0 && said.Port == Port(here)) Fault($"'{call.Words}' names the port where the player is");

            // Without the ship nothing is sold for a quest, also not out of a locker, and out of a ship that is cleared to leave neither.
            if (said?.Does == "sell" && place.Venue != null && !place.Sells) Fault($"'{call.Words}' where nothing can be sold");
            // A ship that is cleared to leave takes nothing, no fuel and no stores either, ashore and aboard.
            if (said?.Does == "buy" && isWay && place.ShipPort != null) Fault($"'{call.Words}' into a ship that is cleared to leave");
            // The load of a run is bought with the ship there, also in a step of its own.
            if (said?.Does == "buy" && code == step.Good && place.Venue != null && !isShipHere && ports.Exists(one => one.Kind == "trade")) Fault($"'{call.Words}' without the ship");
            if (said?.Does is "sold here" or "bought here" && (place.Sells && !(isAlone && said.Does == "sold here") || call.Act != null)) Fault($"'{call.Words}' with '{call.Act?.Label}'");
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
                if (row.Quest == TacSimHoldNote.SellsHere && row.Bid?.IsOfPerson == true) Fault($"the hold sells {row.Name} to a person for the quest");
                if (row.Quest == TacSimHoldNote.SellsHere && (said == null || said.Does != "sell" || said.Good != TacSimShops.ShortLabel(row.Name)) && call?.Title == title) Fault($"the hold sells {row.Name} here, and the band says '{call?.Words}'");
                if (said == null || row.Good != code) continue;
                if (said.Does == "sell" && isShipHere && row.Quest != TacSimHoldNote.SellsHere) Fault($"the band says '{call.Words}', and the hold {note}");
                if (said.Does == "sold here" && (row.Quest != TacSimHoldNote.SellThere || row.QuestPort != here)) Fault($"the band says '{call.Words}', and the hold {note}");
                if (said.Does is "sold at" or "haul" && (row.Quest != TacSimHoldNote.SellThere || Port(row.QuestPort) != said.Port)) Fault($"the band says '{call.Words}', and the hold {note}");
                if (row.Quest == TacSimHoldNote.SellThere && row.InSellAll) Fault($"Sell all takes {row.Name}, which the quest wants at {row.QuestPort}");
            }
            if (place.Venue != null && hud.QuestOnlySellsHere && said?.Does != "sell") Fault($"the window opens on the hold, and the band says '{call?.Words}'");

            // The way on.
            if (call?.Act?.Id == "call:sail" && call.Case != TacSimTradeCallCase.Record && (said == null || call.Act.Label != $"Sail to {said.Port}")) Fault($"'{call.Act.Label}' beside '{call.Words}'");
            bool isTracked = hud.QuestJournal.GetTrackedActiveQuest()?.Title == title;
            if (said != null && said.Port.Length > 0 && !isWay && isTracked && TacSimTradeTrip.Of(hud) is { } trip && trip.Name != said.Port) Fault($"the trip goes to {trip.Name}, and the band says '{call.Words}'");
            if (said?.Does == "haul" && !isWay && isShipHere && TacSimTradeTrip.Of(hud)?.TopUp is { Names: { } buys } && Regex.Match(call.Words, @"lacks (.+)\.") is var lacks && !buys.Contains(lacks.Success ? lacks.Groups[1].Value : "nothing"))
                Fault($"the supplies are '{buys}', and the band says '{call.Words}'");

            // The tracker, which stands in the same room, and the mark over the desk of that room.
            string leads = hud.QuestJournal.TrackerActionLabelSnapshot;
            if (said?.Does == "bought here" && isWay && place.ShipPort != null && isTracked)
            {
                // Without the goods no act leads away, and the quest still goes where the goods are for.
                if (hud.QuestJournal.TryGetNpcQuestQuickAction(hud.QuestJournal.GetTrackedActiveQuest(), out var kind, out _, out _)) Fault($"the person says {kind} for '{call.Words}'");
                if (hud.QuestJournal.TryGetActiveDestinationPort(out var bound) && bound.QuestTitle == title && bound.PortId == here) Fault($"the quest goes to {bound.PortId}, where '{call.Words}'");
            }
            if (call?.Title != title || !isTracked) return;
            if (said?.Does == "sell" && place.Sells && hud.HoldView.Rows.Any(row => row.Good == code) && RoomAt(place, step.Room) == step.Room && leads != "Sell here") Fault($"the band says '{call.Words}', and the tracker '{leads}'");
            if (leads == "Sell here" && said?.Does != "sell") Fault($"the tracker says '{leads}', and the band '{call.Words}'");
            // The fuel for the flight to where the goods are bought is bought here.
            if (leads == "Open shop" && said?.Does is not ("buy" or "sell") && !hud.QuestJournal.TryGetOriginPortRestockNeed(hud.QuestJournal.GetTrackedActiveQuest(), out _)) Fault($"the tracker says '{leads}', and the band '{call.Words}'");
            if (leads.StartsWith("Sail to ") && call.Act?.Id == "call:sail" && leads != call.Act.Label) Fault($"the tracker says '{leads}', and the band '{call.Act.Label}'");
            if (place.Venue != null && hud.QuestJournal.TradesIn(stage.Trade, RoomAt(place, step.Room)) && said?.Does is not ("buy" or "sell")) Fault($"the desk is marked for '{call.Words}'");
        }

        /// <summary>The rows with the mark of the quest.</summary>
        private static List<(MarketListingRow Listing, TacSimKitTableRow Row)> MarkedIn(TacSimHudController hud, TacSimTradeView view)
        {
            hud.Exchange.Pick(view);
            var board = hud.Sale.Shown;
            return (board?.Rows ?? Enumerable.Empty<TacSimKitTableRow>()).Where(row => row.IsOfQuest).Select(row => (board.Listings.First(one => row.Key == TacSimSaleBoard.RowName + one.ListingId), row)).ToList();
        }

        /// <summary>The player stands in the room of the step when that is at the same port, and else at its Exchange.</summary>
        private static string RoomAt(Place place, string room) =>
            place.Venue == null ? string.Empty : !string.IsNullOrEmpty(room) && TacSimQuestJournal.InferStationPortFromRoomEntry(room) == place.Venue ? room : TacSimQuestJournal.ExchangeOf(place.Venue).Entry;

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
            Put(stage, Places[0], new[] { "metals", Fuel, Stores }, "metals", 60, 80, 90, Crowd.PersonsAlone);
            Assert.AreEqual((TacSimTradeCallCase.EmptyHold, 0), (stage.Now.Case, Marked()), "the row of a person is never marked");
            Put(stage, Places[0], new[] { "metals", Fuel, Stores }, "metals", 60, 80, 90);
            Show(stage, refit, QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Metals, 1));
            StringAssert.Contains("\"Sell all\" leaves metal concentrate: for the quest", stage.Now.Words);
            Assert.AreEqual(0, Marked());
            stage.Hud.Exchange.Pick(TacSimTradeView.InHold);
            stage.Hud.DrawTerminal();
            Assert.AreEqual((TacSimHoldNote.SellThere, "stickney"), (stage.Hud.HoldView.Rows[0].Quest, stage.Hud.HoldView.Rows[0].QuestPort));
        }

        /// <summary>The fuel for the voyage is taken out of the tank when she is cleared, so an empty tank then is no reason to buy some.</summary>
        [Test]
        public void AShipThatIsClearedToLeaveAsksForNoSupplies([Values] bool isCleared)
        {
            using var stage = new TradeCallStage();
            var run = Steps.Value.Single(step => step.Entry == QuestFrames.Metals && step.Kind == "trade");
            Put(stage, Places.Single(place => place.Name == (isCleared ? "cleared at Ceres" : "at Ceres")), new[] { "metals", Fuel, Stores }, "metals", 60, 0, 0);
            Show(stage, QuestOf(run, Loads.Single(load => load.Name == "all"), 0, 0));
            var journal = stage.Hud.QuestJournal;
            Assert.AreEqual((!isCleared, isCleared ? 0 : 2), (journal.TryGetOriginPortRestockNeed(journal.GetTrackedActiveQuest(), out _), stage.Hud.SuppliesOfTheQuest(null).Count));
        }

        [Test]
        public void ItCoversTheQuestsThatTrade() => CollectionAssert.AreEquivalent(
            new[] { "quest.guide_08_preflight", "quest.guide_07_sell_mined_ore", "quest.guide_02_provisions_fuel", "quest.guide_03_metals_delivery", "quest.guide_04_return_haul", "quest.dov_milling", "quest.dov_smelling_salt", "quest.ma_bone_phosphate" },
            Steps.Value.Select(step => step.Entry).Distinct());

        // ---- The orders at the works --------------------------------------------------------------------------

        /// <summary>Each step at the works of a quest, with the room where it is done.</summary>
        private static readonly Lazy<List<(string Pack, string Entry, int At, JsonNode Objective, string Room)>> WorksSteps = new Lazy<List<(string, string, int, JsonNode, string)>>(() => QuestFrames.All.SelectMany(quest =>
            QuestFrames.InHand(quest.Pack, quest.Entry, 0)["checkpoints"].AsArray().Select((step, at) => (quest.Pack, quest.Entry, at, step["objective"], step.Str("room_entry"))).Where(step => step.Item4.Str("kind") == TacSimQuestProgress.WorksStep)).ToList());

        /// <summary>How far it is: what is collected and what is ordered of so many runs, and what the player does next. Null for a server that does not count.</summary>
        private static readonly (string Name, Func<int, (int Have, int Pending, string Stage)?> Of)[] Stages =
        {
            ("nothing ordered", _ => (0, 0, "order")), ("a part collected", all => (1, 0, "order")), ("a part ordered", all => (1, 1, "order")), ("ordered without its goods", all => (0, all, "supply")), ("a part ordered without its goods", _ => (0, 1, "supply")),
            ("in the works", all => (0, all, "working")), ("the last run in the works", all => (all - 1, 1, "working")), ("ready", all => (0, all, "collect")), ("a part of it ready", _ => (0, 1, "collect")), ("not counted", _ => null),
        };

        [Test]
        public void ItCoversTheQuestsWithAnOrderAtTheWorks() =>
            CollectionAssert.AreEqual(new[] { ("quest.dov_milling", 0), ("quest.dov_milling", 1) }, WorksSteps.Value.Select(step => (step.Entry, step.At)));

        /// <summary>
        /// The step at the works alone, beside the load of metals, and behind it. The line has the words of the tracker and its way, and nothing else on the
        /// screen is about another quest, but while there is only to wait.
        /// </summary>
        [Test]
        public void AtEveryStageOfAnOrderAtTheWorksAllSayTheSame([Values(null, "nothing", "all")] string load)
        {
            PassageFeed.Need("stickney", 51, 10);
            PassageFeed.Need("ceres", 48, 9);
            PassageFeed.Need("luna", 20, 4);
            var faults = new List<string>();
            int checks = 0, waits = 0;
            using var stage = new TradeCallStage();
            var metals = Steps.Value.Single(step => step.Entry == QuestFrames.Metals && step.Kind == "trade");
            foreach (var (pack, entry, at, objective, room) in WorksSteps.Value)
            foreach (var place in Places)
            foreach (var (name, of) in Stages)
            foreach (string stands in place.Venue == null ? new[] { string.Empty } : new[] { RoomAt(place, room), TacSimQuestJournal.ExchangeOf(place.Venue).Entry })
            {
                var recipe = TacSimReference.RecipesOf("works").Find(one => one.Id == objective.Str("recipe"));
                var held = load == null ? null : Loads.Single(one => one.Name == load);
                // The ore for the works is aboard, or the load of the other quest.
                string good = held == null ? recipe.Inputs[0].Good : metals.Good;
                Put(stage, place, new[] { "metal_ore", "metals", "structural_alloys", Fuel, Stores }, good, held == null ? 50 : held.Held(metals.All), 80, 90);
                var quest = QuestFrames.InHand(pack, entry, at);
                int all = objective.Int("runs", 0);
                if (of(all) is { } far) quest["checkpoints"][at]["progress"] = RecordedPortServer.Object(("have", Number(far.Have)), ("need", Number(all)), ("pending", Number(far.Pending)), ("stage", JsonNode.FromString(far.Stage)));
                stage.Hud.QuestJournal.ObserveRoom("#1", stands);
                var others = held == null ? new JsonNode[0] : new[] { QuestOf(metals, held, 80, 90) };
                Show(stage, new[] { quest }.Concat(others).ToArray());
                foreach (string shop in ShopsAt(place))
                {
                    stage.Hud.ShowShop(shop);
                    checks++;
                    string where = $"{entry} step {at + 1}, {place}, in {stands}, {name}, {load ?? "no"} load, {shop ?? "the whole port"}";
                    bool isBusy = of(all)?.Stage == "working";
                    if (isBusy || of(all) == null)
                    {
                        stage.Hud.Exchange.Pick(TacSimTradeView.ForSale);
                        if (stage.Now is { } other && other.Title != quest.Str("title"))
                        {
                            // Only the other quest has something to do.
                            waits++;
                            metals.Room = stands;
                            Check(stage, metals, place, where, faults, others[0].Str("title"));
                            if (isBusy && Said.Of(other.Words)?.Does is not ("buy" or "sell") && !other.Words.Contains("settling")) faults.Add($"{where}: '{other.Words}' is no trade of this port");
                            continue;
                        }
                    }
                    CheckWorks(stage, place, stands, room, recipe, of(all), where, faults, quest.Str("title"), objective.Str("market"), all);
                }
            }
            Assert.Greater(checks, 500);
            Assert.AreEqual(load != null, waits > 0);
            None(faults, checks);
        }

        private static void CheckWorks(TradeCallStage stage, Place place, string stands, string room, TacSimReference.Recipe recipe, (int Have, int Pending, string Stage)? far, string at, List<string> faults, string title, string port, int runs)
        {
            var (hud, journal) = (stage.Hud, stage.Hud.QuestJournal);
            void Fault(string what) => faults.Add($"{at}: {what}");
            hud.Exchange.Pick(TacSimTradeView.ForSale);
            var call = stage.Now;
            if (far == null)
            {
                if (call != null) Fault($"nobody has said how far it is, and the band says '{call.Words}'");
                return;
            }
            if (call == null || call.Title != title || call.Case != TacSimTradeCallCase.Works)
            {
                Fault($"the band says '{call?.Title} · {call?.Words}'");
                return;
            }
            // The words of the tracker, with the port where that is another one, and the count that its step has.
            bool isAway = place.Port != port, isBusy = far.Value.Stage == "working", isThere = stands == room;
            string says = Regex.Replace(call.Words, $" at {Port(port)}", string.Empty), tracker = $"{journal.ShownCard.Next} · {journal.ShownCard.Steps.First(step => step.Count.EndsWith("collected") && step.State != TacSimStepState.Recorded).Count}";
            if (!says.Equals(tracker, StringComparison.OrdinalIgnoreCase) || !char.IsLower(call.Words[0])) Fault($"the tracker says '{tracker}', and the band '{call.Words}'");
            if (Regex.Matches(call.Words, @"\bat\b").Count != (isAway ? 1 : 0)) Fault($"'{call.Words}' names the port wrongly");
            // What the works made goes only into the hold of a ship that lies there and is not cleared to leave. From aboard such a ship no way begins either.
            bool isLater = !isAway && far.Value.Stage == "collect" && (place.ShipPort != $"{port}_port" || place.Voyage != "null"), isShut = place.Venue == null && place.Voyage != "null";
            string later = place.ShipPort == $"{port}_port" ? ", but your ship is cleared to leave · " : " once your ship is here · ";
            if (isLater != call.Words.Contains(later) || !isLater && call.Words.Contains("your ship")) Fault($"'{call.Words}' of what cannot be collected now");
            string act = isBusy || isLater ? null : !isAway ? isThere ? "Open works" : isShut ? null : "Show the way" : hud.CanPlanTo(port) ? $"Sail to {Port(port)}" : null;
            if (call.Act?.Label != act) Fault($"'{call.Act?.Label}' beside '{call.Words}', and not '{act}'");
            string leads = journal.TrackerActionLabelSnapshot;
            if (!isBusy && (leads == "Open works" != (act == "Open works") || leads.StartsWith("Sail to ") && act != null && leads != act)) Fault($"the tracker says '{leads}', and the band '{act}'");

            // Nothing on the board is about another quest, and the hold says what the works still needs.
            foreach (var view in new[] { TacSimTradeView.ForSale, TacSimTradeView.Wanted })
                foreach (var (listing, row) in MarkedIn(hud, view)) Fault($"the row of {listing.GoodCode} says '{row.Second}' under '{call.Words}'");
            if (hud.QuestOfTheCounter(stage.Trade.Listings, stage.Trade.OpenShop?.Id).Good.Length > 0) Fault($"the counter has a mark for '{call.Words}'");
            if (hud.NeedOfTheShip != null) Fault($"the line of the ship has a mark for '{call.Words}'");
            if (hud.QuestOnlySellsHere) Fault($"the window opens on the hold for '{call.Words}'");
            if (place.Venue != null && journal.TradesIn(stage.Trade, stands)) Fault($"the desk is marked for '{call.Words}'");
            if (isAway && place.Voyage == "null" && TacSimTradeTrip.Of(hud) is { } trip && trip.Name != Port(port)) Fault($"the trip goes to {trip.Name}, and the band says '{call.Words}'");
            hud.Exchange.Pick(TacSimTradeView.InHold);
            if (stage.Now?.Case != TacSimTradeCallCase.Works) Fault("In hold has no band");
            bool needs = far.Value.Stage == "supply" || far.Value.Have + far.Value.Pending < runs;
            foreach (var row in hud.HoldView.Rows.Where(row => recipe.Inputs.Any(input => input.Good == row.Good)))
                if (needs != (row.Quest == TacSimHoldNote.TheWorksNeedsIt && row.QuestPort == port)) Fault($"the band says '{call.Words}', and the hold {row.Quest} {row.QuestPort} of {row.Good}");
            hud.Exchange.Pick(TacSimTradeView.Spreads);
            if (stage.Now?.Case != TacSimTradeCallCase.Works) Fault("Spreads have no band");
        }

        private static IEnumerable<string> Entries => Steps.Value.Select(step => step.Entry).Distinct();

        [Test]
        public void EveryPlaceNamesTheSameGoodPortAndAmount([ValueSource(nameof(Entries))] string entry, [Values] Crowd crowd) => Sweep(entry, null, crowd);

        /// <summary>Beside it the player has the quest of the works, which wants the metals too, or the load of metals.</summary>
        [TestCaseSource(nameof(Entries))]
        public void WithASecondQuestThatWantsTheSameGoodsToo(string entry) =>
            Sweep(entry, entry == QuestFrames.Milling ? QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Metals, 1) : QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Milling, 1), Crowd.HousesAndPersons);

        private static void Sweep(string entry, JsonNode second, Crowd crowd)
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
                    Put(stage, place, goods, step.Good, isSupply ? 0 : held, tank, stores, crowd);
                    var quest = QuestOf(step, load, tank, stores);
                    stage.Hud.QuestJournal.ObserveRoom("#1", RoomAt(place, step.Room));
                    Show(stage, second == null ? new[] { quest } : new[] { quest, second });
                    foreach (string shop in ShopsAt(place))
                    {
                        stage.Hud.ShowShop(shop);
                        checks++;
                        Check(stage, step, place, $"{step}, {place}, {load.Name}{(isFull ? string.Empty : ", short of supplies")}, {shop ?? "the whole port"}", faults, quest.Str("title"), crowd);
                    }
                }
            }
            Assert.Greater(checks, 30);
            None(faults, checks);
        }
    }
}
