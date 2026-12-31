using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TacSim.Core;
using UnityEngine;

namespace TacSim.World
{
    /// <summary>
    /// The server's own figures: goods, recipes, hulls, the ports' posted prices, routes and named constants (doc 53, CL.6).
    /// A Rust test writes `web/src/lib/tacsim/reference.json` from the packs and constants of the server, and the web reads
    /// the same file. A figure of the server that is typed in a client file is a copy that nothing compares, so take it
    /// from here. The editor and the tests read the file in the repository, and a player reads the copy that
    /// `TacSimStandaloneBuilder` puts beside the fallback packs.
    ///
    /// A posted price is the authored one. The live one is in `port.trade`: use a posted price only where there is no live
    /// one. A name that the file does not have throws, so a wrong one never reads as 0.
    /// </summary>
    public static class TacSimReference
    {
        /// <summary>The file's name in the repository, and among the staged packs.</summary>
        public const string FileName = "reference.json";

        private static readonly Lazy<JsonNode> Root = new Lazy<JsonNode>(Load);

        /// <summary>Where the repository has the file, or an empty string without one.</summary>
        public static string RepoPath()
        {
            string goods = TacSimContentLoader.ResolveRepoContentPath(Path.Combine("market", "goods.json"));
            if (string.IsNullOrEmpty(goods) || !File.Exists(goods)) return string.Empty;
            string root = Path.Combine(Path.GetDirectoryName(goods), "..", "..", "..", "..");
            return Path.GetFullPath(Path.Combine(root, "web", "src", "lib", "tacsim", FileName));
        }

        private static JsonNode Load()
        {
            string path = RepoPath();
            if (File.Exists(path)) return JsonNode.Parse(File.ReadAllText(path));
            TextAsset staged = Resources.Load<TextAsset>("TacSimFallbackPacks/" + Path.GetFileNameWithoutExtension(FileName));
            if (staged == null) throw new FileNotFoundException($"This build has no {FileName}.");
            return JsonNode.Parse(staged.text);
        }

        /// <summary>What stands at the end of `keys`.</summary>
        public static JsonNode At(params string[] keys)
        {
            JsonNode node = Root.Value;
            foreach (string key in keys)
            {
                if (!node.ContainsKey(key)) throw new KeyNotFoundException($"{FileName} has no {string.Join("/", keys)}.");
                node = node[key];
            }
            return node;
        }

        public static long Long(params string[] keys) => At(keys).AsLong();
        public static int Int(params string[] keys) => At(keys).AsInt();
        public static string Text(params string[] keys) => At(keys).AsString(string.Empty);

        private static readonly Lazy<HashSet<(string From, string To)>> RouteEnds = new Lazy<HashSet<(string, string)>>(() =>
        {
            var ends = new HashSet<(string, string)>();
            foreach (var route in At("routes").AsObject().Values) ends.Add((route["from"].AsString(), route["to"].AsString()));
            return ends;
        });

        /// <summary>Whether a ship can clear from one port straight for the other, by their ids. A route has one direction, and not each has its way back.</summary>
        public static bool HasRoute(string from, string to) => RouteEnds.Value.Contains((from, to)) || MoreRoutesForTests.Contains((from, to));

        /// <summary>Passages that the atlas does not have, for tests of a loop.</summary>
        internal static readonly HashSet<(string From, string To)> MoreRoutesForTests = new HashSet<(string, string)>();

        /// <summary>One of the server's named constants.</summary>
        public static int Constant(string name) => Int("constants", name);

        // ── Goods ──

        public static bool HasGood(string id) => id != null && At("goods").ContainsKey(id);
        public static long GoodPrice(string id) => Long("goods", id, "reference_minor");
        public static int GoodMassKg(string id) => Int("goods", id, "mass_kg");
        public static int GoodVolumeL(string id) => Int("goods", id, "volume_l");
        /// <summary>What a drill stopped on that is no ore: a thing to keep or to sell by itself.</summary>
        public static bool IsFind(string id) => HasGood(id) && At("goods", id, "is_find").AsBool();

        // ── Recipes and hull bills ──

        public sealed class Recipe
        {
            public string Id;
            public string Label;
            /// <summary>What makes it: `works`, `yard` (any shipyard), `heavy_yard` or `entanglement` (the relay foundry).</summary>
            public string Shop;
            public int WorkUnits;
            public (string Good, int Qty)[] Inputs;
            /// <summary>A good, or the hull's own id for a hull.</summary>
            public string Output;
            public int OutputQty;

            /// <summary>How much of `good` one batch takes: 0 when it takes none.</summary>
            public int Takes(string good)
            {
                foreach (var input in Inputs)
                    if (input.Good == good) return input.Qty;
                return 0;
            }

