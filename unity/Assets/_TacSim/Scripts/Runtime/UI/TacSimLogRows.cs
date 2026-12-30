using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What stands at the top of the lines: older ones can be had, are on their way, did not come, or there are none.</summary>
    internal enum TacSimOlderLines { More, Loading, NoAnswer, None }

    /// <summary>One line of the log, or a piece of a long one, as it is drawn. It remembers its height.</summary>
    internal sealed class TacSimLogRow
    {
        /// <param name="words">Marked up.</param>
        /// <param name="time">What stands in the column beside it. A further piece has none.</param>
        /// <param name="goesOn">It is a further piece of the line above, and stands right under it.</param>
        internal TacSimLogRow(string words, string time, bool isCommand = false, bool goesOn = false)
        {
            Words = words;
            Time = time;
            IsCommand = isCommand;
            GoesOn = goesOn;
        }

        internal readonly string Words;
        internal readonly string Time;
        internal readonly bool IsCommand;
        internal readonly bool GoesOn;
        /// <summary>The ways out, as buttons under the words. Only the row of the room where the player is has them.</summary>
        internal IReadOnlyList<MushExitRef> Exits;

        internal float WordsHeight;
        internal float Height;
        internal int MeasuredFor = -1;
    }

    /// <summary>
    /// Draws the lines of the log as rows with their time beside them. Only the rows in sight are objects, and they are used again
    /// while the player scrolls, so that a new line measures and draws itself and no other. The rows hang from the lower end of the pane.
    /// </summary>
    internal sealed class TacSimLogRows
    {
        /// <summary>How high these words are on lines of this width, in units.</summary>
        internal delegate float Measure(string words, TacSimFace face, int size, float width);

        internal const float LineHeight = 21f, Between = 10f, Margin = 12f;
        internal const float TimeLeft = 15f, TimeWidth = 40f, WordsLeft = TimeLeft + TimeWidth + 10f, WordsWidth = TacSimFrameLayout.ColumnWidth - WordsLeft - 15f;
        /// <summary>The words fade out over this much at the top of the pane.</summary>
        internal const float Fade = 22f;
        /// <summary>A pane that nobody has laid out has no height, as in CI. It shows this many of the last rows.</summary>
        internal const int WithoutAPane = 60;
        private const int WordsSize = 14, CommandSize = 13, TimeSize = 12;
        private const float ChipHeight = 26f, ChipGap = 6f, ChipPad = 11f, AboveExits = 8f;

        private sealed class Line
        {
            public RectTransform Box;
            public Text Time;
            public Text Words;
            public bool? IsCommand;
        }

        private sealed class Chip
        {
            public TacSimLogButton Button;
            public Text Way;
            public MushExitRef Exit;
        }

        private readonly RectTransform _view;
        private readonly RectTransform _content;
        private readonly Font _font;
        private readonly Measure _measure;
        private readonly Text _ruler;
        private readonly Text _codeRuler;
        private readonly TacSimLogButton _older;
        private readonly RectTransform _exits;
        private readonly Text _exitsLabel;
        private readonly List<Chip> _chips = new List<Chip>();
        private TacSimLogRow _exitsOf;

        private readonly List<TacSimLogRow> _rows = new List<TacSimLogRow>();
        /// <summary>From the upper edge of the first row down to that of each.</summary>
        private readonly List<float> _tops = new List<float>();
        private readonly Dictionary<TacSimLogRow, Line> _drawn = new Dictionary<TacSimLogRow, Line>();
        private readonly Stack<Line> _free = new Stack<Line>();
        private readonly HashSet<TacSimLogRow> _stay = new HashSet<TacSimLogRow>();
        private readonly List<TacSimLogRow> _gone = new List<TacSimLogRow>();
        private float _rowsHeight;
        private int _measuredFor;
        private float _scale;
        private float _viewHeight = -1f;
        private bool _withTimes = true;
        private bool _exitsOn = true;

        /// <param name="scroll">What <see cref="AddPane"/> made.</param>
        /// <param name="measure">For the tests.</param>
        internal TacSimLogRows(ScrollRect scroll, Font font, Measure measure = null)
        {
            _view = scroll.viewport;
            _content = scroll.content;
            _font = font;
            _measure = measure ?? Asked;
            _ruler = NewWords(false, "Ruler");
            _codeRuler = NewWords(true, "CodeRuler");

            _older = new TacSimLogButton(_content, "LogOlder", font, string.Empty, 13, FontStyle.Normal, TacSimLogButton.Look.Chip, 13f);
            _older.Button.onClick.AddListener(() => OnOlderPressed?.Invoke());
            _exits = TacSimBarParts.Box(_content, "LogExits");
            _exitsLabel = TacSimBarParts.Word(_exits, font, "EXITS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            TacSimFonts.Wear(_exitsLabel, TacSimFace.Label);
            _exits.gameObject.SetActive(false);
            ShowOlder(TacSimOlderLines.None);
            scroll.onValueChanged.AddListener(_ => Draw());
        }

        internal event Action OnOlderPressed;
        internal event Action<MushExitRef> OnExitPressed;

        internal IReadOnlyList<TacSimLogRow> Rows => _rows;
        internal RectTransform View => _view;
        /// <summary>The height of all rows with what is above and below them.</summary>
        internal float Height => Head + _rowsHeight + Margin;
        /// <summary>The height of the rows alone, for how much a new one takes.</summary>
        internal float RowsHeight => _rowsHeight;
        internal TacSimOlderLines Older { get; private set; } = TacSimOlderLines.None;
        internal IEnumerable<Text> WordsInSight => _drawn.Values.Select(line => line.Words);
        internal int Objects => _drawn.Count + _free.Count;

        private float Head => Margin + (Older == TacSimOlderLines.None ? 0f : ChipHeight + Between);

        /// <summary>Makes a panel into a pane whose content hangs from its lower end, so that a line which leaves at the top moves nothing.</summary>
        internal static ScrollRect AddPane(GameObject viewport)
        {
            viewport.AddComponent<RectMask2D>();
            var scroll = TacSimScroll.AddTo(viewport);
            var content = TacSimBarParts.Box(viewport.transform, "Lines");
            content.anchorMin = Vector2.zero;
            content.anchorMax = new Vector2(1f, 0f);
            content.pivot = new Vector2(0.5f, 0f);
            content.offsetMin = content.offsetMax = Vector2.zero;
            scroll.viewport = (RectTransform)viewport.transform;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = TacSimEconomyPanels.ScrollSpeed;
            return scroll;
        }

        // ---- What it shows ------------------------------------------------------------------------------------

        internal void Set(IEnumerable<TacSimLogRow> rows)
        {
            _rows.Clear();
            _rows.AddRange(rows);
            Stack();
        }

        internal void Add(TacSimLogRow row)
        {
            Size(row);
            float above = row.GoesOn || _rows.Count == 0 ? 0f : Between;
            _rows.Add(row);
            _tops.Add(_rowsHeight + above);
            _rowsHeight += above + row.Height;
            Resize();
        }

        internal void DropFirst(int count)
        {
            if (count <= 0) return;
            _rows.RemoveRange(0, Math.Min(count, _rows.Count));
            Stack();
        }

        /// <summary>Puts other rows in the place of these.</summary>
        internal void Replace(int at, int count, IEnumerable<TacSimLogRow> rows)
        {
            _rows.RemoveRange(at, count);
            _rows.InsertRange(at, rows);
            Stack();
        }

        /// <summary>Without the times the words have their room too.</summary>
        internal bool WithTimes
        {
            get => _withTimes;
            set
            {
                if (_withTimes == value) return;
                _withTimes = value;
                MeasureAgain();
            }
        }

        internal void ShowOlder(TacSimOlderLines state)
        {
            Older = state;
            _older.Root.gameObject.SetActive(state != TacSimOlderLines.None);
            _older.Say(state == TacSimOlderLines.Loading ? "Loading..." : state == TacSimOlderLines.NoAnswer ? "No answer. Try again" : "Older lines");
            Paint();
            Resize();
        }

        /// <summary>Whether a press on an exit or on the older lines can go out now.</summary>
        internal bool CanAsk
        {
            get => _exitsOn;
            set
            {
                if (_exitsOn == value) return;
                _exitsOn = value;
                Paint();
            }
        }

        private void Paint()
        {
            _older.Off = !_exitsOn || Older == TacSimOlderLines.Loading;
            foreach (var chip in _chips)
            {
                chip.Button.Off = !_exitsOn;
                chip.Way.color = _exitsOn ? TacSimPalette.TextMuted : TacSimPalette.TextOff;
            }
        }

        /// <summary>How far down from the upper end of the content this row begins.</summary>
        internal float TopOf(int row) => Head + _tops[row];

        // ---- Each frame ---------------------------------------------------------------------------------------

        /// <summary>
        /// Follows the height of the pane and the scale of the screen. The engine tells the size of letters in pixels, so the lines can break
        /// at other words at another scale. While the HUD is off the screen it tells them for no scale at all.
        /// </summary>
        /// <returns>Whether the heights are others now.</returns>
        internal bool Follow()
        {
            float scale = _ruler.pixelsPerUnit;
            if (scale != _scale)
            {
                bool first = _scale == 0f;
                _scale = scale;
                if (!first || _rows.Count > 0)
                {
                    MeasureAgain();
                    return true;
                }
            }
            if (_view.rect.height == _viewHeight) return false;
            Draw();
            return true;
        }

        // ---- Heights ------------------------------------------------------------------------------------------

        private void MeasureAgain()
        {
            _measuredFor++;
            Stack();
        }

        private void Size(TacSimLogRow row)
        {
            if (row.MeasuredFor == _measuredFor) return;
            row.MeasuredFor = _measuredFor;
            var face = row.IsCommand ? TacSimFace.Code : TacSimFace.Body;
            int size = row.IsCommand ? CommandSize : WordsSize;
            row.WordsHeight = Mathf.Max(LineHeight, _measure(row.Words, face, size, RoomForWords));
            row.Height = row.WordsHeight + (row.Exits != null && row.Exits.Count > 0 ? AboveExits + LayOutExits(row) : 0f);
        }

        private float RoomForWords => _withTimes ? WordsWidth : WordsWidth + WordsLeft - TimeLeft;

        private void Stack()
        {
            _tops.Clear();
            float down = 0f;
            foreach (var row in _rows)
            {
                Size(row);
                if (!row.GoesOn && _tops.Count > 0) down += Between;
                _tops.Add(down);
                down += row.Height;
            }
            _rowsHeight = down;
            Resize();
        }

        private void Resize()
        {
            _content.sizeDelta = new Vector2(_content.sizeDelta.x, Height);
            Draw();
        }

        private static readonly Regex Mark = new Regex("<[^<>]*>", RegexOptions.Compiled);

        /// <summary>Asks the engine. Without one each letter is 8 wide, as in the other texts of the tests.</summary>
        private float Asked(string words, TacSimFace face, int size, float width)
        {
            var ruler = face == TacSimFace.Code ? _codeRuler : _ruler;
            float high = ruler.cachedTextGeneratorForLayout.GetPreferredHeight(words, ruler.GetGenerationSettings(new Vector2(width, 0f))) / ruler.pixelsPerUnit;
            if (high > 1f)
            {
                // Under the last line is no air. A mark for larger letters makes a line higher.
                float letters = size * LetterLine;
                return Mathf.Max(LineHeight * (1 + Mathf.RoundToInt((high - letters) / LineHeight)), Mathf.Ceil(high + LineHeight - letters));
            }
            int most = Mathf.Max(1, Mathf.FloorToInt(width / 8f));
            return LineHeight * Mark.Replace(words, string.Empty).Split('\n').Sum(line => Math.Max(1, (line.Length + most - 1) / most));
        }

        /// <summary>How high a line of the font is, in parts of its size.</summary>
        private static float LetterLine => TacSimFonts.Of(TacSimFace.Body) != null ? TacSimFonts.PlexLine : TacSimFonts.BuiltInLine;

        // ---- Objects ------------------------------------------------------------------------------------------

        /// <summary>Gives each row in sight its object, and takes those of the others back.</summary>
        internal void Draw()
        {
            _viewHeight = _view.rect.height;
            int from, to;
            if (_viewHeight < 1f)
            {
                to = _rows.Count;
                from = Math.Max(0, to - WithoutAPane);
            }
            else
            {
                float foot = Height + _content.anchoredPosition.y, top = foot - _viewHeight;
                from = FirstBelow(top);
                to = from;
                while (to < _rows.Count && TopOf(to) < foot) to++;
            }

            _gone.Clear();
            _stay.Clear();
            for (int i = from; i < to; i++) _stay.Add(_rows[i]);
            foreach (var row in _drawn.Keys)
                if (!_stay.Contains(row)) _gone.Add(row);
            foreach (var row in _gone)
            {
                var line = _drawn[row];
                line.Box.gameObject.SetActive(false);
                _free.Push(line);
                _drawn.Remove(row);
            }
            bool exits = false;
            for (int i = from; i < to; i++)
            {
                var row = _rows[i];
                if (!_drawn.TryGetValue(row, out var line))
                {
                    line = _free.Count > 0 ? _free.Pop() : NewLine();
                    _drawn.Add(row, line);
                    line.Box.gameObject.SetActive(true);
                    Write(line, row);
                }
                LayOut(line, row, TopOf(i));
                if (row != _exitsOf || row.Exits == null) continue;
                exits = true;
                TacSimKitWords.Stand(_exits, WordsAt, TopOf(i) + row.WordsHeight + AboveExits, RoomForWords, row.Height - row.WordsHeight - AboveExits);
            }
            if (_exits.gameObject.activeSelf != exits) _exits.gameObject.SetActive(exits);

            if (Older == TacSimOlderLines.None) return;
            float wide = _older.WordWidth + 2f * ChipPad;
            TacSimKitWords.Stand(_older.Root, Mathf.Round((TacSimFrameLayout.ColumnWidth - wide) * 0.5f), Margin, wide, ChipHeight);
        }

        /// <summary>The first row whose lower edge is below this place.</summary>
        private int FirstBelow(float place)
        {
            int low = 0, high = _rows.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (TopOf(middle) + _rows[middle].Height <= place) low = middle + 1;
                else high = middle;
            }
            return low;
        }

        private float WordsAt => _withTimes ? WordsLeft : TimeLeft;

        private void Write(Line line, TacSimLogRow row)
        {
            if (line.IsCommand != row.IsCommand)
            {
                line.IsCommand = row.IsCommand;
                Wear(line.Words, row.IsCommand);
            }
            line.Words.text = row.Words;
            line.Time.text = row.Time;
        }

        private void LayOut(Line line, TacSimLogRow row, float top)
        {
            TacSimKitWords.Stand(line.Box, 0f, top, TacSimFrameLayout.ColumnWidth, row.WordsHeight);
            bool timed = _withTimes && row.Time.Length > 0;
            if (line.Time.gameObject.activeSelf != timed) line.Time.gameObject.SetActive(timed);
            TacSimKitWords.Stand(line.Time.rectTransform, TimeLeft, 0f, TimeWidth, LineHeight);
            // The board puts half of the air of a line above it, and the engine all of it below.
            float air = (LineHeight - line.Words.fontSize * LetterLine) * 0.5f;
            TacSimKitWords.Stand(line.Words.rectTransform, WordsAt, air, RoomForWords, row.WordsHeight - air);
        }

        private Line NewLine()
        {
            var line = new Line { Box = TacSimBarParts.Box(_content, "LogRow") };
            line.Time = TacSimBarParts.Word(line.Box, _font, string.Empty, TimeSize, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            TacSimFonts.Wear(line.Time, TacSimFace.Code);
            line.Words = NewWords(false, "Words", line.Box);
            line.IsCommand = false;
            return line;
        }

        private Text NewWords(bool isCommand, string name, Transform parent = null)
        {
            var text = TacSimBarParts.Word(parent != null ? parent : _content, _font, string.Empty, WordsSize, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.Text);
            text.name = name;
            text.supportRichText = true;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            Wear(text, isCommand);
            return text;
        }

        private static void Wear(Text text, bool isCommand)
        {
            text.fontSize = isCommand ? CommandSize : WordsSize;
            text.color = isCommand ? TacSimPalette.Cyan : TacSimPalette.Text;
            TacSimFonts.Wear(text, isCommand ? TacSimFace.Code : TacSimFace.Body);
            TacSimKitWords.OpenLines(text);
            text.lineSpacing = LineHeight / (text.fontSize * LetterLine);
        }

        // ---- The ways out -------------------------------------------------------------------------------------

        /// <summary>Puts a button for each exit under the room, as many side by side as fit.</summary>
        /// <returns>The height that they take.</returns>
        private float LayOutExits(TacSimLogRow row)
        {
            _exitsOf = row;
            while (_chips.Count < row.Exits.Count) _chips.Add(NewChip());
            TacSimKitWords.Stand(_exitsLabel.rectTransform, 0f, 0f, Mathf.Ceil(_exitsLabel.preferredWidth), ChipHeight);
            float x = Mathf.Ceil(_exitsLabel.preferredWidth) + ChipGap, y = 0f;
            for (int i = 0; i < _chips.Count; i++)
            {
                var chip = _chips[i];
                bool used = i < row.Exits.Count;
                chip.Button.Root.gameObject.SetActive(used);
                if (!used) continue;
                chip.Exit = row.Exits[i];
                var (name, way) = TacSimExitWords.Of(chip.Exit);
                chip.Way.text = way;
                float after = way.Length == 0 ? 0f : ChipGap + Mathf.Ceil(chip.Way.preferredWidth);
                chip.Button.Say(name, RoomForWords - 2f * ChipPad - after);
                float wide = chip.Button.WordWidth + 2f * ChipPad + after;
                if (x > 0f && x + wide > RoomForWords)
                {
                    x = 0f;
                    y += ChipHeight + ChipGap;
                }
                TacSimKitWords.Stand(chip.Button.Root, x, y, wide, ChipHeight);
                TacSimKitWords.Stand(chip.Button.Word.rectTransform, ChipPad, 0f, chip.Button.WordWidth, ChipHeight);
                TacSimKitWords.Stand(chip.Way.rectTransform, wide - ChipPad - after + ChipGap, 0f, Mathf.Max(0f, after - ChipGap), ChipHeight);
                x += wide + ChipGap;
            }
            Paint();
            return y + ChipHeight;
        }

        private Chip NewChip()
        {
            var chip = new Chip { Button = new TacSimLogButton(_exits, "LogExit", _font, string.Empty, 13, FontStyle.Normal, TacSimLogButton.Look.Chip, 13f, TextAnchor.MiddleLeft) };
            chip.Way = TacSimBarParts.Word(chip.Button.Root, _font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            chip.Button.Button.onClick.AddListener(() => OnExitPressed?.Invoke(chip.Exit));
            return chip;
        }
    }
}
