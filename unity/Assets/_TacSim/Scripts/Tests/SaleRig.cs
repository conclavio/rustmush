using System.Linq;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>What the player reads and presses in For sale and in Wanted, by the number of the listing.</summary>
    internal static class SaleRig
    {
        private static string Key(ulong id, bool locker) => TacSimSaleBoard.KeyOf(id, locker);

        /// <summary>The row as it reads: its cells, the line under them, its button, and what stands under the row. Null when it is not there.</summary>
        /// <param name="locker">The row under that bid, for a sale out of the locker.</param>
        internal static string Row(TacSimHudController hud, ulong id, bool locker = false)
        {
            var rows = hud.Sale.Shown?.Rows;
            for (int i = 0; rows != null && i < rows.Count; i++)
                if (rows[i].Key == Key(id, locker)) return hud.Sale.List.Table.Shown[i];
            return null;
        }

        /// <summary>The listings of the open view, in their order.</summary>
        internal static ulong[] Ids(TacSimHudController hud) => hud.Sale.Shown?.Listings.Select(row => row.ListingId).ToArray() ?? new ulong[0];

        /// <summary>The rows of the open view as they read, without the heads of the shops.</summary>
        internal static string[] Rows(TacSimHudController hud) => Ids(hud).Select(id => Row(hud, id)).ToArray();

        internal static TacSimKitButton Act(TacSimHudController hud, ulong id, bool locker = false) => hud.Sale.List.Table.ButtonOf(Key(id, locker));

        /// <summary>What stands on the button of the row, and whether it can be pressed.</summary>
        internal static (string Says, bool IsOn) Reads(TacSimHudController hud, ulong id, bool locker = false) => Act(hud, id, locker) is { } act ? (act.Says, act.Button.interactable) : (null, false);

        /// <summary>A press of a player who has seen the rows for a moment.</summary>
        internal static void Press(TacSimHudController hud, ulong id, bool locker = false)
        {
            AMoment();
            Act(hud, id, locker).Button.onClick.Invoke();
        }

        /// <summary>The time that a player needs before the next press, on the clock of a client and on that of a picture.</summary>
        internal static void AMoment()
        {
            Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;
            ScreenStage.AMoment();
        }

        internal static TacSimSaleAmount Amount(TacSimHudController hud, ulong id, bool locker = false) => hud.Sale.List.Table.PartOf(Key(id, locker)) as TacSimSaleAmount;
    }
}
