using System;
using System.IO;
using TacSim.Core;

namespace TacSim.Tests
{
    /// <summary>
    /// The ground that a station of a test stands on, as the atlas rules want it: a required region,
    /// a neighborhood, a site and structure footprints. The inline packs of the tests leave these out.
    /// </summary>
    internal static class TacSimStationTestGround
    {
        public const string Hull = "[[0, 0], [300, 0], [300, 300], [0, 300]]";

        public static JsonNode Give(JsonNode pack, string hull = Hull)
        {
            var entries = pack["entries"];
            string slug = pack["manifest"].Str("id", string.Empty).Replace("neighborhood.", string.Empty);
            if (!pack["manifest"]["requires"].IsArray) pack["manifest"]["requires"] = JsonNode.NewArray();
            pack["manifest"]["requires"].Add(JsonNode.Parse($"{{ \"id\": \"region.{slug}\", \"version\": 1 }}"));

            if (!entries.ContainsKey("neighborhood"))
                entries["neighborhood"] = JsonNode.Parse("{ \"kind\": \"neighborhood\", \"def\": {} }");
            var ground = entries["neighborhood"]["def"];
            if (!ground.ContainsKey("name")) ground["name"] = JsonNode.FromString(slug);
            ground["region"] = JsonNode.FromString("region." + slug);
            ground["locality"] = JsonNode.FromString("locality." + slug);
            ground["setting"] = JsonNode.FromString("station");
            if (!ground.ContainsKey("room_budget"))
                ground["room_budget"] = JsonNode.Parse("{ \"target\": 4, \"maximum\": 8 }");
            if (!ground.ContainsKey("footprint")) ground["footprint"] = JsonNode.Parse(hull);

            string siteId = string.Empty;
            foreach (var kv in entries.AsObject())
                if (kv.Value.Str("kind") == "site") siteId = kv.Key;
            if (siteId.Length == 0)
            {
                siteId = "site.ground";
                entries[siteId] = JsonNode.Parse("{ \"kind\": \"site\", \"def\": { \"name\": \"Ground\" } }");
            }
            var site = entries[siteId]["def"];
            if (!site.ContainsKey("site_kind")) site["site_kind"] = JsonNode.FromString("site.transit");
            site["footprint"] = JsonNode.Parse(hull);

            foreach (var kv in entries.AsObject())
            {
                if (kv.Value.Str("kind") != "structure") continue;
                var def = kv.Value["def"];
                def.RemoveKey("name");
                def["site"] = JsonNode.FromString(siteId);
                def["footprint"] = JsonNode.Parse(hull);
            }
            return pack;
        }

        /// <summary>
        /// The wizards join decks with the `lift` mode, which the atlas refuses. That fault is B-016 of
        /// doc 53a; a test about something else reads the pack as if it were mended.
        /// </summary>
        public static JsonNode MendLift(JsonNode pack) =>
            JsonNode.Parse(pack.ToJson().Replace("\"lift\"", "\"ladder\""));

        /// <summary>A file of the shipped content, by its path under `crates/tacsim/content`.</summary>
        public static JsonNode Shipped(string relative) =>
            JsonNode.Parse(File.ReadAllText(Path.Combine(ContentDir(), relative)));

        public static string ContentDir()
        {
            for (string dir = AppContext.BaseDirectory; !string.IsNullOrEmpty(dir); dir = Directory.GetParent(dir)?.FullName)
            {
                string content = Path.Combine(dir, "crates", "tacsim", "content");
                if (Directory.Exists(content)) return content;
            }
            throw new DirectoryNotFoundException("crates/tacsim/content");
        }
    }
}
