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
        private readonly TacSimSecondPress _twice;
        private TacSimActButton _button;
        private string _above = string.Empty;
        private bool _hearsName;

        public TacSimCoopOffer(TacSimHudController hud)
        {
            _hud = hud;
            _twice = new TacSimSecondPress(() => IsOpen);
        }

        private bool IsOpen => _hud.IsDetailModalOpenFor(SignOnCommand);

        /// <summary>The window has just been opened.</summary>
        /// <param name="above">The words that stand above the offer.</param>
        public void Open(string above)
        {
            _above = above;
            if (!_hearsName) _hud.OnDetailModalInput(Draw);
            _hearsName = true;
            var button = _hud.DetailModalButton(SignOn);
            _button = button == null ? null : new TacSimActButton(button, _twice, () => _feed.View("coop_offer"), command =>
            {
                _hud.SendCommand(command);
                _feed.Refresh();
            });
            Draw();
        }

        public void Follow(PortFeedStore feeds) => _feed.Follow(IsOpen, feeds);

        public void Draw()
        {
            if (!IsOpen || _button == null) return;
            var view = _feed.View("coop_offer");
            string words;
            if (view.Data == null)
            {
                _button.Show(TacSimAct.Off(SignOn, null));
                words = view.State == PortSectionState.NotHere
                    ? TacSimTreasury.NoOffer
                    : $"<b>What the Co-op offers</b>\n{MushProtocol.EscapeUnityRichText(view.Notice)}";
            }
            else
            {
                var card = TacSimTreasury.OfferCard(view.Data, _hud.GetModalInputValue());
                _button.Show(card.Acts[0]);
                words = card.Text;
                if (view.Notice != null) words += $"\n<i>{MushProtocol.EscapeUnityRichText(view.Notice)}</i>";
            }
            string line = _button.Line;
            if (line.Length > 0) words += $"\n<color=#FFDF9E>{MushProtocol.EscapeUnityRichText(line)}</color>";
            _hud.SetDetailModalWords($"{_above}{words}\n\nThe name of the ship is in the box below. No other ship may have it.");
        }

        public bool Press() => _button != null && _button.Press(Draw);
    }
}
