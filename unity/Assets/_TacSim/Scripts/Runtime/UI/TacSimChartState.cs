using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>What a part of the solar chart is drawn from. It is made anew for each draw, and nobody keeps it.</summary>
    internal sealed class TacSimChartState
    {
        /// <summary>
        /// Whether there is a chart, in the words of the kit: not here yet, no answer, refused in the words of the server, or data, which can be
        /// old and then has its trouble.
        /// </summary>
        internal PortSectionView View;
        /// <summary>The chart, or null.</summary>
        internal TacSimSolarChartFrame Frame;
        internal TacSimChartPick Pick;
        internal TacSimSurveys Surveys;
        internal TacSimKitDesk Desk;

        /// <summary>The next four can be null: many tests build the chart alone.</summary>
        internal TacSimTradeAndShipState Trade;
        internal SpaceFlightController Space;
        internal TacSimQuestJournal Journal;
        internal TacSimHudController Hud;

        /// <summary>The venue word of the port or the site where the quest goes on, and its body in the picture. Null for none.</summary>
        internal string QuestPort, QuestBody;

        /// <summary>`loaded` of a flight is for the player's own ship, which lies where the chart is of.</summary>
        internal bool HasOwnLoad => Frame != null && Frame.Vantage.IsAboard;
        /// <summary>The chart is of a landing site, which a ship leaves for its home port alone.</summary>
        internal bool IsOnPad => Frame?.FindPlace(Frame.Vantage.Port)?.IsSite == true;
    }

    /// <summary>The picture of the sky, the ports and sites, or the belts: one of the three parts of the solar chart.</summary>
    internal interface ITacSimChartView
    {
        /// <summary>Draws all of it as it is now, in one go.</summary>
        /// <param name="size">Of the part that it stands in: <see cref="TacSimChart.Sky"/> or <see cref="TacSimChart.Right"/>.</param>
        void Draw(TacSimChartState state, Vector2 size);
        /// <summary>Whether it can be seen: its side is the open one, and the chart is open. A list in it closes, and a first press of its own ends.</summary>
        void SetShown(bool on);
        /// <summary>Another character plays.</summary>
        void Reset();
        /// <summary>Esc closes first what lies open in it.</summary>
        /// <returns>False when nothing did.</returns>
        bool Leaves();
        /// <summary>All words on it, a line each, for the tests.</summary>
        string Words { get; }
    }
}
