using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Space;
using TacSim.UI;

namespace TacSim.World
{
    /// <summary>An ore that the rocks of a belt have, and the highest price of the bulletin for one tonne of it.</summary>
    internal sealed class TacSimBeltOre
    {
        public string Slug, Name;
        /// <summary>Null when no port bids for it, or nobody has read a bulletin.</summary>
        public long? BidMinor;
        public string PortName = string.Empty;
        /// <summary>How many tonnes that port takes at this price.</summary>
        public int Takes;
    }

    /// <summary>One rock: its letter, the first letter of its class, and who may work it.</summary>
    internal readonly struct TacSimBeltRock
    {
        internal readonly string Letter, Class;
        internal readonly bool IsHeld;
        internal TacSimBeltRock(string letter, string spectral, bool isHeld) => (Letter, Class, IsHeld) = (letter, spectral, isHeld);
    }

    /// <summary>A belt whose rocks are mined from space.</summary>
    internal sealed class TacSimBelt
    {
        /// <summary>The whole id. A command and a question name it and nothing shorter: another word could be a port.</summary>
        public string Id, Label, Zone;
        /// <summary>Who may work it, such as "Patrolled Commons".</summary>
        public string Ground;
        /// <summary>The body near it, which has a place in the chart. The belt itself has none.</summary>
        public string Anchor, AnchorName;
        /// <summary>How far that body is from where the chart is of. 0 when it is the same one, and null while nobody has said.</summary>
        public double? FarAu;
        public List<TacSimBeltRock> Rocks;
        /// <summary>Each ore once, in the order of the rocks.</summary>
        public List<TacSimBeltOre> Ores;

        public bool IsHere => FarAu == 0.0;
        public bool IsCore => Zone == "Core";
        public bool HasStrategicOre => Ores.Exists(ore => ore.Slug == "strategic_ore");
        /// <summary>`C, S, C`: the class of each rock.</summary>
        public string RockWords => string.Join(", ", Rocks.Select(rock => rock.Class));

        /// <summary>The ore with the highest price of them all, or null without any price.</summary>
        public TacSimBeltOre Highest
        {
            get
            {
                TacSimBeltOre most = null;
                foreach (var ore in Ores)
                    if (ore.BidMinor > (most?.BidMinor ?? 0L)) most = ore;
                return most;
            }
        }
    }

    internal enum TacSimBeltLoads
    {
        Known,
        /// <summary>The player has no ship, so there is no hold to speak of.</summary>
        NoShip,
        /// <summary>The hull has no room for ore.</summary>
        NoOre,
        /// <summary>Nobody has said what the hull is, or what is in its hold.</summary>
        Unknown,
        /// <summary>The hold is full.</summary>
        NoRoom,
        NoPrices,
        NoBid
    }

    /// <summary>What the free hold would bring, full of the ore of a belt with the highest price.</summary>
    internal readonly struct TacSimBeltLoad
    {
        internal readonly TacSimBeltLoads State;
        internal readonly TacSimBeltOre Ore;
        internal readonly int Tonnes;
        /// <summary>The buyer takes less than the hold has room for.</summary>
        internal readonly bool IsCut;
        /// <summary>What the player gets, and what the Co-op takes before that.</summary>
        internal readonly long NetMinor, ShareMinor;

        internal TacSimBeltLoad(TacSimBeltLoads state, TacSimBeltOre ore = null, int tonnes = 0, bool isCut = false, long netMinor = 0L, long shareMinor = 0L) =>
            (State, Ore, Tonnes, IsCut, NetMinor, ShareMinor) = (state, ore, tonnes, isCut, netMinor, shareMinor);
    }

    /// <summary>
    /// The belts of the reference with the prices of the bulletin and the distances of the solar chart. Their order is a fact: by the distance of
    /// the body near them, and then by name. No price and no hold changes it.
    /// </summary>
    internal static class TacSimBelts
    {
        /// <param name="frame">The chart, or null. Without it no belt has a distance, and they stand by name.</param>
        internal static List<TacSimBelt> Of(TacSimTradeAndShipState trade, TacSimSolarChartFrame frame) =>
            TacSimReference.At("clusters").AsArray().Select(cluster => One(trade, frame, cluster)).OrderBy(belt => belt.FarAu ?? double.MaxValue).ThenBy(belt => belt.Label, StringComparer.OrdinalIgnoreCase).ToList();

        private static TacSimBelt One(TacSimTradeAndShipState trade, TacSimSolarChartFrame frame, JsonNode cluster)
        {
            var rows = cluster["rocks"].AsArray();
            bool Is(JsonNode rock, string tenure) => rock.Str("tenure") == tenure;
            string anchor = cluster.Str("anchor_body");
            var belt = new TacSimBelt
            {
                Id = cluster.Str("id"), Label = cluster.Str("label"), Zone = cluster.Str("zone"), Anchor = anchor,
                AnchorName = frame != null ? frame.NameOf(anchor) : char.ToUpperInvariant(anchor[0]) + anchor.Substring(1),
                Ground = rows.TrueForAll(rock => Is(rock, "commons")) ? "Patrolled Commons" : rows.Exists(rock => Is(rock, "held")) ? "Syndicate + Open" : "Open Claims",
                Rocks = rows.ConvertAll(rock => new TacSimBeltRock(rock.Str("letter"), rock.Str("spectral").Substring(0, 1), Is(rock, "held"))),
            };
            belt.FarAu = FarOf(frame, anchor);
            // By the class of its rocks. What the reference says of the body near it is another ground.
            belt.Ores = belt.Rocks.SelectMany(rock => OresOf(trade, rock.Class)).GroupBy(ore => ore.Slug).Select(same => same.First()).ToList();
            return belt;
        }

