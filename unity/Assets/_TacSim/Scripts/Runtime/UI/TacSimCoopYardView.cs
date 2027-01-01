using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The Co-op yard (board 9a-4): the two fits of a Dray beside each other, and under the one that the ship does not have the button for it, or the
    /// one sentence of the server that is in the way.
    /// </summary>
    internal sealed class TacSimCoopYardView : ITacSimDeskPage
    {
        /// <summary>The name of a card in the scene, with the word of its fit behind it, and that of the buttons in it.</summary>
        internal const string CardName = "CoopFit_", ActName = "CoopAct_", NowWords = "Fitted now";
        private const float Gap = 20f, Pad = 16f, Least = 320f, ValueLine = 24f, UnderLine = 12f;

        private sealed class Card
        {
            public RectTransform Root;
            public TacSimChrome Chrome;
            public TacSimKitTag Tag;
            public TacSimPagePen Pen;
            public TacSimKitFoot Foot;
            public float FootHigh;
        }

        private readonly TacSimHudController _hud;
        private readonly Font _font;
        private readonly RectTransform _root;
        private readonly TacSimKitLine _over, _measure;
        private readonly Dictionary<string, Card> _cards = new Dictionary<string, Card>();
        private readonly PortFeedPane _hulls = new PortFeedPane(TacSimJobsDesk.FleetFeed, TacSimMindBerth.Section), _rigs = new PortFeedPane("port.operations", "rigs"), _bay = new PortFeedPane(TacSimBayDesk.Feed, TacSimBayDesk.Section);
        /// <summary>The last answers about what the yard goes by: the hold, the bay and the rigs, and the room where the player stood then.</summary>
        private readonly JsonNode[] _wentBy = new JsonNode[3];
        private string _room;
        private PortSectionView _drawn;

        internal TacSimCoopYardView(TacSimHudController hud, Font font)
        {
            (_hud, _font) = (hud, font);
            _root = TacSimKitChoices.Root(hud.Works.Host.Into, "CoopYard");
            _over = new TacSimKitLine(_root, font);
            _measure = new TacSimKitLine(_root, font);
            SetShown(false);
        }

        internal TacSimCoopYard Yard { get; private set; }
        /// <summary>The button of a fit, or null while it has none.</summary>
        internal TacSimKitButton ButtonOf(string to) => _cards.TryGetValue(to, out var card) ? card.Foot.ButtonOf(TacSimCoopYard.IdOf(to)) : null;
        internal TacSimKitButton WalkOf(string to) => _cards.TryGetValue(to, out var card) ? card.Foot.ButtonOf($"walk:{TacSimCoopYard.OfficeEntry}") : null;

        public string Title => TacSimWorksTab.NameOf(TacSimWorksSection.CoopYard);
        public string Line => TacSimCoopYard.Of(Hulls).Ship;
        private PortSectionView Hulls => _hulls.View(TacSimMindBerth.Section);

        // ---- What it asks for ---------------------------------------------------------------------------------------------

        public void SetShown(bool on)
        {
            TacSimKitWords.Switch(_root, on);
            foreach (var pane in new[] { _hulls, _rigs, _bay }) pane.Follow(on, _hud.Works?.Feeds);
            if (on) return;
            System.Array.Clear(_wentBy, 0, _wentBy.Length);
            _room = null;
        }

        /// <summary>
        /// Whether the yard takes the ship goes by its hold, its rigs, its repairs and where the player is. No hint of `hulls` tells of those, so a new
        /// answer about one of them, and another room, asks for it again.
        /// </summary>
        public void Follow()
        {
            var feeds = _hud.Works.Feeds;
            foreach (var pane in new[] { _hulls, _rigs, _bay }) pane.Follow(true, feeds);
            var now = new[] { _hud.Trade?.ShipView?.Data, _bay.View(TacSimBayDesk.Section).Data, _rigs.View("rigs").Data };
            bool isNew = _room != null && _room != _hud.QuestJournal.ShownRoomEntry;
            _room = _hud.QuestJournal.ShownRoomEntry;
            for (int i = 0; i < now.Length; i++)
            {
                if (now[i] == null) continue;
                isNew |= _wentBy[i] != null && !ReferenceEquals(now[i], _wentBy[i]);
                _wentBy[i] = now[i];
            }
            if (isNew) Ask();
            if (!ReferenceEquals(_drawn, Hulls)) _hud.Works.Draw();
        }

        public void Ask() => _hulls.Refresh();
        public bool Leaves() => false;
        public void Reset() => Yard = null;

        // ---- Drawing ------------------------------------------------------------------------------------------------------

        public string Words => Yard == null ? string.Empty : string.Join("\n", new[] { Yard.Over }.Concat(Yard.Fits.Where(fit => _cards.ContainsKey(fit.To)).SelectMany(fit => _cards[fit.To].Pen.Says)).Where(words => !string.IsNullOrEmpty(words)));

        public void Draw(Vector2 size)
        {
            TacSimPanelColumn.Stand(_root, 0f, 0f, size.x, size.y);
            _drawn = Hulls;
            Yard = TacSimCoopYard.Of(_drawn);
            float over = _over.Show(Yard.Over, Yard.IsRefused ? TacSimKitLine.Tone.Refused : Yard.Over == TacSimCoopYard.Asking ? TacSimKitLine.Tone.Quiet : TacSimKitLine.Tone.Reason, size.x);
            _over.Root.anchoredPosition = Vector2.zero;
            float top = over > 0f ? over + UnderLine : 0f, wide = Mathf.Floor((size.x - Gap) / 2f);
            bool isOfQuest = TacSimTradeCall.OnWorks(_hud, TacSimWorksSection.CoopYard, new List<TacSimWorksOrder>())?.Case == TacSimTradeCallCase.Refit;
            // Both are as high as the one with more in it, and a deed that comes has its room already, so nothing moves under the mouse.
            float[] heights = Yard.Fits.Select(fit => Write(CardOf(fit.To), fit, wide, isOfQuest)).ToArray();
            float high = Mathf.Max(Least, heights.Max());
            for (int i = 0; i < Yard.Fits.Count; i++)
            {
                var card = CardOf(Yard.Fits[i].To);
                TacSimPanelColumn.Stand(card.Root, i * (wide + Gap), top, wide, high);
                card.Foot.Lay(Pad, high - Pad - card.FootHigh);
                card.Pen.End();
            }
        }

        private Card CardOf(string to)
        {
            if (_cards.TryGetValue(to, out var card)) return card;
            var root = TacSimLogPanel.Framed(_root, CardName + to, 5f, TacSimPalette.Raised(0.07f), TacSimPalette.Hairline);
            root.GetComponent<Image>().raycastTarget = false;
            var pen = new TacSimPagePen(root, _font);
            return _cards[to] = new Card { Root = root, Chrome = root.GetComponent<TacSimChrome>(), Tag = new TacSimKitTag(root, _font), Pen = pen, Foot = new TacSimKitFoot(root, ActName, _font, _hud.Works.Acts, pen) };
        }

        /// <summary>What the second press does stands over the button. It has its room before it comes.</summary>
        private float RoomForTheDeed(TacSimAct act, float room)
        {
            if (act == null || !act.IsOn || _hud.Works.Acts.IsArmed(act)) return 0f;
            float high = _measure.Show($"Press again to send: {act.Names}", TacSimKitLine.Tone.Deed, room);
            _measure.Show(null, TacSimKitLine.Tone.Deed, 0f);
            return high + TacSimKitFoot.OverButtons;
        }

        /// <returns>The height that the card needs.</returns>
        private float Write(Card card, TacSimCoopFit fit, float width, bool isOfQuest)
        {
            var pen = card.Pen;
            float room = width - 2f * Pad, y = 14f;
            pen.Begin();
            card.Chrome.Wear(new TacSimSkin(TacSimPalette.Raised(0.07f), fit.IsFittedNow ? TacSimPalette.Cyan : TacSimPalette.Hairline));
            float tag = card.Tag.Show(fit.IsFittedNow ? NowWords : null, TacSimKitTone.Live);
            if (tag > 0f) card.Tag.Stand(width - Pad - tag, 16f);
            y += pen.Text(fit.Name, Pad, y, room - (tag > 0f ? tag + 8f : 0f), 20, TacSimFace.Title, line: 26f) + 4f;
            if (fit.IsFittedNow) pen.Says.Add(NowWords);
            y += pen.Text(fit.About, Pad, y, room, ink: TacSimPalette.TextSecondary) + 12f;
            foreach (var (name, value) in new[] { ("Hold", fit.Hold), ("Vehicle bay", fit.Bay) })
            {
                pen.Text(name, Pad, y, room, ink: TacSimPalette.TextMuted, says: false);
                pen.Text(value, Pad, y, room, face: TacSimFace.Strong, rightEnd: width - Pad, joins: name);
                y += ValueLine;
            }
            card.Foot.Begin();
            var act = fit.Refit;
            if (act != null)
            {
                // The client sends nothing beside a run of several acts.
                if (act.IsOn && _hud.Trade?.IsRunOut == true) (act.Command, act.Reason) = (null, TacSimWorksOrdersView.RunIsOut);
                // Where the quest wants this fit, the band over the page has no button, so this is the one in amber. It is never one that is off.
                act.IsOfQuest = isOfQuest && fit.To == "prospector";
                if (act.IsOfQuest && act.IsOn) act.Kind = TacSimKitKind.Quest;
                (act.Reads, act.After) = (() => Hulls, _hulls.Refresh);
                card.Foot.Button(act);
                if (!act.IsOn) card.Foot.Button(_hud.WalkTo(TacSimCoopYard.OfficeEntry, TacSimCoopYard.OfficeName));
                card.Foot.Why(_hud.Works.State.Refusals.Of(act.Id), TacSimKitLine.Tone.Refused);
            }
            card.FootHigh = card.Foot.High(room);
            return y + UnderLine + card.FootHigh + RoomForTheDeed(act, room) + Pad;
        }
    }
}
