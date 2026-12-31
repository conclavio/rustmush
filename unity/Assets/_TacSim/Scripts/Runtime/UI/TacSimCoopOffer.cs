using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// What the Co-op offers in the window of its desk, from `coop_offer` of `port.finance` (doc 53 unit CL.39), and the button
    /// that signs a player on with the name in the box.
    /// </summary>
    internal sealed class TacSimCoopOffer
    {
        /// <summary>The button's label while nothing was read.</summary>
        public const string SignOn = "SIGN ON";
        /// <summary>What Enter in the box of the name does.</summary>
        public const string SignOnCommand = "ui:coop_sign_on";

        private readonly TacSimHudController _hud;
        private readonly PortFeedPane _feed = new PortFeedPane(TacSimMarketBooks.Feed, "coop_offer");
        private string _above = string.Empty;

        public TacSimCoopOffer(TacSimHudController hud) => _hud = hud;

        private bool IsOpen => _hud.IsDetailModalOpenFor(SignOnCommand);

        /// <summary>The window has just been opened.</summary>
        /// <param name="above">The words that stand above the offer.</param>
        public void Open(string above)
        {
            _above = above;
            Draw();
        }

        public void Follow(PortFeedStore feeds) => _feed.Follow(IsOpen, feeds);

        public void Draw()
        {
            if (IsOpen) _hud.Talks.Panel.Redraw();
        }

        private TacSimActCard Card => _feed.View("coop_offer").Data is { } offer ? TacSimTreasury.OfferCard(offer, _hud.GetModalInputValue()) : null;

        /// <summary>What stands in the window now, as rich text.</summary>
        internal string Words
        {
            get
            {
                var view = _feed.View("coop_offer");
                string words = Card?.Text ?? (view.State == PortSectionState.NotHere ? TacSimTreasury.NoOffer
                    : $"<b>What the Co-op offers</b>\n{MushProtocol.EscapeUnityRichText(view.Notice)}");
                if (view.Data != null && view.Notice != null) words += $"\n<i>{MushProtocol.EscapeUnityRichText(view.Notice)}</i>";
                return $"{_above}{words}\n\nThe name of the ship is in the box below. No other ship may have it.";
            }
        }

        internal TacSimAct Act(bool isQuest)
        {
            var act = Card?.Acts[0] ?? TacSimAct.Off(SignOn, null);
            act.Kind = isQuest ? TacSimKitKind.Quest : TacSimKitKind.Normal;
            act.Reads = () => _feed.View("coop_offer");
            act.After = _feed.Refresh;
            return act;
        }

        public bool Press() => IsOpen && _hud.TriggerDetailModalButtonContaining(SignOn);
    }
}
