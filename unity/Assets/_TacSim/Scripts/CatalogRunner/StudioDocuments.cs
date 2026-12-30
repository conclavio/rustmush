#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;

namespace TacSim.Tests
{
    /// <summary>
    /// The game's own content files, as the Content Studio opens them: a catalog that holds a few of each tab, with no more
    /// than the lists show. The web has the same ones in `web/screens/content.ts`.
    /// </summary>
    internal sealed class StudioDocuments
    {
        /// <summary>The family of each file, and its path in the repository. The first files are read from `crates/tacsim/content/`.</summary>
        private static readonly (string family, string path)[] Files =
        {
            ("station", "atlas/neighborhood.ceres_freeport.json"),
            ("station", "atlas/neighborhood.stickney_yards.json"),
            ("npc", "cast/ceres_freeport.json"),
            ("npc", "cast/stickney_yards.json"),
            ("npc", "crew/ceres.json"),
            ("quest", "quests/first_steps.json"),
            ("quest", "quests/guided_onboarding.json"),
            ("unit", "units/dray.json"),
            ("unit", "units/corvette.json"),
            ("unit", "units/line_tank.json"),
            ("unit", "units/tv_prospector.json"),
            ("look", "crates/mush-pixel/looks/biped.json"),
            ("look", "crates/mush-pixel/looks/tracked_tank.json"),
            ("component", "market/goods.json"),
            ("corridor", "lane/ceres_phobos.json"),
        };

        private sealed class Document
        {
            public string Family, Id, Path;
            public JsonNode Content;
            public int Version => Content["manifest"].IsObject ? Content["manifest"].Int("version", 1) : Content.Int("version", 1);
            public IEnumerable<KeyValuePair<string, JsonNode>> Entries(string kind) =>
                (Content["entries"].AsObject() ?? new Dictionary<string, JsonNode>()).Where(entry => entry.Value.Str("kind") == kind);
        }

        private List<Document> _documents;

        private List<Document> All => _documents ??= Files.Select(file =>
        {
            var content = RecordedPortServer.InRepository(file.path.StartsWith("crates/") ? file.path : $"crates/tacsim/content/{file.path}");
            string name = file.path.Substring(file.path.LastIndexOf('/') + 1).Replace(".json", "");
            return new Document { Family = file.family, Path = file.path, Content = content, Id = content["manifest"].Str("id") ?? (file.family == "look" ? $"look.{name}" : name) };
        }).ToList();

        /// <summary>The answer of the service `content_studio`.</summary>
        public JsonNode Answer(JsonNode request)
        {
            if (request.Str("op") == "catalog")
                return RecordedPortServer.Object(("status", Text("catalog")), ("catalog", Catalog()));
            var found = request.Str("op") == "read" ? All.Find(document => document.Id == request.Str("id")) : null;
            return found == null
                ? JsonNode.Parse(@"{""status"":""error"",""code"":""not_found"",""message"":""The recorded server has no such document.""}")
                : RecordedPortServer.Object(("status", Text("document")), ("id", Text(found.Id)), ("repo_path", Text(found.Path)),
                    ("latched_version", JsonNode.FromLong(found.Version)), ("retired", JsonNode.FromBool(false)), ("content", found.Content));
        }

        private JsonNode Catalog() => RecordedPortServer.Object(
            ("packs", List(All.Select(document => RecordedPortServer.Object(
                ("id", Text(document.Id)), ("repo_path", Text(document.Path)), ("family", Text(document.Family)),
                ("kind", Text(document.Content["manifest"].Str("kind") ?? document.Family)),
                ("version", JsonNode.FromLong(document.Version)), ("latched_version", JsonNode.FromLong(document.Version)),
                ("entry_count", JsonNode.FromLong(document.Content["entries"].Count)), ("retired", JsonNode.FromBool(false)))))),
            ("stations", List(Of("station").Select(document => RecordedPortServer.Object(
                ("pack_id", Text(document.Id)), ("repo_path", Text(document.Path)), ("category", Text("station")),
                ("version", JsonNode.FromLong(document.Version)), ("latched_version", JsonNode.FromLong(document.Version)),
                ("rooms", List(document.Entries("room").Select(room => Described(room.Key, "id", room.Value["def"])))))))),
            ("npcs", List(Of("npc").SelectMany(document => document.Entries("npc").Select(npc =>
            {
                var row = Described(npc.Key, "entry_id", npc.Value["def"]);
                row["pack_id"] = Text(document.Id);
                row["latched"] = JsonNode.FromBool(true);
                return row;
            })))),
            ("units", List(Of("unit").SelectMany(document => document.Entries("unit").Select(unit => RecordedPortServer.Object(
                ("pack_id", Text(document.Id)), ("repo_path", Text(document.Path)), ("unit_id", Text(unit.Key)),
                ("label", unit.Value["def"]["label"]), ("class", Text(unit.Value["def"].Str("class") ?? "vehicle")),
                ("is_ship", JsonNode.FromBool(unit.Value["def"].ContainsKey("interior")))))))),
            ("looks", List(Of("look").Select(document => RecordedPortServer.Object(
                ("id", Text(document.Id)), ("repo_path", Text(document.Path)),
                ("label", Text(document.Content.Str("label") ?? document.Id)), ("has_doll", JsonNode.FromBool(true)))))),
            ("audit", RecordedPortServer.Object(("checked_packs", JsonNode.FromLong(All.Count)))));

        private IEnumerable<Document> Of(string family) => All.Where(document => document.Family == family);

        /// <summary>What a file says of an entry, with the entry's own id.</summary>
        private static JsonNode Described(string id, string key, JsonNode def)
        {
            var row = def.Clone();
            row[key] = Text(id);
            row.RemoveKey("details");
            return row;
        }

        private static JsonNode Text(string words) => JsonNode.FromString(words);

        private static JsonNode List(IEnumerable<JsonNode> rows)
        {
            var list = JsonNode.NewArray();
            foreach (var row in rows) list.Add(row);
            return list;
        }
    }
}
#endif
