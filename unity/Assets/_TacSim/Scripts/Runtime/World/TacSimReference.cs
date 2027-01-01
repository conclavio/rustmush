using System;
using System.Collections.Generic;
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

        // ── Ports ──

        public sealed class Bid
        {
            public string Good;
            public long PriceMinor;
            public int Cap;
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

        /// <summary>The markets that have such a facility, such as `works`, `yard` or `workshop`, in the order of their ids.</summary>
        public static List<string> PortsWith(string facility)
        {
            var found = new List<string>();
            foreach (string port in MarketPortIds)
                if (At("ports", port, "facilities").ContainsKey(facility)) found.Add(port);
            return found;
        }

        public static bool HasPort(string id) => id != null && At("ports").ContainsKey(id);
        public static string PortName(string id) => Text("ports", id, "name");
        /// <summary>The body that a port or a site is on, which can be a moon.</summary>
        public static string BodyOfPort(string id) => Text("ports", id, "body");
        /// <summary>Whether it is a mining site, and no port with a market.</summary>
        public static bool IsSite(string id) => HasPort(id) && Text("ports", id, "role") == "extraction";

        public static List<Bid> PostedBids(string port)
        {
            var bids = new List<Bid>();
            foreach (var bid in At("ports", port, "bids").AsArray())
                bids.Add(new Bid
                {
                    Good = bid["good"].AsString(),
                    PriceMinor = bid["price_minor"].AsLong(),
                    Cap = bid["cap"].AsInt()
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
