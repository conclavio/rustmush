using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The void that the server offers after a field in which the player's party fired on a friend (doc 53 unit CL.38a).
    /// **The server drops it at the player's next command** (Q-53-9), and a question that a window sends by itself is one.
    /// So while an offer is open the client sends none. To ask for a feed is no command. The twins are
    /// `web/src/lib/tacsim/voidOffer.svelte.ts` and the terminal's `void_offer.rs`.
    /// </summary>
    internal sealed class TacSimVoidOffer
    {
        private const string Feed = "port.operations";
        private const string Section = "active_fields";
        /// <summary>The game's clock runs this much faster than the real one.</summary>
        internal const float IcRate = 24f;

        private readonly PortFeedStore _feeds;
        private JsonNode _offer;
        /// <summary>The answer that was read last.</summary>
        private JsonNode _frame;
        private float _until;

        public TacSimVoidOffer(PortFeedStore feeds)
        {
            _feeds = feeds;
            // No window has to be open for it.
            feeds.Watch(Feed, Section);
        }

        public bool IsOpen => _offer != null && Time.unscaledTime < _until;

        /// <summary>
        /// One is open, or nobody knows yet: after a login the room comes before the first word of an offer.
        /// </summary>
        public bool MayBeOpen
        {
            get
            {
                if (!_feeds.IsSettled(Feed, Section)) return true;
                // The answer can have come in this frame, before the windows were told.
                Read();
                return IsOpen;
            }
        }

        /// <summary>The `void_offer` of the section, or null when there is none.</summary>
        public JsonNode Offer => IsOpen ? _offer : null;

        /// <summary>Reads a new answer of the feed. The offer that it holds runs out by the clock of the game.</summary>
        public void Read()
        {
            var view = _feeds.View(Feed, Section);
            if (view.Data != null && ReferenceEquals(view.Frame, _frame)) return;
            _frame = view.Frame;
            _offer = view.Data != null && view.Data["void_offer"].IsObject ? view.Data["void_offer"] : null;
            if (_offer == null) return;
            bool known = _offer["until_ic"].IsNumber && _frame["now_ic"].IsNumber;
            _until = known ? Time.unscaledTime + (_offer.Long("until_ic") - _frame.Long("now_ic")) / IcRate : float.MaxValue;
        }

        /// <summary>The player has sent a command.</summary>
        public void CommandSent()
        {
            if (IsOpen) End();
        }

        /// <summary>Asks again once when the time of an offer has passed.</summary>
        public void Tick()
        {
            if (_offer != null && !IsOpen) End();
        }

        private void End()
        {
            _offer = null;
            _feeds.Refresh(Feed, Section);
        }
    }
}
