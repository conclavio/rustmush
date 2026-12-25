using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;

namespace TacSim.Net
{
    /// <summary>
    /// The offers of the newest frame of `panel.offers` (doc 53 unit CL.10b, Q-53-6), as `docs/interface/08-panel-feeds.md`
    /// describes it, and the answers that they point at. A button comes from this feed alone, and never from a line of the
    /// game. A server that never sends one offers nothing. The buttons are made in <see cref="UI.TacSimOffers"/>.
    /// </summary>
    public sealed class PanelOffers
    {
        public const string Feed = "panel.offers";
        internal const string QuestsFeed = "tacsim.quests";
        private const int Version = 1;

        private readonly PortFeedStore _feeds;
        private List<JsonNode> _offers = new List<JsonNode>();
        /// <summary>The last frame of the quests, which the server pushes too.</summary>
        private JsonNode _quests;
        /// <summary>What the player dismissed. It stays in the list while it stands, and can come back.</summary>
        private readonly HashSet<string> _dismissed = new HashSet<string>(StringComparer.Ordinal);
        private Action _close;

        /// <summary>There may be other buttons to draw.</summary>
        public event Action OnChanged;

        public PanelOffers(PortFeedStore feeds)
        {
            _feeds = feeds;
            _feeds.OnViewsChanged += () =>
            {
                if (_offers.Count > 0) OnChanged?.Invoke();
            };
        }

        /// <summary>A new list. It asks for the rows again, since the one who made an offer can have come just now.</summary>
        public void Observe(JsonNode frame)
        {
            bool known = frame["schema"].Str("id") == Feed && frame["schema"].StrictInt("version", -1) == Version;
            Hold((known ? frame["offers"]["rows"].AsArray() : null) ?? new List<JsonNode>());
        }

        public void ObserveQuests(JsonNode frame)
        {
            _quests = frame;
            if (_offers.Count > 0) OnChanged?.Invoke();
        }

        /// <summary>The offers that stand and that nobody dismissed, the newest first.</summary>
        public IEnumerable<JsonNode> Standing => _offers.Where(offer => !_dismissed.Contains(offer.Str("id", string.Empty)));

        /// <summary>The frame that the row of an offer is in, or null while there is none.</summary>
        public JsonNode AnswerFor(JsonNode offer)
        {
            var row = offer["row"];
            if (!row.IsObject) return null;
            return row.Str("feed") == QuestsFeed ? _quests : _feeds.View(row.Str("feed"), SectionOf(row), row["params"]).Frame;
        }

        /// <summary>Takes these offers away, each until it has another id.</summary>
        public void Dismiss(IEnumerable<string> ids)
        {
            _dismissed.UnionWith(ids);
            OnChanged?.Invoke();
        }

        /// <summary>A new login: the first frame of the connection says what stands.</summary>
        public void Connected()
        {
            _quests = null;
            Hold(new List<JsonNode>());
        }

        /// <summary>Another character plays.</summary>
        public void Clear()
        {
            _dismissed.Clear();
            Connected();
        }

        private void Hold(List<JsonNode> offers)
        {
            _offers = offers;
            var were = _close;
            _close = null;
            foreach (var row in offers.Select(offer => offer["row"]).Where(row => SectionOf(row).Length > 0))
                _close += _feeds.Show(row.Str("feed"), new[] { SectionOf(row) }, row["params"]);
            were?.Invoke();
            OnChanged?.Invoke();
        }

        private static string SectionOf(JsonNode row) => row.Str("section") ?? string.Empty;
    }
}
