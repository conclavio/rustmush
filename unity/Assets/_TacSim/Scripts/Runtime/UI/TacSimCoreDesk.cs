using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimBayDesk;

namespace TacSim.UI
{
    /// <summary>
    /// The Registry's register of end users, as `end_user` of `port.operations` says it, for the World window. The twins are `coreDesk.ts` on the web and
    /// `cores.rs` of the terminal, and `web/src/lib/fixtures/works_desk_words.json` holds all three to the same words. The core shop with its own view of
    /// the register is in <see cref="TacSimCoreTable"/>.
    /// </summary>
    internal static class TacSimCoreDesk
    {
        private const string Unknown = TacSimFeedWords.Unknown;

        private static TacSimBayGroup Group(string title, params TacSimBayLine[] lines) => new TacSimBayGroup { Title = title, Lines = lines.ToList() };

        // ---- The register -------------------------------------------------------------------------------

        /// <summary>Where the player stands with the Registry's Class III end users. The World window shows it too.</summary>
        public static TacSimBayGroup RegisterOf(JsonNode row)
        {
            const string title = "Class III end user";
            string account = $"account #{Said(row, "entitlement_account_id", Unknown)}";
            string status = row.Str("status");
            if (status == "registered") return Group(title, Line($"You are registered as a Class III end user, {account}."));
            if (status == "suspended") return Group(title, Line($"The Registry has suspended your registration as a Class III end user, {account}.", true));
            if (status != "unlisted") return Group(title, Line($"Your standing with the Registry is {Said(row, "status", Unknown)}."));
            string fee = Price(row, "fee");
            var gate = Priced(PortGateButton.From(row, "can_apply"), fee);
            string names = Deed("Register as a Class III end user", $" for {fee}, once", gate);
            return Group(title, Line($"You are not registered as a Class III end user, so no shop makes you a Class III core. It costs {fee}, once.", false,
                Act("Register", names, "+enduser/apply go", gate)));
        }
    }
}