            public int Alloys => Takes("structural_alloys");
            public int Parts => Takes("industrial_parts");
            public int Boards => Takes("instrument_boards");
            public int CarbonOre => Takes("carbon_ore");
            public int StrategicOre => Takes("strategic_ore");

            // Of a recipe that makes a part.
            public int PartMassKg => GoodMassKg(Output);
            public int PartVolumeL => GoodVolumeL(Output);
            public long PartPrice => GoodPrice(Output);
            /// <summary>What a dockmaster posts for one, or 0 when none buys it. Ceres and Stickney post the same.</summary>
            public long PartBuyback => PostedBid("ceres", Output)?.PriceMinor ?? 0L;
        }

        private static readonly Lazy<Dictionary<string, Recipe>> Recipes = new Lazy<Dictionary<string, Recipe>>(() =>
        {
            var recipes = new Dictionary<string, Recipe>(StringComparer.Ordinal);
            foreach (var entry in At("recipes").AsObject())
            {
                var inputs = new List<(string Good, int Qty)>();
                foreach (var input in entry.Value["inputs"].AsArray())
                    inputs.Add((input["good"].AsString(), input["qty"].AsInt()));
                recipes[entry.Key] = new Recipe
                {
                    Id = entry.Key,
                    Label = entry.Value["label"].AsString(),
                    Shop = entry.Value["shop"].AsString(),
                    WorkUnits = entry.Value["work_units"].AsInt(),
                    Inputs = inputs.ToArray(),
                    Output = entry.Value["output"].AsString(),
                    OutputQty = entry.Value["output_qty"].AsInt()
                };
            }
            return recipes;
        });

        public static Recipe RecipeOf(string id) => Recipes.Value[id];

        /// <summary>The recipes that one kind of shop makes, in the order of their ids.</summary>
        public static List<Recipe> RecipesOf(string shop)
        {
            var found = new List<Recipe>();
            foreach (var recipe in Recipes.Value.Values)
                if (recipe.Shop == shop) found.Add(recipe);
            found.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            return found;
        }

        /// <summary>The recipe that takes `good` alone and makes the next of it, or null. The players have none for volatiles (B-81).</summary>
        public static Recipe MillOf(string good)
        {
            switch (good)
            {
                case "metal_ore": return RecipeOf("metals");
                case "ice_ore": return RecipeOf("volatiles");
                case "carbon_ore": return RecipeOf("carbon_feedstock");
                case "metals": return RecipeOf("structural_alloys");
                default: return null;
            }
        }

        // ── Hulls ──

        public static int Hull(string unit, string figure) => Int("units", unit, figure);
        public static int HullTonnes(string unit, string figure = "dry_mass_kg") => Hull(unit, figure) / 1000;
        /// <summary>A full magazine, in units of the good that fills it, or 0.</summary>
        public static int Rounds(string unit, string good) => At("units", unit, "rounds")[good].AsInt();
        /// <summary>The crew-days of stores that a hull's locker holds.</summary>
        public static int LockerCrewDays(string unit) => Hull(unit, "provisions_kg") / GoodMassKg("provisions");
        public static int Fit(string fit, string figure) => Int("space_fits", fit, figure);
        /// <summary>The boxes that fill a fit's rotary magazines.</summary>
        public static int PdBoxes(string fit)
        {
            int box = Int("goods", "pd_box", "rounds_per_unit");
            return (Fit(fit, "pd_rounds") + box - 1) / box;
        }

        // ── Ports ──

        public sealed class Bid
        {
            public string Org;
            public string Buyer;
            public string Good;
            public long PriceMinor;
            public int Cap;
            public int PerIcDay;
            /// <summary>What `qty` units bring at this bid: no more of them than the house takes.</summary>
            public long Worth(int qty) => PriceMinor * Math.Min(qty, Cap);
        }

        /// <summary>The six ports with a market, then the mining sites, each in the order of their names here.</summary>
        public static readonly IReadOnlyList<string> PortIds = ListPorts("port", "extraction");
        /// <summary>The ports with a market.</summary>
        public static readonly IReadOnlyList<string> MarketPortIds = ListPorts("port");
        /// <summary>The mining sites.</summary>
        public static readonly IReadOnlyList<string> SiteIds = ListPorts("extraction");

        private static IReadOnlyList<string> ListPorts(params string[] roles)
        {
            var ids = new List<string>();
            foreach (string role in roles)
            {
                int from = ids.Count;
                foreach (var port in At("ports").AsObject())
                    if (port.Value["role"].AsString() == role) ids.Add(port.Key);
                ids.Sort(from, ids.Count - from, StringComparer.Ordinal);
            }
            return ids;
        }

