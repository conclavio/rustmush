using System.Collections.Generic;

namespace TacSim.UI
{
    /// <summary>The goods that an order can name, in groups, for the list of the form. The page with the runs fills it.</summary>
    internal static class TacSimOrderGoods
    {
        /// <param name="isBuy">For an order to buy. Else for one that sells, where the goods aboard come first.</param>
        /// <param name="port">Where the order would run, or null when nobody can name it.</param>
        internal static List<TacSimKitPickGroup> Of(TacSimHudController hud, bool isBuy, string port) => new List<TacSimKitPickGroup>();
    }
}
