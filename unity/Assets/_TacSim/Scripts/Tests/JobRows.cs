using TacSim.Core;

namespace TacSim.Tests
{
    /// <summary>
    /// Rows of the job board for the tests of the planner cards (doc 53 unit CL.37), made from the server's own sample. The twin
    /// of `web/src/lib/fixtures/jobRows.ts`.
    /// </summary>
    internal static class JobRows
    {
        /// <summary>A haul that the player can take, with what all its goods weigh and the room they take, null when nobody knows.</summary>
        public static JsonNode Haul(string good, long? massKg, long? volumeL, string to = "stickney", long payMinor = 90_000, long bondMinor = 1_000)
        {
            var row = RecordedPortServer.Sample("port_jobs.json")["board"]["rows"][0].Clone();
            row["pay_minor"] = JsonNode.FromLong(payMinor);
            row["bond_minor"] = JsonNode.FromLong(bondMinor);
            var load = row["haul"];
            load["good"] = JsonNode.FromString(good);
            load["mass_kg"] = massKg.HasValue ? JsonNode.FromLong(massKg.Value) : JsonNode.Null;
            load["volume_l"] = volumeL.HasValue ? JsonNode.FromLong(volumeL.Value) : JsonNode.Null;
            load["to"]["venue"] = JsonNode.FromString(to);
            return row;
        }
    }
}
