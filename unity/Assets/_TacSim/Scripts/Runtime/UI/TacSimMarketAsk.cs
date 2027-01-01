using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The bulletin and the sky chart get old, and a chart can be missing. Whichever page shows the runs asks for them again, once, and no page asks
    /// for what another one has asked for already.
    /// </summary>
    internal sealed class TacSimMarketAsk
    {
        /// <summary>In real seconds: how long the bulletin and the chart hold, and how long an answer can take.</summary>
        private const float ChartHolds = 3_600f, BulletinLate = 10f, AsksAfter = 5f, GivesUpAfter = 15f;

        private readonly TacSimHudController _hud;
        private long? _askedForBulletin;
        private float? _askedForChart;
        private string _missedChartFor;
        private float _missedSince;
        private bool _askedForMissed;

        internal TacSimMarketAsk(TacSimHudController hud) => _hud = hud;

        /// <summary>Whether the chart of this port was asked for and did not come.</summary>
        internal bool HasNoChart => _missedChartFor != null && Time.unscaledTime - _missedSince >= GivesUpAfter;

        /// <summary>A page comes or goes: then it can ask again for what is old.</summary>
        internal void Begin() => (_askedForBulletin, _askedForChart, _missedChartFor) = (null, null, null);

        /// <summary>At each draw: since when the chart of this port is missing.</summary>
        internal void Note(TacSimTradeAndShipState trade)
        {
            string here = TacSimSpreads.Here(trade);
            if (here.Length == 0 || trade.HasChartHere) _missedChartFor = null;
            else if (_missedChartFor != here) (_missedChartFor, _missedSince, _askedForMissed) = (here, Time.unscaledTime, false);
        }

        /// <summary>About once a second while the page can be seen and the server can hear it.</summary>
        internal void Look(TacSimTradeAndShipState trade)
        {
            double holds = TacSimSpreads.Day / TacSimIcRate.Now + BulletinLate;
            if (TacSimSpreads.AgeSeconds(trade, trade.Rigs.Clock.Now) > holds && _askedForBulletin != trade.BulletinPublishedIcSecs)
            {
                _askedForBulletin = trade.BulletinPublishedIcSecs;
                _hud.AskForTrade();
            }
            Note(trade);
            if (_missedChartFor != null && !_askedForMissed && Time.unscaledTime - _missedSince >= AsksAfter)
            {
                _askedForMissed = true;
                _hud.AskForSkyChart();
            }
            else if (trade.HasChartHere && Time.unscaledTime - trade.ChartReadAt >= ChartHolds && _askedForChart != trade.ChartReadAt)
            {
                _askedForChart = trade.ChartReadAt;
                _hud.AskForSkyChart();
            }
        }
    }
}
