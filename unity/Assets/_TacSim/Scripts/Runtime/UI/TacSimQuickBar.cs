using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What an act of the quick bar says beside its word. The quest is not one of these: the next step can be ready, or short of something.</summary>
    internal enum TacSimQuickTone { Plain, Ready, Warn, Recover }

    /// <summary>One of the acts on the keys 1 to 9.</summary>
    internal sealed class TacSimQuickSlot
    {
        public string Word;
        public Action Press;
        /// <summary>The order that it gives, or null when it only turns the view or opens a window by itself.</summary>
        public string Command;
        public TacSimQuickTone Tone;
        /// <summary>The next step of the quest, or one that it asks for here.</summary>
        public bool IsQuest;
        /// <summary>It opens the board of the Exchange, where a counter can have several shops.</summary>
        public bool IsBoard;
        /// <summary>The order of a rig that it gives, if it gives one. The button says what the rig does while it is at work.</summary>
        public string RigOrder;
        /// <summary>Why it cannot be pressed now, in a few words such as `Hull wrecked`, or null. The bar says it once, in a line with its name.</summary>
        public string WhyOff;

        public bool LeadsAshore => Command == "+ship/leave";
        public bool IsShort => Tone == TacSimQuickTone.Warn || Tone == TacSimQuickTone.Recover;
        /// <summary>The mark in letters, for the strip at the helm, which has no place for the diamond or the red cap.</summary>
        public string Mark => IsShort ? "[!] " : IsQuest ? "[Q] " : string.Empty;
        /// <summary>Whether it is more than one of the acts that are always there.</summary>
        public bool StandsOut => IsQuest || Tone != TacSimQuickTone.Plain;

        /// <summary>It does nothing without a connection. A window opens without one, and so does the seat at the helm. A walk sends the exits.</summary>
        public bool NeedsConnection => Command != null && Command != "seat:helm" &&
            (!Command.StartsWith("ui:", StringComparison.Ordinal) || Command.StartsWith("ui:walk_to", StringComparison.Ordinal) || Command == "ui:goto_engineering");
    }

    /// <summary>
    /// The acts of the room or the deck while the player walks (boards Main and Frame-place): one panel in the middle between the
    /// log and the tracker, as wide as its words, in two rows at most. A quest has an amber diamond behind its word. One that says
    /// that something is missing is red, and one that is ready is green. At the quiet helm it begins beside the log and ends with
    /// `Ops`, and in an encounter the older strip stands there.
    /// </summary>
    internal sealed class TacSimQuickBar
    {
        /// <summary>In the middle while the player walks. At the helm it begins beside the log, under its panel: no name is cut there, and it takes the rows that it needs.</summary>
        internal enum Place { Middle, Left }

        /// <summary>`TacSimWindowRoom` knows it by this name.</summary>
        internal const string Name = "QuickActionBar";
        internal const float EntryHeight = 36f;
        private const float Pad = 4f, Gap = 2f, Side = 7f, Inside = 6f, Diamond = 7f;
        private const float WhyHeight = 20f;
        /// <summary>The last entry, which opens the list with the rest: its name in the scene, the air and the line before it, and its chevron.</summary>
        internal const string LastName = "Quick_Last", LastLineName = "QuickLastLine";
        private const float LastAir = 6f, LastLine = 1f, Chevron = 12f;
        private const int Rows = 2;
        /// <summary>Beside a side panel the bar has less width, so it may be a row higher there.</summary>
        private const int RowsBesidePanel = 3;
        /// <summary>How wide a word may be. The next one down is taken until all acts have room in two rows.</summary>
        private static readonly float[] Widest = { 280f, 240f, 200f, 170f, 145f, 120f, 95f };

        private sealed class Entry
        {
            public TacSimQuickSlot Slot;
            public Button Button;
            public Text Word;
            public TacSimKitCap Cap;
            public RectTransform Mark;
            /// <summary>Of the last one alone.</summary>
            public Image Opens;
            public float Width;
            /// <summary>What the word was when it was laid out. The rigs write on their buttons.</summary>
            public string Says;
        }

        private readonly Font _font;
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly Text _why;
        private float _screenWidth;
        private float _side = TacSimFrameLayout.TrackerWidth;
        private float _height;
        private Entry _last;
        private RectTransform _lastLine;
        private float _keysFrom = float.MinValue;
        private string _whyAll = string.Empty;

        internal TacSimQuickBar(Transform hudRoot, Font font)
        {
            _font = font;
            Root = TacSimBarParts.Box(hudRoot, Name);
            TacSimUiTheme.ApplyPanelChrome(Root.gameObject.AddComponent<Image>(), TacSimBarParts.Panel);
            _why = TacSimBarParts.Word(Root, font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleCenter, TacSimPalette.TextOverWorld);
            Root.gameObject.SetActive(false);
        }

        internal RectTransform Root { get; }
        internal int Count => _entries.Count;
        /// <summary>How far up from the lower edge of the screen it reaches.</summary>
        internal float Top => TacSimFrameLayout.BottomMargin + _height;
        /// <summary>Why the acts are off that send something, in a line over them.</summary>
        internal string Why => _why.text;

        /// <summary>The right end of the last entry, from the left edge of the bar. Its list stands over that.</summary>
        internal float LastEnd => _last == null ? 0f : ((RectTransform)_last.Button.transform).offsetMax.x;

        private Place _mode;
        internal Place Mode
        {
            get => _mode;
            set
            {
                if (_mode == value) return;
                _mode = value;
                _why.alignment = value == Place.Left ? TextAnchor.UpperLeft : TextAnchor.MiddleCenter;
                _why.horizontalOverflow = value == Place.Left ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
                LayOut(_screenWidth);
            }
        }

        /// <summary>A window holds the keys, so none of the numbers does anything. The bar at the helm shows that.</summary>
        internal bool KeysAreTaken { get; set; }

        /// <summary>The numbers do nothing until then, since what they mean has just changed. A click works at once.</summary>
        internal void HoldKeys(float until) => _keysFrom = until;
        internal bool KeysRest => KeysAreTaken || Time.unscaledTime < _keysFrom;

        /// <summary>An act behind a line at the end that opens a list and has no number, such as `Ops`. It stays until <see cref="Clear"/>.</summary>
        internal Button AddLast(string word, Action press)
        {
            var slot = new TacSimQuickSlot { Word = word, Press = press };
            _last = new Entry { Slot = slot, Button = TacSimBarParts.Flat(Root, LastName, press) };
            _last.Word = TacSimBarParts.Word(_last.Button.transform, _font, word, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _last.Opens = TacSimPanelShapes.Put(_last.Button.transform, TacSimPanelShape.ChevronDown, Chevron, TacSimPalette.Text);
            if (_lastLine == null)
            {
                _lastLine = TacSimBarParts.Box(Root, LastLineName);
                var line = _lastLine.gameObject.AddComponent<Image>();
                line.color = TacSimPalette.Hairline;
                line.raycastTarget = false;
            }
            _entries.Add(_last);
            return _last.Button;
        }

        /// <summary>The list of the last entry is open.</summary>
        internal void ShowLastOpen(bool isOpen)
        {
            if (_last != null) _last.Opens.sprite = TacSimPanelShapes.Of(isOpen ? TacSimPanelShape.ChevronUp : TacSimPanelShape.ChevronDown);
        }

        /// <summary>Puts an act behind the others. <see cref="LayOut"/> gives it its place.</summary>
        internal Button Add(TacSimQuickSlot slot)
        {
            int number = _entries.Count + 1;
            var one = new Entry { Slot = slot, Button = TacSimBarParts.Flat(Root, $"Quick_{number}", slot.Press) };
            var ink = ColorOf(slot);
            // The word comes first, for what looks for a button by its label.
            one.Word = TacSimBarParts.Word(one.Button.transform, _font, slot.Word, 13, FontStyle.Normal, TextAnchor.MiddleLeft, ink);
            if (number <= 9) one.Cap = new TacSimKitCap(one.Button.transform, _font, number.ToString(), slot.IsShort ? ink : (Color?)null);
            if (slot.WhyOff != null) one.Button.interactable = false;
            if (slot.IsQuest)
            {
                one.Mark = TacSimBarParts.Box(one.Button.transform, "QuestMark");
                var mark = one.Mark.gameObject.AddComponent<Image>();
                mark.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
                mark.color = TacSimBarParts.Amber;
                mark.raycastTarget = false;
            }
            _entries.Add(one);
            return one.Button;
        }

        private static Color ColorOf(TacSimQuickSlot slot) =>
            slot.IsShort ? TacSimPalette.Red
            : slot.Tone == TacSimQuickTone.Ready && !slot.IsQuest ? TacSimPalette.Green
            : TacSimPalette.Text;

        /// <summary>The caller takes the buttons off the screen.</summary>
        internal void Clear()
        {
            _entries.Clear();
            _last = null;
            if (_lastLine != null) _lastLine.gameObject.SetActive(false);
            _height = 0f;
        }

        /// <summary>Says why the acts are off that send something, or with null that they are on.</summary>
        internal void ShowWhy(string why)
        {
            _whyAll = why ?? string.Empty;
            if (_why.text != WhyWords) LayOut(_screenWidth);
        }

        /// <summary>That nothing can be sent goes before what stops a single act: it stops that one as well.</summary>
        private string WhyWords => _whyAll.Length > 0 ? _whyAll : string.Join(" · ", _entries.FindAll(one => one.Slot.WhyOff != null).ConvertAll(one => $"{one.Slot.Word}: {one.Slot.WhyOff}"));

        /// <summary>In each frame: a rig writes on its button what it does, and the window can change its size.</summary>
        /// <param name="side">The width of what stands at the right edge.</param>
        internal void Follow(float screenWidth, float side = TacSimFrameLayout.TrackerWidth)
        {
            bool moved = _side != side;
            _side = side;
            if (moved || screenWidth >= 1f && screenWidth != _screenWidth || _entries.Exists(one => one.Word.text != one.Says)) LayOut(screenWidth);
            foreach (var one in _entries) Paint(one);
        }

        private void Paint(Entry one)
        {
            bool isOn = one.Button.interactable;
            one.Word.color = isOn ? ColorOf(one.Slot) : TacSimPalette.TextOff;
            // On foot a cap stays bright, as before.
            if (_mode == Place.Left) one.Cap?.Dim(!isOn || KeysRest);
        }

        /// <param name="screenWidth">In units of the canvas. Without a screen it is the smallest one.</param>
        internal void LayOut(float screenWidth)
        {
            _screenWidth = screenWidth >= 1f ? screenWidth : 1600f;
            _why.text = WhyWords;
            if (_mode == Place.Left)
            {
                LayOutLeft();
                return;
            }
            float middle = TacSimFrameLayout.MiddleOf(_screenWidth, _side);
            float room = 2f * (middle - TacSimFrameLayout.RightAreaLeft) - 2f * Pad;
            var rows = new List<List<Entry>>();
            foreach (float widest in Widest)
            {
                foreach (var one in _entries) Size(one, Mathf.Min(widest, room - 60f));
                Fill(rows, room);
                if (rows.Count <= (_side > TacSimFrameLayout.TrackerWidth ? RowsBesidePanel : Rows)) break;
            }

            bool says = _why.text.Length > 0;
            float width = says ? Mathf.Min(room, Mathf.Ceil(_why.preferredWidth) + 2f * Side) : 0f;
            foreach (var row in rows) width = Mathf.Max(width, WidthOf(row));
            float y = Pad;
            _why.gameObject.SetActive(says);
            if (says)
            {
                TacSimKitWords.Stand(_why.rectTransform, Pad, y, width, WhyHeight);
                y += WhyHeight + Gap;
            }
            foreach (var row in rows)
            {
                float x = Pad + Mathf.Floor((width - WidthOf(row)) / 2f);
                foreach (var one in row)
                {
                    TacSimKitWords.Stand((RectTransform)one.Button.transform, x, y, one.Width, EntryHeight);
                    x += one.Width + Gap;
                }
                y += EntryHeight + Gap;
            }
            _height = _entries.Count == 0 ? 0f : y - Gap + Pad;
            width += 2f * Pad;
            float left = Mathf.Floor(middle - width / 2f);
            TacSimBarParts.Place(Root, Vector2.zero, Vector2.zero, new Vector2(left, TacSimFrameLayout.BottomMargin), new Vector2(left + width, Top));
            Root.sizeDelta = new Vector2(width, _height);
        }

        private void LayOutLeft()
        {
            bool isBesidePanel = _side > TacSimFrameLayout.TrackerWidth;
            // The tracker ends far over it, so without a panel it may go on to the edge of the screen.
            float most = (isBesidePanel ? TacSimFrameLayout.RoomBeside(_screenWidth, _side) : _screenWidth - TacSimFrameLayout.SideMargin - TacSimFrameLayout.RightAreaLeft) - 2f * Pad;
            var rows = new List<List<Entry>>();
            foreach (var one in _entries) Size(one, most);
            Fill(rows, most);
            float width = 0f;
            foreach (var row in rows) width = Mathf.Max(width, WidthOf(row));
            bool says = _why.text.Length > 0;
            float y = Pad;
            _why.gameObject.SetActive(says);
            if (says)
            {
                width = Mathf.Min(most, Mathf.Max(width, Mathf.Ceil(_why.preferredWidth) + 2f * Side));
                float high = WhyHeight * TacSimKitWords.Lines(_why, _why.text, width - 2f * Side);
                TacSimKitWords.Stand(_why.rectTransform, Pad + Side, y, width - 2f * Side, high);
                y += high + Gap;
            }
            if (_lastLine != null) _lastLine.gameObject.SetActive(false);
            foreach (var row in rows)
            {
                float x = Pad;
                foreach (var one in row)
                {
                    if (one == _last && x > Pad)
                    {
                        _lastLine.gameObject.SetActive(true);
                        TacSimKitWords.Stand(_lastLine, x + LastAir, y, LastLine, EntryHeight);
                        x += LeadOf(one);
                    }
                    TacSimKitWords.Stand((RectTransform)one.Button.transform, x, y, one.Width, EntryHeight);
                    x += one.Width + Gap;
                }
                y += EntryHeight + Gap;
            }
            _height = _entries.Count == 0 ? 0f : y - Gap + Pad;
            width += 2f * Pad;
            TacSimBarParts.Place(Root, Vector2.zero, Vector2.zero, new Vector2(TacSimFrameLayout.RightAreaLeft, TacSimFrameLayout.BottomMargin), new Vector2(TacSimFrameLayout.RightAreaLeft + width, Top));
            Root.sizeDelta = new Vector2(width, _height);
        }

        /// <summary>What stands before it in its row: the line before the last one.</summary>
        private float LeadOf(Entry one) => one == _last ? 2f * LastAir + LastLine - Gap : 0f;

        private float WidthOf(List<Entry> row)
        {
            float width = -Gap;
            foreach (var one in row) width += one.Width + Gap + (one == row[0] ? 0f : LeadOf(one));
            return width;
        }

        private void Fill(List<List<Entry>> rows, float room)
        {
            rows.Clear();
            float left = 0f;
            foreach (var one in _entries)
            {
                float lead = rows.Count == 0 || left == room ? 0f : LeadOf(one);
                if (rows.Count == 0 || one.Width + lead > left)
                {
                    rows.Add(new List<Entry>());
                    (left, lead) = (room, 0f);
                }
                rows[rows.Count - 1].Add(one);
                left -= lead + one.Width + Gap;
            }
        }

        private static void Size(Entry one, float widest)
        {
            float Measure(string words)
            {
                one.Word.text = words;
                return Mathf.Ceil(one.Word.preferredWidth);
            }
            // What a rig does stands there as the rig wrote it: the button would take a cut word for its own.
            string says = one.Slot.RigOrder != null ? one.Word.text : TacSimKitWords.Cut(one.Slot.Word, widest, Measure);
            float word = Measure(says);
            one.Says = says;
            float x = Side;
            if (one.Cap != null)
            {
                TacSimKitWords.Stand(one.Cap.Root, x, (EntryHeight - TacSimKitCap.Size) / 2f, one.Cap.Width, TacSimKitCap.Size);
                x += one.Cap.Width + Inside;
            }
            TacSimKitWords.Stand(one.Word.rectTransform, x, 0f, word, EntryHeight);
            x += word;
            if (one.Mark != null)
            {
                x += Inside;
                TacSimKitWords.Stand(one.Mark, x, (EntryHeight - Diamond) / 2f, Diamond, Diamond);
                x += Diamond;
            }
            if (one.Opens != null)
            {
                x += Inside;
                TacSimKitWords.Stand(one.Opens.rectTransform, x, (EntryHeight - Chevron) / 2f, Chevron, Chevron);
                x += Chevron;
            }
            one.Width = x + Side;
        }
    }
}
