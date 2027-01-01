using System.Collections.Generic;

namespace TacSim.UI
{
    /// <summary>A good that gains on the way back, with the orders that a pick adds.</summary>
    internal sealed class TacSimWayBackRow
    {
        /// <summary>The id of the good, and its name for the player.</summary>
        public string Good, Name;
        /// <summary><see cref="Prices"/> stands under the name: `450 cr there, 520 cr at home`. <see cref="Gain"/> stands at the right: `+70 cr a tonne`.</summary>
        public string Prices, Gain;
        /// <summary>What the orders are called under "To file", and the orders, as <see cref="TacSimHudController.AddToPlan(string, IReadOnlyList{string}, string)"/> takes them.</summary>
        public string Label;
        public IReadOnlyList<string> Orders;
    }

    /// <summary>What sells for more at home than it costs at the port where the plan ends. The page with the runs fills it.</summary>
    internal static class TacSimWayBack
    {
        /// <summary>The head of the list: `From Stickney Yards to Ceres Freeport, by name`. Null without rows.</summary>
        internal static string HeadOf(TacSimHudController hud) => null;

        /// <summary>By name, and none is marked. Empty when nothing gains, or nobody knows: then there is no button.</summary>
        internal static List<TacSimWayBackRow> Of(TacSimHudController hud) => new List<TacSimWayBackRow>();
    }
}