        private static double? FarOf(TacSimSolarChartFrame frame, string anchor)
        {
            if (frame == null) return null;
            string here = frame.FindHereBody()?.Id;
            if (!string.IsNullOrEmpty(here) && string.Equals(frame.PrimaryBodyId(anchor), frame.PrimaryBodyId(here), StringComparison.OrdinalIgnoreCase)) return 0.0;
            return frame.FindBody(anchor)?.FromHereAu;
        }

        private static IEnumerable<TacSimBeltOre> OresOf(TacSimTradeAndShipState trade, string spectral)
        {
            if (trade == null) yield break;
            foreach (var family in trade.GetSpectralOreFamilyOptions(spectral))
            {
                var ore = new TacSimBeltOre { Slug = family.OreSlug, Name = ShortName(family.OreSlug) };
                // Its own bid is the one that pays the most for the free hold, and so another one for another hold. The table names the highest.
                if (trade.HasMarketBulletin && trade.TryGetBestBulletinBid(family.OreSlug, out var bid))
                {
                    ore.BidMinor = bid.BestBidMinor;
                    ore.Takes = bid.BidQuantity;
                    ore.PortName = !string.IsNullOrEmpty(bid.PortName) ? bid.PortName : TacSimTradeAndShipState.FormatArrivalPortDisplayName(bid.PortId);
                }
                yield return ore;
            }
        }

        /// <summary>"metal ore": the name of the good up to its comma. All ore of a rock is run-of-mine.</summary>
        private static string ShortName(string good) => TacSimReference.Text("goods", good, "label").Split(',')[0];

        /// <summary>Whether the hull has room for ore: the prospector alone, by the unit that the server names. Null while nobody has said which hull it is.</summary>
        internal static bool? TakesOre(TacSimTradeAndShipState trade)
        {
            string hull = TacSimEconomyParsers.ShipUnitKey(trade);
            return hull.Length == 0 ? (bool?)null : hull == "dray_p";
        }

        /// <summary>By the free mass and the free volume, and at most what the buyer takes. It is what the player gets, after the share of the Co-op. The ore itself has cost nothing.</summary>
        internal static TacSimBeltLoad LoadOf(TacSimTradeAndShipState trade, TacSimBelt belt)
        {
            if (trade == null || string.IsNullOrEmpty(trade.ShipHullId)) return new TacSimBeltLoad(TacSimBeltLoads.NoShip);
            bool? takes = TakesOre(trade);
            if (takes == false) return new TacSimBeltLoad(TacSimBeltLoads.NoOre);
            if (takes == null) return new TacSimBeltLoad(TacSimBeltLoads.Unknown);
            var ore = belt.Highest;
            int? room = trade.RoomAboard((ore ?? belt.Ores[0]).Slug);
            if (room == null) return new TacSimBeltLoad(TacSimBeltLoads.Unknown);
            if (room == 0) return new TacSimBeltLoad(TacSimBeltLoads.NoRoom);
            if (ore == null) return new TacSimBeltLoad(trade.HasMarketBulletin ? TacSimBeltLoads.NoBid : TacSimBeltLoads.NoPrices);
            long bid = ore.BidMinor.Value;
            int tonnes = Math.Min(room.Value, ore.Takes);
            var gets = TacSimTradeAndShipState.ComputeSaleNetProceeds(bid, tonnes, referenceMinor: trade.ResolveGoodReferencePriceMinor(ore.Slug, bid), coopSharePermille: trade.CharterSharePermille);
            return new TacSimBeltLoad(TacSimBeltLoads.Known, ore, tonnes, tonnes < room, gets.NetProceedsMinor, gets.CoopShareMinor);
        }

        /// <summary>"The Syndicate holds rocks A and B of this belt.", or null.</summary>
        internal static string HeldWords(TacSimBelt belt)
        {
            var held = belt.Rocks.Where(rock => rock.IsHeld).Select(rock => rock.Letter).ToList();
            return held.Count == 0 ? null : $"The Syndicate holds {(held.Count == 1 ? "rock" : "rocks")} {Listed(held)} of this belt.";
        }

        /// <summary>What the letters of its rocks mean: "C: ice and carbon. S: metal."</summary>
        internal static string ClassWords(TacSimTradeAndShipState trade, TacSimBelt belt) => string.Join(" ", belt.Rocks.Select(rock => rock.Class).Distinct()
            .Select(letter => (letter, ores: OresOf(trade, letter).Select(ore => ore.Name.Replace(" ore", string.Empty)).ToList())).Where(one => one.ores.Count > 0).Select(one => $"{one.letter}: {Listed(one.ores)}."));

        private static string Listed(IReadOnlyList<string> words) =>
            words.Count < 2 ? string.Concat(words) : $"{string.Join(", ", words.Take(words.Count - 1))} and {words[words.Count - 1]}";
    }
}
