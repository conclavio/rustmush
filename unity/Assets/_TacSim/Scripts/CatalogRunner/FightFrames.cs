#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using TacSim.Core;

namespace TacSim.Tests
{
    /// <summary>The frames of a fight for pictures and tests: those that stories of the server recorded, and what is changed in them by hand.</summary>
    internal static class FightFrames
    {
        /// <summary>A tank on a small yard, with a lock that was read, a lost track and a typed rule: the one scene of all three clients.</summary>
        internal static JsonNode Tank => Of("cockpit_frame");
        /// <summary>A lead of two squads in a hold on the Proving Ground, with two rules and a lock.</summary>
        internal static JsonNode Hold => Of("cockpit_hold");
        /// <summary>A pilot of a practice detachment whose leader has given an order.</summary>
        internal static JsonNode Detachment => Of("cockpit_detachment");
        /// <summary>A machine in an open field of the world.</summary>
        internal static JsonNode Field => Of("field_frame");
        internal static JsonNode Yard => Of("arena_map");
        /// <summary>The whole Proving Ground, 256 by 256 cells.</summary>
        internal static JsonNode Ground => Of("arena_map_ground");

        private static JsonNode Of(string name) => ScreenStage.Fixture($"cockpit/{name}.json");

        /// <summary>The same frame with other values for these keys.</summary>
        internal static JsonNode With(this JsonNode frame, string change)
        {
            foreach (var one in JsonNode.Parse(change).AsObject()) frame[one.Key] = one.Value;
            return frame;
        }

        /// <summary>A Mk2 by hand, from the tank of the recording: a cannon on the right arm, a laser that warms, a machine gun.</summary>
        internal static JsonNode Mk2(int heat = 20, bool hasCannon = true, int cannonMs = 0) => Tank.With($@"{{ ""unit_type"": ""tacsim.unit.biped_mk2"", ""heat"": {{ ""heat"": {heat}, ""max"": 60, ""overheated"": false }}, ""weapons"": [{(hasCannon ? Gun("cannon", 22, 24, 95, 0, cannonMs) + "," : "")}{Gun("laser", 500, 500, 80, 20)},{Gun("machine_gun", 540, 600, 60, 0)}] }}");

        private static string Gun(string id, int rounds, int most, int percent, int heat, int readyInMs = 0) =>
            $@"{{ ""id"": ""{id}"", ""ready"": {(readyInMs == 0 ? "true" : "false")}, ""ready_in_ms"": {readyInMs}, ""rounds"": {rounds}, ""rounds_max"": {most}, ""range_band"": {{ ""index"": 1, ""of"": 2, ""max_range_cm"": 150000, ""dispersion_mrad"": 3 }}, ""bands_cm"": [150000, 300000], ""percent"": {percent}, ""p_permille"": {percent * 10}, ""heat_per_shot"": {heat}, ""armed"": null }}";

        /// <summary>A pod aboard the Salt Moth.</summary>
        internal const string Ship = @"{ ""ship_sim"": { ""hull_name"": ""Salt Moth"", ""mode"": ""skirmish"", ""others"": false, ""drill_title"": null, ""target_s"": null, ""docked"": false, ""voyage_dest"": ""Ceres Freeport"", ""voyage_eta_s"": 29 } }";

        /// <summary>
        /// The room is a pod of the simulator. The one that all three clients share says nothing of it, as a field does.
        /// </summary>
        /// <param name="size">How many machines the match has on each side.</param>
        internal static void TellPod(ScreenStage stage, int size)
        {
            var room = stage.Parts["rooms"]["simulator"].Clone();
            room["ambient"]["tacsim"] = JsonNode.Parse($@"{{ ""mode"": ""simulator"", ""room"": ""pod"", ""in_pod"": true, ""match_state"": ""running"", ""ai_fill"": {size}, ""my_team"": ""red"" }}");
            stage.Tell("room", room);
        }

        /// <summary>The player sits down with this frame, on this ground: in a pod, or in the field that the frame names.</summary>
        internal static void Sit(ScreenStage stage, JsonNode frame, JsonNode ground = null)
        {
            int size = frame.Str("mode") == "hold" ? 6 : 1;
            if (!frame.ContainsKey("campaign")) TellPod(stage, size);
            var map = ground ?? Yard;
            map["match"] = frame["match"];
            stage.Push("arena.map", map);
            stage.Push("arena.cockpit", frame);
            // The section of the port says how many fly on each side.
            if (!frame.ContainsKey("campaign")) stage.Hud.Fight.HearSimulator(JsonNode.Parse($@"{{ ""match_state"": ""running"", ""ai_fill"": {size}, ""slots"": [] }}"));
        }
    }
}
#endif
