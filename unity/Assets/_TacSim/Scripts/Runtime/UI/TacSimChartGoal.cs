using TacSim.Space;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>Where the quest goes on, as the solar chart shows it: its port or site, and the body in the picture. It has no words.</summary>
    internal readonly struct TacSimChartGoal
    {
        /// <summary>The venue word of the port or the site, or null.</summary>
        internal readonly string Port;
        /// <summary>Its body in the picture, with a moon at its planet, or null.</summary>
        internal readonly string Body;

        private TacSimChartGoal(string port, string body) => (Port, Body) = (port, body);

        internal static TacSimChartGoal Of(TacSimHudController hud, TacSimQuestJournal journal, TacSimSolarChartFrame frame)
        {
            string port = hud != null ? hud.PortOfTheQuest : null;
            if (string.IsNullOrEmpty(port)) port = MiningSite(journal);
            if (string.IsNullOrEmpty(port)) port = HintOf(journal, frame)?.PortId;
            if (string.IsNullOrEmpty(port)) return default;
            port = TacSimTradeAndShipState.ResolveCanonicalVenuePortId(port);
            string body = frame?.FindPlace(port)?.Body ?? (TacSimReference.HasPort(port) ? TacSimReference.BodyOfPort(port) : null);
            return new TacSimChartGoal(port, frame == null || string.IsNullOrEmpty(body) ? body : frame.PrimaryBodyId(body));
        }

        /// <summary>The landing site where the open quest wants ore mined, or null.</summary>
        private static string MiningSite(TacSimQuestJournal journal) =>
            journal != null && journal.TryGetActiveSurfaceMiningStatus(out var mine) && !mine.MineDone && TacSimReference.HasPort(mine.Site) ? mine.Site : null;

        /// <summary>The port that the open step of the quest leads to, or the one of the next step, as the chart has always asked for it. Null for none.</summary>
        internal static QuestDestinationHint? HintOf(TacSimQuestJournal journal, TacSimSolarChartFrame frame)
        {
            if (journal == null) return null;
            if (journal.TryGetActiveDestinationPort(out var hint)) return hint;
            if (journal.TryGetActiveSurfaceMiningStatus(out var mine) && mine.MineDone)
            {
                string port = TacSimQuestJournal.InferStationPortFromRoomEntry(journal.GetTrackedActiveQuest()?.NextRoomEntry);
                if (string.IsNullOrEmpty(port)) port = "ceres";
                return new QuestDestinationHint(mine.QuestTitle, port, TacSimReference.HasPort(port) ? TacSimReference.PortName(port) : port);
            }
            string here = !string.IsNullOrEmpty(frame?.Vantage?.Port) ? frame.Vantage.Port : frame?.Vantage?.Body;
            return journal.TryGetNextGuidedOfferDestination(here, out hint) ? hint : (QuestDestinationHint?)null;
        }
    }
}
