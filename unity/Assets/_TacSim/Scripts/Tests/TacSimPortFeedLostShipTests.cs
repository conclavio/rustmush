using TacSim.Core;

namespace TacSim.Tests
{
    /// <summary>The sample of the owner of a lost ship, for the tests of the lots in the older tab. The vaults and the cargo themselves are in <see cref="TacSimThingsTests"/>.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private void LoseAShip()
        {
            var lost = Sample("port_finance_lost_ship.json");
            foreach (string section in new[] { "vaults", "lots" }) _server.Frames[Finance][section] = lost[section];
        }

        private JsonNode Cargo => Row(Finance, "lots", 0);
        private static string What(JsonNode lot) => $"{lot.Long("quantity")} × {lot.Str("good_label")}, grade {lot.Long("grade")}";
    }
}
