// The atlas validator's refusals for a neighborhood pack, checked in the client.
//
// The judge is `crates/mush-atlas/src/validate.rs` (`schema`, `geometry`, `topology` and
// `budgets`) with the shapes of `crates/mush-atlas/src/def.rs` and the integer geometry of
// `crates/mush-atlas/src/geom.rs`. This file copies the rules one pack can answer for alone.
// Rules that need the live world (rooms, titled ground and access points of other packs) stay
// with the server. The web twin is `web/src/lib/content/station-atlas-rules.ts`.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    /// <summary>What the layout tools need to know about the ground a room may stand on.</summary>
    public sealed class StationAtlasFacts
    {
        public readonly List<StationValidationIssue> Issues = new List<StationValidationIssue>();
        /// <summary>`resolution_cm`: two rooms overlap when they share a cell of it.</summary>
        public int ResolutionCm = 100;
        /// <summary>`room_budget.maximum`, or null when the pack states none.</summary>
        public long? MaxRooms;
        /// <summary>The footprint of every room that has a good one, in whole centimeters.</summary>
        public readonly Dictionary<string, List<AtlasPoint>> RoomRings =
            new Dictionary<string, List<AtlasPoint>>(StringComparer.Ordinal);
    }

    /// <summary>A point in whole centimeters. Doubles hold them exactly.</summary>
    public readonly struct AtlasPoint
    {
        public readonly double X, Y;
        public AtlasPoint(double x, double y) { X = x; Y = y; }
    }

    public static class TacSimStationAtlasRules
    {
        /// <summary>`record.rs` `PortalMode`.</summary>
        public static readonly string[] PortalModes = { "door", "gate", "stair", "ramp", "ladder", "hatch", "open" };
        /// <summary>`record.rs` `FeatureKind`.</summary>
        private static readonly string[] FeatureKinds =
            { "wall", "door", "window", "gate", "counter", "tree", "rail", "crater", "platform", "other" };
        /// <summary>`apply.rs` `ROOM_FLAGS` and `ITEM_FLAGS`.</summary>
        private static readonly string[] RoomFlags = { "outdoors", "sheltered", "dark", "safe", "jump_ok" };
        private static readonly string[] ItemFlags = { "enter_ok", "opaque", "sticky", "safe" };

        /// <summary>The kinds that an applier owns: `apply.rs` `KINDS`, and `mush-npc/src/content.rs`.</summary>
        public static readonly string[] EntryKinds =
        {
            "region", "heightfield", "locality", "checkpoint", "connection", "neighborhood", "site",
            "structure", "room", "feature", "item", "exit", "hook", "secret", "npc", "lore",
        };
        /// <summary>The kinds of the game's own appliers, `tacsim/src/content.rs` `register_appliers`.</summary>
        private static readonly string[] GameEntryKinds =
        {
            "location", "route", "arena", "port", "regions", "relay_network", "passenger", "crew_offer",
            "quest", "commodity", "recipe", "hardware_recipe", "hardware_catalogue", "deposit", "facility",
            "formation", "body", "unit", "weapon", "ammunition", "sensor", "core", "plant", "resolution",
        };

        private const double MaxCoordM = 1_000_000; // geom.rs
        private const int MaxPolygonPoints = 64; // geom.rs
        private const int MaxFloors = 64; // record.rs
        private const int MaxFeaturesPerRoom = 64; // validate.rs
        private const int MaxNpcsPerPack = 32; // validate.rs
        private const int MaxLoreBytes = 16 * 1024; // validate.rs
        private const int MaxTextBytes = 8 * 1024; // record.rs
        private const int MaxSecretBytes = 4 * 1024; // record.rs
        private const int MaxAmbienceLines = 24; // def.rs
        private const int MaxAmbienceLineBytes = 512; // def.rs

        // ---- def.rs: the shape of each entry ------------------------------------

        private delegate bool Check(JsonNode v);

        private static bool Any(JsonNode v) => true;
        private static bool Str(JsonNode v) => v.Kind == JsonKind.String;
        private static bool Num(JsonNode v) =>
            v.IsNumber && !double.IsNaN(v.AsDouble()) && !double.IsInfinity(v.AsDouble());
        private static bool Bool(JsonNode v) => v.Kind == JsonKind.Bool;
        private static bool IsMap(JsonNode v) => v.IsObject;
        private static Check Whole(double min, double max) => v =>
            Num(v) && Math.Floor(v.AsDouble()) == v.AsDouble() && v.AsDouble() >= min && v.AsDouble() <= max;
        private static Check OneOf(string[] words) => v => Str(v) && Array.IndexOf(words, v.AsString()) >= 0;
        private static Check ListOf(Check item) => v => v.IsArray && v.AsArray().TrueForAll(x => item(x));
        private static Check Numbers(int n) => v => v.IsArray && v.Count == n && v.AsArray().TrueForAll(Num);
        private static Check OrNull(Check c) => v => v.IsNull || c(v);

        private static bool StrMap(JsonNode v)
        {
            if (!v.IsObject) return false;
            foreach (var kv in v.AsObject()) if (!Str(kv.Value)) return false;
            return true;
        }

        private static readonly Check U32 = Whole(0, 4_294_967_295);
        private static readonly Check I16 = Whole(-32_768, 32_767);
        private static readonly Check Pair = Numbers(2);
        private static readonly Check Triple = Numbers(3);

        private static bool Surface(JsonNode v)
        {
            if (Str(v)) return v.AsString() == "ground";
            return v.IsObject && v.Count == 1 && v["floor"].IsArray && v["floor"].Count == 2 &&
                Str(v["floor"][0]) && I16(v["floor"][1]);
        }

        private static bool Ring(JsonNode v) => PolygonRing(v) != null;

        private static bool PortalAt(JsonNode v) =>
            Triple(v) || (v.IsArray && v.Count == 2 && Triple(v[0]) && Triple(v[1]));

        private sealed class DefShape
        {
            public readonly Dictionary<string, Check> Required = new Dictionary<string, Check>(StringComparer.Ordinal);
            public readonly Dictionary<string, Check> Optional = new Dictionary<string, Check>(StringComparer.Ordinal);
            public DefShape Need(string field, Check c) { Required[field] = c; return this; }
            public DefShape May(string field, Check c) { Optional[field] = c; return this; }
        }

        private static Check Nested(DefShape s) => v => v.IsObject && ShapeProblem(v, s) == null;

        // A field checked with `Any` has its own finding in `TacSimStationLayoutModel.Validate`
        // or below.
        private static readonly KeyValuePair<string, DefShape>[] Defs = BuildDefs();

        private static KeyValuePair<string, DefShape>[] BuildDefs()
        {
            KeyValuePair<string, DefShape> Def(string kind, DefShape s) => new KeyValuePair<string, DefShape>(kind, s);
            var portal = new DefShape()
                .May("mode", Any)
                .May("at", OrNull(PortalAt))
                .May("dz_m", Num)
                .May("distance_m", OrNull(U32))
                .May("visibility", OneOf(new[] { "public", "hidden" }))
                .May("timed", ListOf(Str));
            return new[]
            {
                Def("neighborhood", new DefShape()
                    .Need("region", Str)
                    .Need("locality", Str)
                    .Need("name", Str)
                    .Need("setting", Str)
                    .Need("footprint", Ring)
                    .Need("room_budget", Nested(new DefShape().Need("target", U32).Need("maximum", U32)))
                    .May("representation", OneOf(new[] { "authored", "implicit" }))
                    .May("hydration", Nested(new DefShape().May("enabled", Bool).May("max_player_sites", U32)))
                    .May("resolution_cm", Whole(0, 65_535))
                    .May("theme", OrNull(IsMap))
                    .May("ambience", ListOf(Str))),
                Def("site", new DefShape()
                    .Need("name", Str)
                    .Need("site_kind", Str)
                    .Need("footprint", Ring)
                    .May("entrances", ListOf(Str))
                    .May("theme", OrNull(IsMap))),
                Def("structure", new DefShape()
                    .Need("site", Str)
                    .Need("footprint", Ring)
                    .Need("floors", ListOf(Nested(new DefShape()
                        .Need("index", I16)
                        .May("z_offset_m", Num)
                        .May("height_m", Num)
                        .May("name", OrNull(Str)))))),
                Def("room", new DefShape()
                    .Need("name", Str)
                    .Need("footprint", Any)
                    .May("surface", Any)
                    .May("desc", Str)
                    .May("site", OrNull(Str))
                    .May("kind", Any)
                    .May("access", Any)
                    .May("details", StrMap)
                    .May("flags", ListOf(Str))
                    .May("markers", ListOf(Str))
                    .May("short_desc", Str)),
                Def("exit", new DefShape()
                    .May("from", Str)
                    .May("to", Str)
                    .May("names", ListOf(Str))
                    .May("portal", Nested(portal))
                    .May("lock", OrNull(Str))
                    .May("desc", OrNull(Str))),
                Def("feature", new DefShape()
                    .Need("feature_kind", OneOf(FeatureKinds))
                    .Need("surface", Surface)
                    .May("polyline", OrNull(ListOf(Pair)))
                    .May("polygon", OrNull(Ring))
                    .May("point", OrNull(Pair))
                    .May("z_range", Pair)
                    .May("blocks", Nested(new DefShape().May("movement", Bool).May("sight", Bool)))
                    .May("raise_cm", Whole(int.MinValue, int.MaxValue))
                    .May("room", OrNull(Str))),
                Def("item", new DefShape()
                    .Need("name", Str)
                    .May("room", Str)
                    .May("desc", Str)
                    .May("details", StrMap)
                    .May("flags", ListOf(Str))
                    .May("interior", Bool)),
                Def("hook", new DefShape().Need("name", Str).Need("text", Str).May("room", OrNull(Str))),
                Def("secret", new DefShape()
                    .Need("truth", Str)
                    .May("reveal", OneOf(new[] { "staff", "never" }))
                    .May("about", ListOf(Str))),
            };
        }

        /// <summary>The first way `def` fails to decode (`deny_unknown_fields`), or null.</summary>
        private static string ShapeProblem(JsonNode def, DefShape s)
        {
            foreach (var kv in s.Required)
            {
                if (!def.ContainsKey(kv.Key)) return $"has no `{kv.Key}`";
                if (!kv.Value(def[kv.Key])) return $"has a bad `{kv.Key}`";
            }
            foreach (var kv in def.AsObject())
            {
                if (s.Required.ContainsKey(kv.Key)) continue;
                if (!s.Optional.TryGetValue(kv.Key, out var check)) return $"has an unknown field `{kv.Key}`";
                if (!check(kv.Value ?? JsonNode.Null)) return $"has a bad `{kv.Key}`";
            }
            return null;
        }

        // ---- geom.rs: footprints in whole centimeters ---------------------------

        private static double? ToCm(double m)
        {
            if (double.IsNaN(m) || Math.Abs(m) > MaxCoordM) return null;
            return Math.Round(m * 100.0, MidpointRounding.AwayFromZero);
        }

        private static double? ToCm(JsonNode m) => Num(m) ? ToCm(m.AsDouble()) : null;

        /// <summary>`Polygon2::to_cm`: 3 to 64 points around some area.</summary>
        private static List<AtlasPoint> PolygonRing(JsonNode raw)
        {
            if (!raw.IsArray || raw.Count < 3 || raw.Count > MaxPolygonPoints) return null;
            var pts = new List<AtlasPoint>(raw.Count);
            for (int i = 0; i < raw.Count; i++)
            {
                if (!Pair(raw[i])) return null;
                double? x = ToCm(raw[i][0]);
                double? y = ToCm(raw[i][1]);
                if (x == null || y == null) return null;
                pts.Add(new AtlasPoint(x.Value, y.Value));
            }
            return WithArea(pts);
        }

        private static List<AtlasPoint> WithArea(List<AtlasPoint> pts)
        {
            double twiceArea = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[i];
                var b = Next(pts, i);
                twiceArea += a.X * b.Y - b.X * a.Y;
            }
            return twiceArea == 0 ? null : pts;
        }

        /// <summary>The ring of a rectangle in meters, corners in any order; null when a side is zero.</summary>
        public static List<AtlasPoint> RectRing(double x0, double y0, double x1, double y1)
        {
            double? lx = ToCm(Math.Min(x0, x1)), ly = ToCm(Math.Min(y0, y1));
            double? hx = ToCm(Math.Max(x0, x1)), hy = ToCm(Math.Max(y0, y1));
            if (lx == null || ly == null || hx == null || hy == null) return null;
            return WithArea(new List<AtlasPoint>
            {
                new AtlasPoint(lx.Value, ly.Value),
                new AtlasPoint(hx.Value, ly.Value),
                new AtlasPoint(hx.Value, hy.Value),
                new AtlasPoint(lx.Value, hy.Value),
            });
        }

        /// <summary>A room's `footprint` as a ring; an anchor's disc is a 16-gon, as in geom.rs.</summary>
        public static List<AtlasPoint> FootprintRing(JsonNode fp)
        {
            if (!fp.IsObject || fp.Count != 1) return null;
            if (fp.ContainsKey("polygon")) return PolygonRing(fp["polygon"]);
            var rect = fp["rect"];
            if (rect.IsArray)
            {
                if (rect.Count != 2 || !Pair(rect[0]) || !Pair(rect[1])) return null;
                return RectRing(rect[0][0].AsDouble(), rect[0][1].AsDouble(), rect[1][0].AsDouble(), rect[1][1].AsDouble());
            }
            var anchor = fp["anchor"];
            if (!anchor.IsObject || !Pair(anchor["point"])) return null;
            double? x = ToCm(anchor["point"][0]);
            double? y = ToCm(anchor["point"][1]);
            double? r = ToCm(anchor["radius_m"]);
            if (x == null || y == null || r == null || r.Value <= 0) return null;
            var disc = new List<AtlasPoint>(16);
            for (int i = 0; i < 16; i++)
            {
                double angle = i * 2 * Math.PI / 16;
                disc.Add(new AtlasPoint(
                    x.Value + Math.Floor(r.Value * Math.Cos(angle) + 0.5),
                    y.Value + Math.Floor(r.Value * Math.Sin(angle) + 0.5)));
            }
            return disc;
        }

        private static double Cross(AtlasPoint a, AtlasPoint b, AtlasPoint c) =>
            (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

        private static bool OnSegment(AtlasPoint a, AtlasPoint b, AtlasPoint p) =>
            Cross(a, b, p) == 0 &&
            p.X >= Math.Min(a.X, b.X) && p.X <= Math.Max(a.X, b.X) &&
            p.Y >= Math.Min(a.Y, b.Y) && p.Y <= Math.Max(a.Y, b.Y);

        private static AtlasPoint Next(List<AtlasPoint> r, int i) => r[(i + 1) % r.Count];

        private static bool OnBoundary(List<AtlasPoint> r, AtlasPoint p)
        {
            for (int i = 0; i < r.Count; i++) if (OnSegment(r[i], Next(r, i), p)) return true;
            return false;
        }

        /// <summary>Even-odd test; a point on a right-hand or top edge is outside (`PolygonCm::contains`).</summary>
        private static bool RingContains(List<AtlasPoint> r, AtlasPoint p)
        {
            bool inside = false;
            for (int i = 0; i < r.Count; i++)
            {
                var a = r[i];
                var b = Next(r, i);
                if ((a.Y > p.Y) == (b.Y > p.Y)) continue;
                double side = Cross(a, b, p);
                if (b.Y > a.Y ? side > 0 : side < 0) inside = !inside;
            }
            return inside;
        }

        /// <summary>`validate.rs` `point_in_or_on`.</summary>
        private static bool PointInOrOn(List<AtlasPoint> r, AtlasPoint p) => OnBoundary(r, p) || RingContains(r, p);

        /// <summary>`validate.rs` `inside`: whether `inner` lies wholly in or on `outer`, notches included.</summary>
        public static bool RingInside(List<AtlasPoint> outer, List<AtlasPoint> inner)
        {
            for (int i = 0; i < inner.Count; i++) if (!PointInOrOn(outer, inner[i])) return false;
            for (int i = 0; i < inner.Count; i++)
            {
                var a = inner[i];
                var b = Next(inner, i);
                var splits = new List<AtlasPoint> { a, b };
                for (int j = 0; j < outer.Count; j++)
                {
                    var c = outer[j];
                    var d = Next(outer, j);
                    if (Math.Sign(Cross(a, b, c)) * Math.Sign(Cross(a, b, d)) < 0 &&
                        Math.Sign(Cross(c, d, a)) * Math.Sign(Cross(c, d, b)) < 0)
                    {
                        return false;
                    }
                    if (OnSegment(a, b, c)) splits.Add(c);
                }
                splits.Sort((p, q) =>
                    (Math.Abs(p.X - a.X) + Math.Abs(p.Y - a.Y)).CompareTo(Math.Abs(q.X - a.X) + Math.Abs(q.Y - a.Y)));
                for (int k = 1; k < splits.Count; k++)
                {
                    var mid = new AtlasPoint((splits[k - 1].X + splits[k].X) / 2, (splits[k - 1].Y + splits[k].Y) / 2);
                    if (!PointInOrOn(outer, mid)) return false;
                }
            }
            for (int j = 0; j < outer.Count; j++)
                if (RingContains(inner, outer[j]) && !OnBoundary(inner, outer[j])) return false;
            return true;
        }

        private static (double x0, double y0, double x1, double y1) Box(List<AtlasPoint> r)
        {
            double x0 = r[0].X, y0 = r[0].Y, x1 = r[0].X, y1 = r[0].Y;
            for (int i = 1; i < r.Count; i++)
            {
                x0 = Math.Min(x0, r[i].X); y0 = Math.Min(y0, r[i].Y);
                x1 = Math.Max(x1, r[i].X); y1 = Math.Max(y1, r[i].Y);
            }
            return (x0, y0, x1, y1);
        }

        /// <summary>`raster.rs` `overlap`: whether the center of one cell lies in both shapes.</summary>
        public static bool RingsOverlap(List<AtlasPoint> a, List<AtlasPoint> b, int resolutionCm)
        {
            var boxA = Box(a);
            var boxB = Box(b);
            double res = Math.Max(1, resolutionCm);
            double First(double lo, double origin) => origin + (Math.Max(0, Math.Floor((lo - origin) / res)) + 0.5) * res;
            double firstX = First(Math.Max(boxA.x0, boxB.x0), Math.Min(boxA.x0, boxB.x0));
            double hiX = Math.Min(boxA.x1, boxB.x1);
            double hiY = Math.Min(boxA.y1, boxB.y1);
            for (double y = First(Math.Max(boxA.y0, boxB.y0), Math.Min(boxA.y0, boxB.y0)); y <= hiY; y += res)
            {
                for (double x = firstX; x <= hiX; x += res)
                {
                    var p = new AtlasPoint(x, y);
                    if (RingContains(a, p) && RingContains(b, p)) return true;
                }
            }
            return false;
        }

        /// <summary>`PolygonCm::shared_edge`: whether two footprints share a stretch of wall.</summary>
        private static bool RingsShareEdge(List<AtlasPoint> a, List<AtlasPoint> b)
        {
            for (int i = 0; i < a.Count; i++)
            {
                var p = a[i];
                var q = Next(a, i);
                bool alongX = Math.Abs(q.X - p.X) >= Math.Abs(q.Y - p.Y);
                double On(AtlasPoint v) => alongX ? v.X : v.Y;
                for (int j = 0; j < b.Count; j++)
                {
                    var c = b[j];
                    var d = Next(b, j);
                    if (Cross(p, q, c) != 0 || Cross(p, q, d) != 0) continue;
                    if (Math.Max(Math.Min(On(p), On(q)), Math.Min(On(c), On(d))) <
                        Math.Min(Math.Max(On(p), On(q)), Math.Max(On(c), On(d))))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        // ---- validate.rs: the pack ----------------------------------------------

        /// <summary>
        /// The entry of this pack that `reference` names, as `Run::resolve` finds it: the bare id,
        /// or the id behind this pack's own prefix. Anything else comes back unchanged.
        /// </summary>
        public static string LocalEntryRef(string reference, string packId)
        {
            string r = (reference ?? string.Empty).Trim();
            return !string.IsNullOrEmpty(packId) && r.StartsWith(packId + ".", StringComparison.Ordinal)
                ? r.Substring(packId.Length + 1)
                : r;
        }

        /// <summary>The rings a room on this ground must stay inside: neighborhood, site and structure.</summary>
        public static List<List<AtlasPoint>> HullRings(JsonNode doc, string siteId, string structureId)
        {
            var hull = new List<List<AtlasPoint>>();
            var entries = doc["entries"].AsObject();
            if (entries == null) return hull;
            foreach (var kv in entries)
            {
                if (kv.Value.Str("kind") != "neighborhood" && kv.Key != siteId && kv.Key != structureId) continue;
                var r = PolygonRing(kv.Value["def"]["footprint"]);
                if (r != null) hull.Add(r);
            }
            return hull;
        }

        /// <summary>Every refusal of the atlas validator that this pack shows on its own.</summary>
        public static StationAtlasFacts Facts(JsonNode doc) => new Run(doc).Judge();

        private sealed class Run
        {
            private sealed class Way
            {
                public string Exit, From, To;
                public bool Open;
            }

            private readonly StationAtlasFacts _facts = new StationAtlasFacts();
            private readonly string _packId;
            private readonly List<string> _requires = new List<string>();
            private readonly Dictionary<string, List<KeyValuePair<string, JsonNode>>> _byKind =
                new Dictionary<string, List<KeyValuePair<string, JsonNode>>>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> _kindOf = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly Dictionary<string, JsonNode> _defs = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> _structureOf = new Dictionary<string, string>(StringComparer.Ordinal);

            public Run(JsonNode doc)
            {
                _packId = doc["manifest"].Str("id", string.Empty);
                var requires = doc["manifest"]["requires"].AsArray();
                if (requires != null)
                    foreach (var r in requires) if (Str(r["id"])) _requires.Add(r.Str("id"));
                var entries = doc["entries"].AsObject();
                if (entries == null) return;
                foreach (var kv in entries)
                {
                    string kind = Str(kv.Value["kind"]) ? kv.Value.Str("kind") : string.Empty;
                    var def = kv.Value["def"].IsObject ? kv.Value["def"] : JsonNode.NewObject();
                    _kindOf[kv.Key] = kind;
                    _defs[kv.Key] = def;
                    if (!_byKind.TryGetValue(kind, out var list)) _byKind[kind] = list = new List<KeyValuePair<string, JsonNode>>();
                    list.Add(new KeyValuePair<string, JsonNode>(kv.Key, def));
                }
            }

            private List<KeyValuePair<string, JsonNode>> All(string kind) =>
                _byKind.TryGetValue(kind, out var list) ? list : new List<KeyValuePair<string, JsonNode>>();

            private bool IsRoom(string id) => _kindOf.TryGetValue(id, out string kind) && kind == "room";

            private void Refuse(string code, string message, string focusId = "") => Report(true, code, message, focusId);

            private void Report(bool isError, string code, string message, string focusId) =>
                _facts.Issues.Add(new StationValidationIssue { IsError = isError, Code = code, Message = message, FocusId = focusId });

            private bool Foreign(string reference) =>
                _requires.Exists(r => reference.StartsWith(r + ".", StringComparison.Ordinal));

            public StationAtlasFacts Judge()
            {
                Schema();
                Geometry();
                Topology();
                Budgets();
                return _facts;
            }

            // schema.reference. A reference into a required pack is the server's to check.
            private string Require(string id, string field, JsonNode raw, string kind)
            {
                if (!Str(raw)) return null;
                string reference = LocalEntryRef(raw.AsString(), _packId);
                bool known = _kindOf.TryGetValue(reference, out string found);
                if (known && found == kind) return reference;
                if (kind == "room" && reference == "limbo") return reference;
                if (!known && Foreign(reference)) return null;
                // Region and locality live in a required pack, and a bare id may name one there.
                if ((kind == "region" || kind == "locality") && !known && _requires.Count > 0) return null;
                Refuse(
                    field == "room" ? "dangling_feature_room" : "dangling_reference",
                    $"{id} names {kind} \"{raw.AsString()}\", which is not in this pack or one it requires.",
                    id);
                return null;
            }

            private void Schema()
            {
                foreach (var kv in _kindOf)
                {
                    if (Array.IndexOf(EntryKinds, kv.Value) < 0 && Array.IndexOf(GameEntryKinds, kv.Value) < 0)
                        Refuse("unknown_kind", $"Entry {kv.Key} has kind \"{kv.Value}\", which nothing on the server owns.", kv.Key);
                }
                foreach (var shape in Defs)
                {
                    foreach (var e in All(shape.Key))
                    {
                        string problem = ShapeProblem(e.Value, shape.Value);
                        if (problem != null) Refuse("schema_decode", $"{shape.Key} {e.Key} {problem}.", e.Key);
                    }
                }
                int count = All("neighborhood").Count;
                if (count != 1)
                {
                    Refuse(
                        "neighborhood_count",
                        $"A neighborhood pack has exactly one neighborhood entry; this one has {count}.");
                }

                foreach (var e in All("neighborhood"))
                {
                    Require(e.Key, "region", e.Value["region"], "region");
                    Require(e.Key, "locality", e.Value["locality"], "locality");
                }
                foreach (var e in All("locality")) Require(e.Key, "region", e.Value["region"], "region");
                foreach (var e in All("structure")) Require(e.Key, "site", e.Value["site"], "site");
                foreach (var e in All("site"))
                {
                    var entrances = e.Value["entrances"].AsArray();
                    if (entrances == null) continue;
                    foreach (var n in entrances)
                    {
                        if (!Str(n) || (_kindOf.TryGetValue(n.AsString(), out string kind) && kind == "exit")) continue;
                        Refuse("dangling_entrance", $"Site {e.Key} names entrance \"{n.AsString()}\", which is not an exit of this pack.", e.Key);
                    }
                }
                foreach (var e in All("room"))
                {
                    Require(e.Key, "site", e.Value["site"], "site");
                    var floor = e.Value["surface"]["floor"];
                    if (!floor.IsArray) continue;
                    string structure = Require(e.Key, "surface", floor[0], "structure");
                    if (structure == null) continue;
                    _structureOf[e.Key] = structure;
                    var floors = _defs[structure]["floors"].AsArray();
                    if (floors == null || !floors.Exists(f => Num(f["index"]) && Num(floor[1]) && f.Double("index") == floor[1].AsDouble()))
                    {
                        Refuse("missing_floor", $"Room {e.Key} stands on floor {floor[1].ToJson()}, which {structure} does not declare.", e.Key);
                    }
                }
                foreach (string kind in new[] { "feature", "hook" })
                    foreach (var e in All(kind)) Require(e.Key, "room", e.Value["room"], "room");
                foreach (var e in All("npc"))
                {
                    if (!Str(e.Value["room"])) Refuse("schema_decode", $"Person {e.Key} stands in no room.", e.Key);
                    else if (e.Value["room_pack"].IsNull) Require(e.Key, "npc room", e.Value["room"], "room");
                }
                // An exit into another pack needs that pack in `requires`.
                foreach (var e in All("exit"))
                {
                    foreach (string end in new[] { "from", "to" })
                    {
                        if (!Str(e.Value[end])) continue;
                        string reference = LocalEntryRef(e.Value.Str(end), _packId);
                        if (reference.StartsWith("neighborhood.", StringComparison.Ordinal) && !Foreign(reference))
                        {
                            Refuse("undeclared_requirement", $"Exit {e.Key} leads to \"{e.Value.Str(end)}\", whose pack is not in this pack's requirements.", e.Key);
                        }
                    }
                }
                Flags("room", RoomFlags);
                Flags("item", ItemFlags);
                foreach (var e in All("exit"))
                {
                    var portal = e.Value["portal"];
                    if (!portal.ContainsKey("mode") || OneOf(PortalModes)(portal["mode"])) continue;
                    Refuse(
                        "invalid_exit_mode",
                        $"Exit {e.Key} has mode \"{portal["mode"].AsString(string.Empty)}\" (allowed: {string.Join(", ", PortalModes)}).",
                        e.Key);
                }
            }

            private void Flags(string kind, string[] allowed)
            {
                foreach (var e in All(kind))
                {
                    var flags = e.Value["flags"].AsArray();
                    if (flags == null) continue;
                    foreach (var f in flags)
                    {
                        if (!Str(f) || Array.IndexOf(allowed, f.AsString().Trim().ToLowerInvariant()) >= 0) continue;
                        Refuse("invalid_flag", $"{kind} {e.Key} sets flag \"{f.AsString()}\" (allowed: {string.Join(", ", allowed)}).", e.Key);
                    }
                }
            }

            private bool IsRect(string id) => _defs[id]["footprint"].ContainsKey("rect");

            private string SurfaceKey(string id)
            {
                var floor = _defs[id]["surface"]["floor"];
                if (!floor.IsArray) return "ground";
                _structureOf.TryGetValue(id, out string structure);
                return structure + "/" + floor[1].AsDouble().ToString(CultureInfo.InvariantCulture);
            }

            private void Geometry()
            {
                var nbs = All("neighborhood");
                var nb = nbs.Count > 0 ? nbs[0].Value : JsonNode.Null;
                var nbRing = PolygonRing(nb["footprint"]);
                if (Whole(1, 65_535)(nb["resolution_cm"])) _facts.ResolutionCm = (int)nb.Double("resolution_cm");
                int resolution = _facts.ResolutionCm;
                void Outside(string id, string what) => Refuse("outside_hull", $"{id} leaves {what}.", id);

                var sites = new List<KeyValuePair<string, List<AtlasPoint>>>();
                foreach (var e in All("site"))
                {
                    var r = PolygonRing(e.Value["footprint"]);
                    if (r != null) sites.Add(new KeyValuePair<string, List<AtlasPoint>>(e.Key, r));
                }
                for (int i = 0; i < sites.Count; i++)
                {
                    if (nbRing != null && !RingInside(nbRing, sites[i].Value)) Outside(sites[i].Key, "the neighborhood footprint");
                    for (int j = i + 1; j < sites.Count; j++)
                    {
                        if (RingsOverlap(sites[i].Value, sites[j].Value, resolution))
                            Refuse("site_overlap", $"Site {sites[j].Key} overlaps site {sites[i].Key}.", sites[j].Key);
                    }
                }
                List<AtlasPoint> SiteRing(JsonNode raw)
                {
                    if (!Str(raw)) return null;
                    string id = LocalEntryRef(raw.AsString(), _packId);
                    return sites.Find(s => s.Key == id).Value;
                }
                foreach (var e in All("structure"))
                {
                    var r = PolygonRing(e.Value["footprint"]);
                    var site = SiteRing(e.Value["site"]);
                    if (r != null && site != null && !RingInside(site, r)) Outside(e.Key, "site " + e.Value.Str("site"));
                    var floors = e.Value["floors"].AsArray() ?? new List<JsonNode>();
                    bool bad = floors.Count == 0 || floors.Count > MaxFloors;
                    for (int i = 0; i < floors.Count; i++)
                    {
                        if (floors[i].Double("height_m", 3) <= 0) bad = true;
                        if (i > 0 && (floors[i].Double("index") <= floors[i - 1].Double("index") ||
                            floors[i].Double("z_offset_m") <= floors[i - 1].Double("z_offset_m")))
                        {
                            bad = true;
                        }
                    }
                    if (bad)
                    {
                        Refuse(
                            "invalid_floors",
                            $"Structure {e.Key} needs 1 to {MaxFloors} floors in rising index order, each higher than the last and with a positive height.",
                            e.Key);
                    }
                }
                foreach (var e in All("room"))
                {
                    var fp = e.Value["footprint"];
                    var r = FootprintRing(fp);
                    if (r == null)
                    {
                        // A rectangle with no area has its own finding.
                        if (e.Value.ContainsKey("footprint") && !fp["rect"].IsArray)
                            Refuse("schema_decode", $"room {e.Key} has a bad `footprint`.", e.Key);
                        continue;
                    }
                    _facts.RoomRings[e.Key] = r;
                    if (nbRing != null && !RingInside(nbRing, r))
                    {
                        Outside(e.Key, "the neighborhood footprint");
                        continue;
                    }
                    var site = SiteRing(e.Value["site"]);
                    var slab = _structureOf.TryGetValue(e.Key, out string structure)
                        ? PolygonRing(_defs[structure]["footprint"])
                        : null;
                    if (site != null && !RingInside(site, r)) Outside(e.Key, "site " + e.Value.Str("site"));
                    else if (slab != null && !RingInside(slab, r)) Outside(e.Key, "structure " + structure);
                }
                // Two rectangles are compared in `TacSimStationLayoutModel.Validate`, which also names the lap.
                var drawn = new List<string>(_facts.RoomRings.Keys);
                for (int i = 0; i < drawn.Count; i++)
                {
                    for (int j = i + 1; j < drawn.Count; j++)
                    {
                        if (IsRect(drawn[i]) && IsRect(drawn[j])) continue;
                        if (SurfaceKey(drawn[i]) == SurfaceKey(drawn[j]) &&
                            RingsOverlap(_facts.RoomRings[drawn[i]], _facts.RoomRings[drawn[j]], resolution))
                        {
                            Refuse("room_overlap", $"Room {drawn[j]} overlaps room {drawn[i]}.", drawn[j]);
                        }
                    }
                }
                foreach (var e in All("exit"))
                {
                    var portal = e.Value["portal"];
                    string a = LocalEntryRef(e.Value["from"].AsString(string.Empty), _packId);
                    string b = LocalEntryRef(e.Value["to"].AsString(string.Empty), _packId);
                    if (a == b || !portal["at"].IsNull || !portal["distance_m"].IsNull ||
                        !_facts.RoomRings.TryGetValue(a, out var ringA) || !_facts.RoomRings.TryGetValue(b, out var ringB) ||
                        (IsRect(a) && IsRect(b)))
                    {
                        continue;
                    }
                    if (SurfaceKey(a) == SurfaceKey(b) && !RingsShareEdge(ringA, ringB))
                        Refuse("non_touching_missing_portal_distance", $"Exit {e.Key} joins rooms that do not touch; it needs portal.distance_m or portal.at.", e.Key);
                }
                foreach (var e in All("feature"))
                {
                    var given = new List<JsonNode>();
                    foreach (string shape in new[] { "point", "polyline", "polygon" })
                        if (!e.Value[shape].IsNull) given.Add(e.Value[shape]);
                    if (given.Count != 1)
                    {
                        Refuse("feature_geometry", $"Feature {e.Key} needs exactly one of point, polyline and polygon.", e.Key);
                        continue;
                    }
                    var points = !e.Value["point"].IsNull ? given : given[0].AsArray();
                    if (nbRing == null || points == null || !points.TrueForAll(p => Pair(p))) continue;
                    if (points.Exists(p => ToCm(p[0]) == null || ToCm(p[1]) == null ||
                        !PointInOrOn(nbRing, new AtlasPoint(ToCm(p[0]).Value, ToCm(p[1]).Value))))
                    {
                        Outside(e.Key, "the neighborhood footprint");
                    }
                }
            }

            private void Topology()
            {
                bool Restricted(string id) => IsRoom(id) && _defs[id].Str("access") == "restricted";
                string Node(JsonNode raw)
                {
                    if (!Str(raw)) return null;
                    string reference = LocalEntryRef(raw.AsString(), _packId);
                    return reference == "limbo" || IsRoom(reference) || (!_kindOf.ContainsKey(reference) && Foreign(reference))
                        ? reference
                        : null;
                }
                var ways = new List<Way>();
                var touched = new HashSet<string>(StringComparer.Ordinal);
                var seen = new HashSet<string>(StringComparer.Ordinal) { "limbo" };
                foreach (var e in All("exit"))
                {
                    string a = Node(e.Value["from"]);
                    string b = Node(e.Value["to"]);
                    if (a == null || b == null) continue;
                    bool open = e.Value["lock"].IsNull;
                    ways.Add(new Way { Exit = e.Key, From = a, To = b, Open = open });
                    if (e.Value["names"].IsArray && e.Value["names"].Count == 2)
                        ways.Add(new Way { Exit = e.Key, From = b, To = a, Open = open });
                    foreach (string n in new[] { a, b })
                    {
                        touched.Add(n);
                        if (!IsRoom(n)) seen.Add(n);
                    }
                }
                foreach (var e in All("room"))
                {
                    var markers = e.Value["markers"].AsArray();
                    if (markers != null && markers.Exists(m => m.AsString() == "port.dock")) seen.Add(e.Key);
                }
                var queue = new Queue<string>(seen);
                while (queue.Count > 0)
                {
                    string at = queue.Dequeue();
                    foreach (var w in ways)
                        if (w.Open && w.From == at && seen.Add(w.To)) queue.Enqueue(w.To);
                }
                // No ship docks at a relay compound, so its way in is an access point, which only the
                // server sees. The shipped compounds are such packs, so this is a warning there.
                bool compound = All("site").Exists(s => s.Value.Str("site_kind") == "relay_compound");
                foreach (var e in All("room"))
                {
                    if (Restricted(e.Key) || seen.Contains(e.Key)) continue;
                    if (!touched.Contains(e.Key) && e.Value["footprint"].ContainsKey("anchor")) continue;
                    Report(
                        !(compound && touched.Contains(e.Key)),
                        "no_public_way",
                        $"Public room {e.Key} has no unlocked way from a dock, Limbo or another pack.",
                        e.Key);
                }
                foreach (var w in ways)
                {
                    if (w.Open && Restricted(w.To) && !Restricted(w.From))
                        Refuse("unlocked_restricted_room", $"Exit {w.Exit} is an unlocked way into restricted room {w.To}.", w.Exit);
                }
            }

            private void Budgets()
            {
                var nbs = All("neighborhood");
                var nb = nbs.Count > 0 ? nbs[0].Value : JsonNode.Null;
                string nbId = nbs.Count > 0 ? nbs[0].Key : string.Empty;
                int rooms = All("room").Count;
                if (U32(nb["room_budget"]["maximum"])) _facts.MaxRooms = nb["room_budget"]["maximum"].AsLong();
                if (_facts.MaxRooms.HasValue && rooms > _facts.MaxRooms.Value)
                    Refuse("room_budget", $"The station holds {rooms} rooms; its budget allows {_facts.MaxRooms.Value}.", nbId);

                var featuresIn = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var e in All("feature"))
                {
                    if (!Str(e.Value["room"])) continue;
                    string room = e.Value.Str("room");
                    featuresIn[room] = featuresIn.TryGetValue(room, out int n) ? n + 1 : 1;
                }
                foreach (var kv in featuresIn)
                {
                    if (kv.Value > MaxFeaturesPerRoom)
                        Refuse("feature_budget", $"Room {kv.Key} carries {kv.Value} features; at most {MaxFeaturesPerRoom}.", kv.Key);
                }
                int npcs = All("npc").Count;
                if (npcs > MaxNpcsPerPack) Refuse("npc_budget", $"The pack has {npcs} NPCs; at most {MaxNpcsPerPack}.");

                foreach (var e in All("lore"))
                {
                    int size = Encoding.UTF8.GetByteCount(e.Value.ToJson());
                    if (size > MaxLoreBytes) Refuse("lore_budget", $"Lore {e.Key} has {size} bytes; at most {MaxLoreBytes}.", e.Key);
                }
                TextLimit("item", "desc", MaxTextBytes);
                TextLimit("hook", "text", MaxTextBytes);
                TextLimit("secret", "truth", MaxSecretBytes);
                var ambience = nb["ambience"].AsArray();
                if (ambience != null && (ambience.Count > MaxAmbienceLines ||
                    ambience.Exists(l => Str(l) && (string.IsNullOrWhiteSpace(l.AsString()) || Bytes(l) > MaxAmbienceLineBytes))))
                {
                    Refuse("invalid_ambience", $"Ambience takes at most {MaxAmbienceLines} lines of 1 to {MaxAmbienceLineBytes} bytes.", nbId);
                }
            }

            private static int Bytes(JsonNode text) => Encoding.UTF8.GetByteCount(text.AsString());

            private void TextLimit(string kind, string field, int most)
            {
                foreach (var e in All(kind))
                {
                    if (Str(e.Value[field]) && Bytes(e.Value[field]) > most)
                        Refuse("text_too_long", $"{kind} {e.Key} has {Bytes(e.Value[field])} bytes of {field}; at most {most}.", e.Key);
                }
            }
        }
    }
}
