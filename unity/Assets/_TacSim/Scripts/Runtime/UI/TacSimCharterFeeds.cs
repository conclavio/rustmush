using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// The player's charter, the account that pays its buyout, and their prospecting license, for the windows that show them
    /// beside something else (doc 53 unit CL.39). The hud says which of them is on the screen.
    /// </summary>
    internal sealed class TacSimCharterFeeds
    {
        private readonly PortFeedPane _charter = new PortFeedPane(TacSimMarketBooks.Feed, "coop", "credit");
        private readonly PortFeedPane _license = new PortFeedPane(TacSimTreasury.OperationsFeed, "license");
        private readonly TacSimAskAgain _again = new TacSimAskAgain();

        public PortSectionView Coop => _charter.View("coop");
        public PortSectionView License => _license.View("license");
        /// <summary>The charter for the planners.</summary>
        public ParsedCoopStatement Statement => TacSimTreasury.StatementOf(Coop, _charter.View("credit"));

        /// <summary>It may run in every frame.</summary>
        public void Follow(PortFeedStore feeds, bool charter, bool license)
        {
            _charter.Follow(charter, feeds);
            _license.Follow(license, feeds);
            if (license && _again.IsDue(License)) _license.Refresh();
        }

        public void AskCharter() => _charter.Refresh();
        public void AskLicense() => _license.Refresh();
    }

    /// <summary>
    /// Asks again once for a section when a time in it has passed that no hint tells of. The frame tells the time at which it
    /// was made, so its times are reckoned when it comes.
    /// </summary>
    internal sealed class TacSimAskAgain
    {
        private Core.JsonNode _frame;
        private float _at = float.MaxValue;

        public bool IsDue(PortSectionView view)
        {
            if (view.Frame == null) return false;
            float now = UnityEngine.Time.unscaledTime;
            if (!ReferenceEquals(view.Frame, _frame))
            {
                _frame = view.Frame;
                double? next = TacSimTreasury.NextTimeIn(view.Data, view.Frame);
                _at = next.HasValue ? now + (float)next.Value : float.MaxValue;
            }
            if (now < _at) return false;
            _at = float.MaxValue;
            return true;
        }
    }
}
