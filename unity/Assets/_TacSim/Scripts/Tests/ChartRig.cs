using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The ways in of the tests to the ports and sites of the solar chart.</summary>
    internal static class ChartRig
    {
        /// <summary>The time that a player needs before a press on something that has just moved.</summary>
        internal static void Wait() => Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;

        internal static TacSimChartActs Acts(TacSimSolarSystemMap map) => map.Places.Acts;
        internal static string Label(TacSimSolarSystemMap map, string id) => map.ButtonOf(id)?.Says;

        /// <summary>Presses this button of the card once, as the mouse does.</summary>
        internal static void Press(TacSimSolarSystemMap map, string id)
        {
            Wait();
            var button = map.ButtonOf(id);
            Assert.IsNotNull(button, $"there is no {id}. The card reads:\n{map.Places.Card.Shown}");
            button.Button.onClick.Invoke();
        }

        /// <summary>The one press of `Add to the plan`.</summary>
        internal static void Depart(TacSimSolarSystemMap map)
        {
            Wait();
            map.DispatchQueueDepart();
        }

        /// <summary>What the chart asks to put under "To file", as the command of one order.</summary>
        internal static List<string> AddedBy(TacSimSolarSystemMap map)
        {
            var added = new List<string>();
            map.OnAddToPlanRequested += (order, _) => added.Add(order);
            return added;
        }

        /// <summary>The row of this place as it reads, or null.</summary>
        internal static string Row(TacSimSolarSystemMap map, string venue)
        {
            var table = map.Places.List.Table;
            int at = table.Standing.ToList().FindIndex(row => row.Key == venue);
            return at < 0 ? null : table.Shown[at];
        }

        /// <summary>A trade feed of a ship that lies at Ceres, for charts that are drawn without a client.</summary>
        internal static TacSimTradeAndShipState AtCeres(TacSimHudController hud)
        {
            var trade = new TacSimTradeAndShipState();
            hud.BindTradeState(trade);
            trade.ApplyPortTradeFeed(TacSimSpreadsTests.Frame(TacSimSpreadsTests.Ship()));
            return trade;
        }
    }
}
