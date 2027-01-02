using TacSim.Core;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>The words that the vaults share with the lots and the things. What a vault is called is in <see cref="TacSimMoneyWords.Store"/>, and its rows are in <see cref="TacSimThingRows"/>.</summary>
    internal static class TacSimVaults
    {
        /// <summary>The number of a thing or a vault as a command takes it, or null.</summary>
        internal static string IdOf(JsonNode row, string key) => row[key].IsNumber || IsText(row, key) ? Plain(row, key) : null;

        internal static string Of(JsonNode row) => Whose(row, string.Empty, name => $", of {name}");

        /// <summary>The owner of a thing that is not the player's.</summary>
        internal static string OwnerOf(JsonNode row) =>
            IsTrue(row, "is_personal") ? string.Empty : $", of {Plain(row["owner"], "name", "an owner who is hidden from you")}";
    }
}
