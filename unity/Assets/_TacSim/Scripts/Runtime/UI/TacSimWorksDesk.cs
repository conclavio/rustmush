using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimBayDesk;

namespace TacSim.UI
{
    /// <summary>What the client asks of the works and the yard, as `docs/interface/08-panel-feeds.md` has it. What they say is in <see cref="TacSimWorksState"/>.</summary>
    internal static class TacSimWorksDesk
    {
        private static readonly string[] Fronts = { "works", "yard" };

        /// <summary>An order is closed by the time that the yard hands its hull over.</summary>
        public static JsonNode EveryOrder()
        {
            var asks = JsonNode.NewObject();
            asks["include_closed"] = JsonNode.FromBool(true);
            return asks;
        }

        /// <summary>The one recipe with what so many runs of it take.</summary>
        public static JsonNode OfRecipe(string recipe, int quantity)
        {
            var asks = JsonNode.NewObject();
            asks["recipe"] = JsonNode.FromString(recipe);
            asks["quantity"] = JsonNode.FromLong(quantity);
            return asks;
        }

        /// <summary>The row of the recipe that was asked for, and the front that has it.</summary>
        public static (JsonNode Row, string Front) QuotedRow(JsonNode recipes)
        {
            foreach (string front in Fronts)
                if (ListOf(recipes[front])?.FirstOrDefault() is JsonNode row) return (row, front);
            return (null, "works");
        }
    }
}
