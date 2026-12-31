using System.Text.RegularExpressions;

namespace TacSim.UI
{
    /// <summary>
    /// The commands of a home and its guests. What the window shows of them comes from a feed, in `TacSimSquadFeeds.cs`.
    /// Without the number of a home the game takes the only one that the player has, so each command names it.
    /// </summary>
    public static class TacSimHomeCommands
    {
        private static readonly Regex RxSafeActor = new Regex(
            @"^[#A-Za-z0-9][A-Za-z0-9 .,'_-]{0,47}$",
            RegexOptions.Compiled);

        public static string BuildGuestAddCommand(string rawPlayer, string tenancyId)
        {
            string who = (rawPlayer ?? string.Empty).Trim();
            string home = TacSimSquadAndLogCommands.StripNumericId(tenancyId);
            return home.Length > 0 && RxSafeActor.IsMatch(who) ? $"+guest add {who} home=#{home}" : string.Empty;
        }

        /// <summary>By the guest's number: that finds them wherever they are, and also when they are gone from the game.</summary>
        public static string BuildGuestRemoveCommand(string guestId, string tenancyId)
        {
            string who = TacSimSquadAndLogCommands.StripNumericId(guestId);
            string home = TacSimSquadAndLogCommands.StripNumericId(tenancyId);
            return who.Length > 0 && home.Length > 0 ? $"+guest remove #{who} home=#{home}" : string.Empty;
        }

        public static string BuildHomeLeaveCommand(string tenancyId)
        {
            string home = TacSimSquadAndLogCommands.StripNumericId(tenancyId);
            return home.Length > 0 ? $"+home/leave #{home}" : string.Empty;
        }
    }
}
