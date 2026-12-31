#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>
    /// Frames of `tacsim.quests` with the quests of the game, whole: their words come from the packs of the server. `parts.json` has short
    /// samples, which the pictures of the web and of the terminal need as they are.
    /// </summary>
    internal static class QuestFrames
    {
        internal const string Tour = "guided_onboarding", First = "first_steps", Port = "port_connections";
        internal const string Papers = "quest.guide_01_coop_enroll", Refit = "quest.guide_05_refit_prospector", FitOut = "quest.guide_08_preflight", Mining = "quest.guide_06_surface_mining", Metals = "quest.guide_03_metals_delivery",
            Return = "quest.guide_04_return_haul", Milling = "quest.dov_milling", Table = "quest.ma_connections", Movers = "quest.ma_port_connections";

        /// <summary>The packs that have a quest of a person in a port.</summary>
        internal static readonly string[] Packs = { Tour, First, Port, "ahuna_minerals", "leila_followup", "safe_passage", "survey_work", "../passengers/stickney" };

        /// <summary>The people as the samples of the port feeds number them.</summary>
        private static readonly Dictionary<string, (string Id, string Name, string Room)> People = new Dictionary<string, (string Id, string Name, string Room)>
        {
            ["npc.maren_halvorsen"] = ("#316", "Maren Halvorsen", "room.c03_arrivals"), ["npc.oduya"] = ("#318", "Ilse Oduya-Brandt", "room.c05_registry"),
            ["npc.qureshi"] = ("#326", "Rosalind Qureshi-Mbeki", Hall), ["npc.achterberg"] = ("#401", "Jonas Achterberg-Nkemelu", "room.p07_receiving"),
            ["npc.akintola"] = ("#317", "Dov Akintola", "room.c08_chandlery"), ["npc.petrossian"] = ("#325", "Yusra \"Ma\" Petrossian", "room.c10_slack_line"),
            ["npc.leila_mensah_kovacs"] = ("#808", "Leila Mensah-Kovacs", "room.p10_shift_board"),
        };
        /// <summary>The room of the frames, where the player stands.</summary>
        private const string Hall = "room.c07_exchange";

        private static readonly Dictionary<string, JsonNode> Read = new Dictionary<string, JsonNode>();

        private static JsonNode Entries(string pack)
        {
            if (!Read.TryGetValue(pack, out var read)) Read[pack] = read = RecordedPortServer.InRepository($"crates/tacsim/content/quests/{pack}.json")["entries"];
            return read;
        }

        /// <summary>Every quest of the packs, as its pack and its entry.</summary>
        internal static IEnumerable<(string Pack, string Entry)> All =>
            Packs.SelectMany(pack => Entries(pack).AsObject().Where(entry => entry.Value.Str("kind") == "quest").Select(entry => (pack, entry.Key)));

        internal static string KeyOf(string pack, string entry) => $"tacsim.quests.{pack}/{entry}";

        private static JsonNode Text(string words) => JsonNode.FromString(words);
        private static (string Id, string Name, string Room) TakerOf(string pack, string entry)
        {
            var def = Entries(pack)[entry]["def"];
            return People[def.Str(def.ContainsKey("turn_in_npc") ? "turn_in_npc" : "npc")];
        }

        private static JsonNode Yes(bool on) => JsonNode.FromBool(on);

        /// <summary>The names of all rooms of the two ports. A pack is read anew each time that it is asked for.</summary>
        private static Dictionary<string, string> _rooms;

        internal static string RoomName(string entry)
        {
            _rooms ??= new[] { "neighborhood.ceres_freeport", "neighborhood.stickney_yards" }.SelectMany(pack => TacSimContentLoader.LoadNeighborhoodPackById(pack).Rooms).ToDictionary(room => room.Key, room => room.Value.Name);
            return _rooms.TryGetValue(entry, out string name) ? name : entry;
        }

        /// <summary>What an offer and a quest in hand have in common.</summary>
        private static JsonNode Row(string pack, string entry)
        {
            var def = Entries(pack)[entry]["def"];
            var giver = People[def.Str("npc")];
            var taker = TakerOf(pack, entry);
            var steps = JsonNode.NewArray();
            foreach (var step in def["checkpoints"].AsArray())
                steps.Add(RecordedPortServer.Object(
                    ("id", step["id"]), ("title", step["title"]), ("instructions", step["instructions"]), ("objective", step["objective"]), ("room_entry", step["room_entry"]),
                    ("room_name", Text(RoomName(step.Str("room_entry")))), ("also_rooms", JsonNode.NewArray()), ("progress", JsonNode.Null), ("checked", Yes(false)), ("live_ready", Yes(false)), ("detail_text", JsonNode.Null)));
            return RecordedPortServer.Object(
                ("key", Text(KeyOf(pack, entry))), ("title", def["title"]), ("category", Text(def.Str("category", "optional"))), ("introduction", def["introduction"]), ("reward_summary", def["reward_summary"]),
                ("giver_id", Text(giver.Id)), ("giver_name", Text(giver.Name)), ("turn_in_id", Text(taker.Id)), ("turn_in_name", Text(taker.Name)), ("allow_restart", Yes(def.Bool("allow_restart", false))), ("checkpoints", steps));
        }

        internal static JsonNode Offer(string pack, string entry)
        {
            var row = Row(pack, entry);
            foreach (string verb in new[] { "accept", "decline" }) row[$"{verb}_cmd"] = Text($"+quest/{verb} {row.Str("giver_id")}=1.{entry}");
            return row;
        }

        /// <summary>A quest in hand. Where it goes on, and whether a check counts now, is worked out as the server does it (`quest/panel.rs`).</summary>
        /// <param name="recorded">So many steps are recorded, from the first.</param>
        /// <param name="ready">So many after them are met.</param>
        /// <param name="isTakerHere">The player stands before the person who takes the quest in.</param>
        /// <param name="alsoMet">Steps further on that are met too.</param>
        internal static JsonNode InHand(string pack, string entry, int recorded, int ready = 0, bool isTakerHere = false, params string[] alsoMet)
        {
            var row = Row(pack, entry);
            string key = row.Str("key");
            var steps = row["checkpoints"].AsArray();
            for (int i = 0; i < steps.Count; i++)
            {
                steps[i]["checked"] = Yes(i < recorded);
                steps[i]["live_ready"] = Yes(i < recorded + ready || alsoMet.Contains(steps[i].Str("id")));
            }
            bool all = recorded == steps.Count;
            static bool InPerson(JsonNode step) => step["objective"].Str("kind") is "contact" or "observation" or "passenger";
            var first = all ? null : steps[recorded];
            var open = steps.Find(step => !step.Bool("checked") && !step.Bool("live_ready"));
            bool isMet = !all && first.Bool("live_ready"), anywhere = !all && row.Str("category") == "guided" && !InPerson(first);
            var toDo = all ? null : !isMet ? first : open != null && !InPerson(first) && !InPerson(open) ? open : null;
            string place = all || anywhere ? "wherever you are" : $"at {first.Str("room_name")}", taker = row.Str("turn_in_name");
            row["next_step"] = toDo?["title"] ?? Text(all ? $"Turn in to {taker}" : $"Record this step {place} (+quest/check)");
            row["next_instructions"] = toDo?["instructions"] ?? Text(all ? $"Speak with {taker} and turn in this quest." : $"You have done this step. Record it {place} (+quest/check {row.Str("giver_id")}={key}).");
            string room = all || toDo == null && anywhere ? isTakerHere ? Hall : TakerOf(pack, entry).Room : (toDo ?? first).Str("room_entry");
            (row["next_room_entry"], row["next_room_name"]) = (Text(room), Text(RoomName(room)));
            row["next_objective_ready"] = Yes(isMet);
            row["turn_in_here"] = Yes(isTakerHere);
            row["ready_to_finish"] = Yes(all);
            row["can_check_now"] = Yes(isMet && (anywhere || first.Str("room_entry") == Hall));
            row["can_finish_now"] = Yes(all && isTakerHere);
            row["check_cmd"] = Text($"+quest/check {row.Str(isTakerHere ? "turn_in_id" : "giver_id")}={key}");
            row["finish_cmd"] = Text($"+quest/finish {row.Str("turn_in_id")}={key}");
            row["abandon_cmd"] = Text($"+quest/abandon {row.Str("giver_id")}={key}");
            return row;
        }

        internal static JsonNode Done(string pack, string entry)
        {
            var row = Row(pack, entry);
            row["completion"] = Entries(pack)[entry]["def"]["completion"];
            row["completed_at_utc"] = JsonNode.FromLong(1_797_967_000);
            return row;
        }

        /// <summary>The steps of the tour that are over, the last one first.</summary>
        internal static JsonNode[] TourUpTo(int steps) =>
            All.Where(quest => quest.Pack == Tour && quest.Entry.StartsWith("quest.guide_", StringComparison.Ordinal)).Take(steps).Reverse().Select(quest => Done(quest.Pack, quest.Entry)).ToArray();

        internal static JsonNode Frame(JsonNode[] active = null, JsonNode[] available = null, JsonNode[] completed = null, string room = "#110")
        {
            static JsonNode List(JsonNode[] rows)
            {
                var list = JsonNode.NewArray();
                foreach (var row in rows ?? Array.Empty<JsonNode>()) list.Add(row);
                return list;
            }
            return RecordedPortServer.Object(
                ("schema", JsonNode.FromLong(1)), ("room_id", Text(room)), ("room_name", Text("Exchange Hall")), ("active", List(active)), ("available", List(available)), ("completed", List(completed)));
        }

        /// <summary>A line with which the server refuses a command.</summary>
        internal static JsonNode Refusal(string words) => JsonNode.Parse($@"[{{""text"":{Text(words).ToJson()},""tag"":""error""}}]");

        internal static JsonNode Mark(string marker, string pack, string entry)
        {
            var row = Row(pack, entry);
            string who = marker == "turn_in" ? "turn_in" : "giver";
            return RecordedPortServer.Object(("category", row["category"]), ("command", Text(string.Empty)), ("count", JsonNode.FromLong(1)), ("marker", Text(marker)), ("npc_id", row[$"{who}_id"]), ("npc_name", row[$"{who}_name"]),
                ("quest_key", row["key"]), ("title", row["title"]));
        }
    }
}
#endif
