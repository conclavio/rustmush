using System.Text.RegularExpressions;

namespace TacSim.UI
{
    /// <summary>
    /// The commands of the lunar relay foundry (+relaypair) and of the relief cruiser (+relayfleet), which
    /// `TacSimFoundryFeeds.cs` shows, and the one that locks the roster of an operation, whose muster
    /// `TacSimCampaignFeeds.cs` shows.
    /// </summary>
    public static class TacSimRelayFoundryAndMusterState
    {
        private static readonly Regex Hex16Rx = new Regex(@"([0-9a-fA-F]{16})", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex DigitsRx = new Regex(@"(\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>Bare `+relaypair` reads the foundry's stock. `+relaypair/stock` issues it, once (53a B-028).</summary>
        public const string RelayStockReadCommand = "+relaypair";

        public static string BuildRelayPairStockCommand() => "+relaypair/stock";

        public static string BuildRelayPairCollectCommand(string workOrderHex)
        {
            string hex = NormalizeWorkOrderHex(workOrderHex);
            return hex != null ? "+relaypair/collect wo#" + hex : null;
        }

        public static string BuildRelayPairCargoCommand(bool load, string halfId)
        {
            string id = NormalizeNumericId(halfId);
            if (id == null) return null;
            return (load ? "+relaypair/load #" : "+relaypair/unload #") + id;
        }

        public static string BuildRelayPairDiscoverCommand(string halfId)
        {
            string id = NormalizeNumericId(halfId);
            return id != null ? "+relaypair/discover #" + id : null;
        }

        public static string BuildRelayFleetFundCommand() => "+relayfleet/fund";
        public static string BuildRelayFleetConsentCommand() => "+relayfleet/consent yes";
        public static string BuildRelayFleetRemoveCommand() => "+relayfleet/remove";

        public static string BuildRelayFleetRefitCommand(string workOrderHex)
        {
            string hex = NormalizeWorkOrderHex(workOrderHex);
            return hex != null ? "+relayfleet/refit wo#" + hex : null;
        }

        public static string BuildMusterLockCommand(string opId)
        {
            string op = TacSimTravelSeatsOrdersState.NormalizeOperationId(opId);
            return op != null ? "+muster/lock " + op : null;
        }

        public static string NormalizeWorkOrderHex(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            Match m = Hex16Rx.Match(raw.Trim());
            return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
        }

        private static string NormalizeNumericId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            Match m = DigitsRx.Match(raw.Trim());
            return m.Success ? m.Groups[1].Value : null;
        }
    }
}
