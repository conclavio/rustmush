using System;
using System.Collections.Generic;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A bar for each rig that does something, wherever the player is aboard its ship. It says what the rig does and how long that
    /// still takes, and moves by the clock of the game, without a word from the server. While a rig is at work, the buttons whose
    /// order the server would refuse are off, and say what the rig does instead.
    /// </summary>
    public sealed class TacSimRigProgress : MonoBehaviour
    {
        internal const string PanelName = "RigProgress";
        /// <summary>The bay of the largest carrier has this many places.</summary>
        internal const int MostRigs = 4;
        /// <summary>
        /// Where it stands: beside the chat, above what is at the bottom on each deck, at the helm and on the ground, and left of
        /// the card of the quarry. Three bars or more are lower, so that they stay below the list of what is in range.
        /// </summary>
        private const float Left = 452f, Right = 800f, Foot = 232f, Head = 306f, OverPanel = 8f;
        private const float RowHeight = 26f, Gap = 3f;

        private sealed class Row
        {
            public GameObject Root;
            public RectTransform Place;
            public RectTransform Fill;
            public Text Words;
            public Text Time;
            /// <summary>Which act it shows, and how far that is.</summary>
            public (int Slot, string Kind, long Started) Act;
            public float Done;
        }

        private sealed class Watched
        {
            public Button Button;
            public Text Label;
            /// <summary>What the button would send now, or empty when that is no order of a rig.</summary>
            public Func<string> Order;
            /// <summary>What it says of the rig while it is off, or null.</summary>
            public string Busy;
            public string Words;
            public bool IsOn;
        }

        private readonly List<Row> _rows = new List<Row>();
        private readonly List<Watched> _watched = new List<Watched>();
        /// <summary>What the buttons were last drawn from, and when they are drawn again for the time that is left.</summary>
        private int _changes = -1;
        private float _looksAgainAt;
        private RectTransform _root;
        private int _shown;
        private TacSimTradeAndShipState _trade;

        private TacSimRigBoard Rigs => _trade?.Rigs;
        private readonly PortFeedPane _fields = new PortFeedPane(TacSimSquadFeeds.OperationsFeed, "open_fields");
        private PortSectionView _fieldsRead;
        private double? Now => Rigs?.Clock.Now;

        /// <summary>The player has hidden the parts around the picture.</summary>
        public bool IsHidden { get; set; }
        /// <summary>The panel of the helm has a row for each rig that works.</summary>
        internal bool StepsBack { get; set; }

        private float _foot = Foot, _high;

        /// <summary>At the quiet helm it stands over the panel, which begins beside the log. Without one it is back in its place.</summary>
        /// <param name="top">How far up from the lower edge of the screen the panel reaches, or null.</param>
        internal void StandOver(float? top)
        {
            float foot = top is { } over ? over + OverPanel : Foot;
            if (_root == null || _foot == foot) return;
            bool isOther = _foot == Foot || foot == Foot;
            _foot = foot;
            if (isOther) Arrange(_shown, again: true);
            else Stand();
        }

        private bool IsOverPanel => _foot != Foot;

        private void Stand()
        {
            float left = IsOverPanel ? TacSimFrameLayout.RightAreaLeft : Left;
            _root.offsetMin = new Vector2(left, _foot);
            _root.offsetMax = new Vector2(left + Right - Left, _foot + _high);
        }

        public void BindTradeState(TacSimTradeAndShipState trade) => _trade = trade;

        public void BuildUi(Transform hud, Font font)
        {
            _root = Panel(hud, PanelName, Color.clear);
            _root.anchorMin = _root.anchorMax = Vector2.zero;
            _root.offsetMin = new Vector2(Left, Foot);
            _root.offsetMax = new Vector2(Right, Foot);
            for (int i = 0; i < MostRigs; i++)
            {
                var row = Panel(_root, "Rig", new Color(0.03f, 0.07f, 0.12f, 0.94f));
                row.anchorMin = Vector2.zero;
                row.anchorMax = new Vector2(1f, 0f);
                var fill = Panel(row, "Done", new Color(0.12f, 0.46f, 0.34f, 1f));
                fill.anchorMin = Vector2.zero;
                Text Say(TextAnchor side)
                {
                    var words = TacSimFonts.CreateText(row, "Text", font, string.Empty, 12, FontStyle.Bold, side, new Color(0.92f, 0.98f, 1f));
                    words.supportRichText = false;
                    words.raycastTarget = false;
                    words.rectTransform.anchorMin = Vector2.zero;
                    words.rectTransform.anchorMax = Vector2.one;
                    return words;
                }
                var left = Say(TextAnchor.MiddleLeft);
                left.rectTransform.offsetMin = new Vector2(8f, 0f);
                left.rectTransform.offsetMax = new Vector2(-84f, 0f);
                var right = Say(TextAnchor.MiddleRight);
                right.rectTransform.offsetMin = new Vector2(8f, 0f);
                right.rectTransform.offsetMax = new Vector2(-8f, 0f);
                row.gameObject.SetActive(false);
                _rows.Add(new Row { Root = row.gameObject, Place = row, Fill = fill, Words = left, Time = right });
            }
            _root.gameObject.SetActive(false);
        }

        private static RectTransform Panel(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            var place = go.GetComponent<RectTransform>();
            place.offsetMin = place.offsetMax = Vector2.zero;
            return place;
        }

        /// <summary>
        /// Reads whether a field is open at the site of the ship. Those with a ship there are told when one opens and when it
        /// settles. True when that is news.
        /// </summary>
        public bool FollowField(PortFeedStore feeds)
        {
            bool isOnPad = _trade != null && _trade.IsOnPad;
            _fields.Follow(isOnPad, feeds);
            var view = isOnPad ? _fields.View("open_fields") : null;
            if (Rigs == null || ReferenceEquals(view, _fieldsRead)) return false;
            _fieldsRead = view;
            return Rigs.ReadField(view?.Data, view?.Frame);
        }

        /// <summary>In each frame.</summary>
        public void Step()
        {
            int shown = 0;
            if (_trade != null && _trade.IsAboard && !IsHidden && !StepsBack)
                foreach (var rig in Rigs.Rigs)
                    // Without a start there is nothing to measure: an older server says only when the act ends.
                    if (rig.Doing?.StartedIc != null && rig.Doing.DueIc != null && shown < _rows.Count) Draw(_rows[shown++], rig);
            Arrange(shown);
            bool looks = Rigs != null && (Rigs.Changes != _changes || Time.unscaledTime >= _looksAgainAt);
            if (looks)
            {
                _changes = Rigs.Changes;
                _looksAgainAt = Time.unscaledTime + 0.25f;
                _watched.RemoveAll(one => one.Button == null);
            }
            bool works = Rigs?.Field != null;
            if (looks) foreach (var rig in Rigs.Rigs) works |= rig.AtWork;
            foreach (var one in _watched)
                if (looks && (works || one.Busy != null)) Show(one);
                else if (one.Busy != null) Keep(one);
        }

        private void Arrange(int shown, bool again = false)
        {
            if (shown == _shown && !again || _root == null) return;
            _shown = shown;
            // Over the panel of the helm nothing stands that they could reach.
            float height = IsOverPanel ? RowHeight : Mathf.Min(RowHeight, (Head - Foot + Gap) / Mathf.Max(1, shown) - Gap);
            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].Root.SetActive(i < shown);
                _rows[i].Place.offsetMin = new Vector2(0f, i * (height + Gap));
                _rows[i].Place.offsetMax = new Vector2(0f, i * (height + Gap) + height);
            }
            _high = Mathf.Max(0f, shown * (height + Gap) - Gap);
            Stand();
            _root.gameObject.SetActive(shown > 0);
        }

        private void Draw(Row row, TacSimRigBoard.Rig rig)
        {
            var doing = rig.Doing;
            var act = (rig.Slot, doing.Kind, doing.StartedIc.Value);
            float length = doing.DueIc.Value - doing.StartedIc.Value;
            float done = length > 0f ? Mathf.Clamp01((float)((Now ?? 0) - doing.StartedIc.Value) / length) : 1f;
            // Rig 2 can have had this bar before, and a new act begins anew. Within one act it never goes back.
            row.Done = row.Act == act ? Mathf.Max(row.Done, done) : done;
            row.Act = act;
            row.Fill.anchorMax = new Vector2(row.Done, 1f);
            Say(row.Words, $"Rig {rig.Slot}: {doing.Words}");
            Say(row.Time, doing.TimeLeft(Now));
        }

        private static void Say(Text text, string words)
        {
            // Unity lays a text out again each time that it is set.
            if (text.text != words) text.text = words;
        }

        // ---- The buttons ------------------------------------------------------------------------------------

        /// <summary>This button gives a rig an order. <paramref name="order"/> says which, or nothing while it does something else.</summary>
        public void Watch(Button button, Func<string> order)
        {
            var one = new Watched { Button = button, Label = button.GetComponentInChildren<Text>(true), Order = order, IsOn = button.interactable };
            _watched.Add(one);
            Show(one);
        }

        /// <summary>Whether a watched button can be pressed when no rig is in its way.</summary>
        public void SetOn(Button button, bool on)
        {
            var one = _watched.Find(it => it.Button == button);
            if (one != null) one.IsOn = on;
            button.interactable = on && one?.Busy == null;
        }

        private void Show(Watched one)
        {
            string order = one.Order();
            string busy = Rigs?.Refuses(order)?.OnButton ?? Rigs?.FieldRefuses(order)?.OnButton;
            if (busy == null && one.Busy == null) return;
            if (one.Busy == null) one.IsOn = one.Button.interactable;
            Keep(one);
            Say(one.Label, busy ?? one.Words);
            one.Busy = busy;
            one.Button.interactable = busy == null && one.IsOn;
        }

        /// <summary>The window can have written on the button since. That is what it says again later.</summary>
        private static void Keep(Watched one)
        {
            if (one.Label.text == one.Busy) return;
            one.Words = one.Label.text;
            if (one.Busy != null) one.Label.text = one.Busy;
        }

        /// <summary>Why the server would refuse this order now, or null.</summary>
        public string WhyNot(string order) => Rigs?.Refuses(order)?.Line ?? Rigs?.FieldRefuses(order)?.Line;

        /// <summary>What the player sees, a line for each bar.</summary>
        internal string Snapshot
        {
            get
            {
                var lines = new List<string>();
                foreach (var row in _rows)
                    if (row.Root.activeInHierarchy) lines.Add($"{row.Words.text} | {row.Time.text} | {row.Fill.anchorMax.x:0.00}");
                return string.Join("\n", lines);
            }
        }
    }
}