        public static bool HasPort(string id) => id != null && At("ports").ContainsKey(id);
        public static string PortName(string id) => Text("ports", id, "name");
        /// <summary>The body that a port or a site is on, which can be a moon.</summary>
        public static string BodyOfPort(string id) => Text("ports", id, "body");
        /// <summary>Whether it is a mining site, and no port with a market.</summary>
        public static bool IsSite(string id) => HasPort(id) && Text("ports", id, "role") == "extraction";
        /// <summary>A port's name with the world that it is at, where the name does not say it.</summary>
        public static string PortWithBody(string id)
        {
            string name = PortName(id);
            string body = Text("ports", id, "body");
            string world = char.ToUpperInvariant(body[0]) + body.Substring(1);
            return name.StartsWith(world, StringComparison.Ordinal) ? name : $"{name} ({world})";
        }

        public static List<Bid> PostedBids(string port)
        {
            var bids = new List<Bid>();
            foreach (var bid in At("ports", port, "bids").AsArray())
                bids.Add(new Bid
                {
                    Org = bid["org"].AsString(),
                    Buyer = bid["buyer"].AsString(),
                    Good = bid["good"].AsString(),
                    PriceMinor = bid["price_minor"].AsLong(),
                    Cap = bid["cap"].AsInt(),
                    PerIcDay = bid["per_ic_day"].AsInt()
                });
            return bids;
        }

        /// <summary>The best posted bid for `good` at `port`, or null.</summary>
        public static Bid PostedBid(string port, string good)
        {
            Bid best = null;
            foreach (var bid in PostedBids(port))
                if (bid.Good == good && (best == null || bid.PriceMinor > best.PriceMinor)) best = bid;
            return best;
        }

        /// <summary>The posted bid, at any port, that pays the most for `qty` units of `good`, or null.</summary>
        public static Bid BestPostedBid(string good, int qty, out string port)
        {
            Bid best = null;
            port = string.Empty;
            foreach (string id in MarketPortIds)
            {
                foreach (var bid in PostedBids(id))
                {
                    if (bid.Good != good || bid.Worth(qty) <= (best?.Worth(qty) ?? 0L)) continue;
                    best = bid;
                    port = id;
                }
            }
            return best;
        }

        /// <summary>The posted ask for `good` at `port`, or 0 when nobody there sells it.</summary>
        public static long PostedAsk(string port, string good) => At("ports", port, "asks")[good].AsLong();

        /// <summary>The lowest posted ask for `good` at any port, or 0.</summary>
        public static long BestPostedAsk(string good, out string port)
        {
            long best = 0L;
            port = string.Empty;
            foreach (string id in MarketPortIds)
            {
                long ask = PostedAsk(id, good);
                if (ask <= 0L || (best > 0L && ask >= best)) continue;
                best = ask;
                port = id;
            }
            return best;
        }

        /// <summary>A figure of a port's workshop, works or yard, or 0 when the port has none.</summary>
        public static int Shop(string port, string kind, string figure) =>
            HasPort(port) ? At("ports", port, "facilities")[kind][figure].AsInt() : 0;

        /// <summary>A workshop's rate as the desks write it: `1.20x`.</summary>
        public static string WorkshopRate(string port) =>
            (Shop(port, "workshop", "multiplier_permille") / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + "x";

        public static JsonNode Lease(string word)
        {
            foreach (var lease in At("leases").AsArray())
                if (lease["word"].AsString() == word) return lease;
            throw new KeyNotFoundException($"{FileName} has no lease of a {word}.");
        }

        /// <summary>Whole credits, with a comma between the thousands: `1,500cr`.</summary>
        public static string Credits(long minor) => (minor / 100L).ToString("N0", CultureInfo.InvariantCulture) + "cr";

        /// <summary>How far from the sun a body is, in AU: a moon as far as its planet.</summary>
        public static double SolarAu(string body)
        {
            var row = At("bodies", body);
            return row["parent"].IsNull ? row["orbit_au"].AsDouble() : SolarAu(row["parent"].AsString());
        }
        public static bool HasBody(string id) => At("bodies").ContainsKey(id);
        /// <summary>The body that a belt has near it, by the whole id of the belt, or null.</summary>
        public static string AnchorOfBelt(string id)
        {
            foreach (var belt in At("clusters").AsArray())
                if (belt.Str("id") == id) return belt.Str("anchor_body");
            return null;
        }
        /// <summary>The planet of a moon, or null.</summary>
        public static string ParentOfBody(string id) => At("bodies", id)["parent"].AsString();
    }
}
