using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What a cell says beside its words. The words or their sign say it too: a color alone tells nothing.</summary>
    internal enum TacSimKitInk
    {
        Plain,
        /// <summary>Less important, such as "no buyer here".</summary>
        Quiet,
        Gain, Loss,
        /// <summary>Only for the quest.</summary>
        Quest,
        /// <summary>A figure that is read after the others, such as how much is on offer.</summary>
        Second
    }

    /// <summary>A column of a table. One of them grows with the window. The last one holds the acts and has no cell.</summary>
    internal sealed class TacSimKitColumn
    {
        /// <summary>It is drawn in capitals.</summary>
        public string Head;
        /// <summary>The width that it has when nothing in it needs more. The one that grows can get less than that.</summary>
        public float Least;
        public bool IsRight, Grows;
        /// <summary>The air on both sides of its cells. Before the acts, or the part that stands before them, it is what the last column has at its left.</summary>
        public float Air = TacSimKitTable.Side;
    }

    internal sealed class TacSimKitCell
    {
        public string Words;
        /// <summary>A bold word before them, such as the kind of a job. They go on behind it, and from their second line on they begin at the left. Not with parts, a figure or a unit.</summary>
        public string Lead;
        /// <summary>Behind the figure, quieter, such as "cr a tonne".</summary>
        public string Unit;
        /// <summary>The unit is a word and no part of the figure, such as "tomorrow" behind an hour.</summary>
        public bool UnitIsWords;
        /// <summary>Words that never wrap, as a figure does not: their column gets wider, and another one gives.</summary>
        public bool IsWhole;
        /// <summary>A line under it, small and quiet. It wraps.</summary>
        public string Second;
        /// <summary>The line under it is a figure too, such as the fuel under a time: in the face of the figures, and it never wraps.</summary>
        public bool SecondIsFigure;
        /// <summary>A small quiet line over it, such as "about" over a sum.</summary>
        public string First;
        /// <summary>A third line, under the second, such as what the server expects of an order. It wraps, and is as light as a reason.</summary>
        public string Third;
        /// <summary>In another ink than the quiet one that the second line has, and than that of the third.</summary>
        public TacSimKitInk? SecondInk, ThirdInk;
        /// <summary>A state pill at the right end of the column, in place of words.</summary>
        public (string Words, TacSimKitTone Tone)? Tag;
        /// <summary>The pill stands where the words of the column begin, for one that has a column of its own before the words about it.</summary>
        public bool TagIsFirst;
        /// <summary>Air over the tag, where it stands under a line of words.</summary>
        public float OverTag;
        /// <summary>
        /// A figure is never cut and never wraps: its column gets wider, and the one that grows gives. Other words wrap. A sentence that stands
        /// there in place of figures is <see cref="TacSimKitInk.Quiet"/> and has smaller letters.
        /// </summary>
        public bool IsFigure, IsStrong;
        public TacSimKitInk Ink;
        /// <summary>Over how many columns it goes, this one included. Where the row has no act it can go over the last one too.</summary>
        public int Span = 1;
        /// <summary>In place of <see cref="Words"/>, one behind the other, or each on a line of its own. One with `Open` is a link.</summary>
        public IReadOnlyList<(string Words, Action Open)> Parts;
        public bool IsStacked;

        internal bool ReadsAs(TacSimKitCell other)
        {
            if (other == null || Words != other.Words || Lead != other.Lead || Unit != other.Unit || UnitIsWords != other.UnitIsWords || IsWhole != other.IsWhole || Second != other.Second || SecondIsFigure != other.SecondIsFigure || First != other.First || Third != other.Third || SecondInk != other.SecondInk || ThirdInk != other.ThirdInk || Tag != other.Tag || TagIsFirst != other.TagIsFirst || OverTag != other.OverTag || IsFigure != other.IsFigure || IsStrong != other.IsStrong ||
                Ink != other.Ink || Span != other.Span || IsStacked != other.IsStacked || (Parts?.Count ?? -1) != (other.Parts?.Count ?? -1)) return false;
            for (int i = 0; Parts != null && i < Parts.Count; i++)
                if (Parts[i].Words != other.Parts[i].Words || (Parts[i].Open == null) != (other.Parts[i].Open == null)) return false;
            return true;
        }

        internal TacSimKitCell Copy()
        {
            var copy = (TacSimKitCell)MemberwiseClone();
            copy.Parts = Parts?.ToArray();
            return copy;
        }
    }

    /// <summary>A row of a table, or the head of a group when it has a <see cref="Group"/>. All its words are plain text.</summary>
    internal sealed class TacSimKitTableRow
    {
        /// <summary>What the row is about. It keeps its place in the scene while its key stays, and has it for its name there.</summary>
        public string Key;
        /// <summary>
        /// The head of a group: its name, and what stands beside it. When the first of the <see cref="Cells"/> has parts, they stand in place of
        /// the name, so that it can be a link.
        /// </summary>
        public string Group, Aside;
        /// <summary>A disk or a ring before the name, or none.</summary>
        public bool? Dot;
        /// <summary>One of several of which one is always in force: picked or not. It stands in the first column, which needs 26 for it, and whose cell is null.</summary>
        public bool? Radio;
        /// <summary>One of several that can be picked beside each other. The box stands where the disk of <see cref="Radio"/> does, in a first column of 26 whose cell is null. The whole row is its target: give it <see cref="Open"/> while it can be picked.</summary>
        public TacSimTick? Tick;
        /// <summary>A diamond before the name. The words of the row say it too.</summary>
        public bool IsOfQuest;
        /// <summary>For a press anywhere on the row beside its links and its acts, or null.</summary>
        public Action Open;
        /// <summary>It is the one that the player has picked.</summary>
        public bool IsPicked;
        /// <summary>One for each column but the last. Null for nothing there, and under a cell that goes over more columns.</summary>
        public TacSimKitCell[] Cells;
        /// <summary>It wraps under the first cells, over so many columns, and is never cut.</summary>
        public string Second;
        public int SecondSpan = 1;
        /// <summary>
        /// Under the first line of the row, over its whole width and under the acts too: a cell for each line, such as what a recipe takes and where its
        /// product sells. The first line is then as high as an act, also in a row without one, and all of the row hangs from its upper edge.
        /// </summary>
        public TacSimKitCell[] Body;
        /// <summary>Which of the sets of columns it has: 0 for <see cref="TacSimKitTable.Columns"/>, and 1 or more for <see cref="TacSimKitTable.MoreColumns"/>.</summary>
        public int Set;
        /// <summary>
        /// Its words, its pill and its acts hang from its upper edge, and not in its middle: for a row whose words can have more lines than the others,
        /// such as an order.
        /// </summary>
        public bool FromTop;
        /// <summary>It is not in force yet, and has a fill of its own.</summary>
        public bool IsNew;
        /// <summary>It is at least so high, so that nothing under it moves when a control comes into it.</summary>
        public float LeastHeight;
        /// <summary>A row that is only this text, small and quiet over the whole width. It has nothing else.</summary>
        public string Says;
        /// <summary>What the part before the acts shows (<see cref="TacSimKitTable.MakePart"/>). It is compared with `Equals`.</summary>
        public object Part;
        /// <summary>
        /// The act at the largest amounts that the row can reach. In a table with a part these count for the width of the column, and not
        /// <see cref="Acts"/>, so that no button moves while the amount changes. Null: <see cref="Acts"/> do.
        /// </summary>
        public TacSimAct[] Widest;
        /// <summary>At the right edge.</summary>
        public TacSimAct[] Acts;
        /// <summary>
        /// A sentence behind what the second press does, only while an act of the row waits. It is no part of what the first press asked for,
        /// so another one does not drop the wait.
        /// </summary>
        public string Then;
        /// <summary>A sentence under the row, whole: a reason, or what the server refused.</summary>
        public string Under;
        /// <summary>The sentences under it begin where the words of this column do, and have all the width from there. Null: they end at the right edge, under the acts.</summary>
        public int? LineFrom;
        public bool IsRefused;

        /// <summary>Whether it looks the same. What a press calls does not count.</summary>
        internal bool ReadsAs(TacSimKitTableRow other)
        {
            if (other == null || Key != other.Key || Group != other.Group || Aside != other.Aside || Dot != other.Dot || Radio != other.Radio || Tick != other.Tick || Set != other.Set || FromTop != other.FromTop || IsNew != other.IsNew || LeastHeight != other.LeastHeight || Says != other.Says || LineFrom != other.LineFrom || IsOfQuest != other.IsOfQuest || IsPicked != other.IsPicked || (Open == null) != (other.Open == null) || Second != other.Second || SecondSpan != other.SecondSpan ||
                Then != other.Then || Under != other.Under || IsRefused != other.IsRefused || !Equals(Part, other.Part)) return false;
            return Same(Cells, other.Cells, (a, b) => a.ReadsAs(b)) && Same(Body, other.Body, (a, b) => a.ReadsAs(b)) && Same(Acts, other.Acts, (a, b) => a.ReadsAs(b)) && Same(Widest, other.Widest, (a, b) => a.ReadsAs(b));
        }

        private static bool Same<T>(T[] one, T[] other, Func<T, T, bool> same) where T : class
        {
            if ((one?.Length ?? 0) != (other?.Length ?? 0)) return false;
            for (int i = 0; one != null && i < one.Length; i++)
                if (one[i] == null ? other[i] != null : !same(one[i], other[i])) return false;
            return true;
        }

        /// <summary>Its parts hang from its upper edge.</summary>
        internal bool Hangs => FromTop || Body != null;

        /// <summary>As it is now. Its owner can change the row and draw it again.</summary>
        internal TacSimKitTableRow Copy()
        {
            var copy = (TacSimKitTableRow)MemberwiseClone();
            copy.Cells = Cells?.Select(cell => cell?.Copy()).ToArray();
            copy.Body = Body?.Select(cell => cell?.Copy()).ToArray();
            copy.Acts = Acts?.Select(act => act?.Copy()).ToArray();
            copy.Widest = Widest?.Select(act => act?.Copy()).ToArray();
            return copy;
        }
    }

    /// <summary>Something of its owner between the cells and the acts of a row, such as the amount with its two buttons.</summary>
    internal interface ITacSimKitPart
    {
        /// <summary>It hangs from its upper left corner. The table puts it in the middle of the row by its `sizeDelta`.</summary>
        RectTransform Root { get; }
        /// <summary>The same in every row and for everything that it shows. One in a column of its own (<see cref="TacSimKitTable.PartColumn"/>) can change the width of its <see cref="Root"/>.</summary>
        float Width { get; }
        /// <summary>With null it shows nothing, and keeps its place.</summary>
        void Show(object what);
    }

    /// <summary>
    /// A table: the head of its columns, which its list keeps in place, and rows under it in groups. A row that is as it was is only put in
    /// its place. Under a row stands what the second press of its act does, or why an act is off. A reason that no act can go for now is no
    /// part of a row: <see cref="TacSimKitList"/> says it once. That list is also the one that scrolls it and that holds the presses
    /// when rows move (<see cref="TacSimKitDesk.RowsMoved"/>).
    /// </summary>
    internal sealed class TacSimKitTable : ITacSimKitBody
    {
        internal const float HeadHeight = 28f, GroupHeight = 30f, Low = 30f, Tall = 44f, Side = 8f;
        /// <summary>Between two acts, and between the part and the first of them.</summary>
        internal const float Between = 6f;
        /// <summary>Before the part, beside the air of the column before it, so that a figure there does not touch its box.</summary>
        internal const float BeforePart = 12f;
        private const float NameLine = 17f, SmallLine = 16f, GroupLine = 18f, Air = 11f, UnderRow = 8f;
        /// <summary>Between a figure and its unit, as wide as a letter of the face.</summary>
        private const float UnitGap = 8f;
        /// <summary>Between a bold word and the words behind it.</summary>
        private const float LeadGap = 4f;
        /// <summary>A name that wraps still gets so much of a line.</summary>
        private const float LeastWords = 90f;
        /// <summary>The line under a figure widens the column up to this, and wraps beyond.</summary>
        private const float LongestSum = 140f;
        private const float DotSize = 9f, DotIndent = 6f, MarkGap = 7f;
        private const float RadioSize = 14f, RadioDisk = 7f, RadioColumn = 26f, TickAt = 6f, BehindPart = 8f;
        /// <summary>Over and under the words of a row that hang from its upper edge, and of one that is only a text.</summary>
        private const float TopAir = 8f, SaysTop = 7f;
        /// <summary>The mark of the quest. It has this size wherever it stands in the terminal: in a row, in the band and in the line of the ship.</summary>
        internal const float DiamondSize = 10f;

        // ---- What a row is drawn with ---------------------------------------------------------------------------

        private sealed class PartView
        {
            public RectTransform Box;
            public Text Text;
            public Button Button;
            public TacSimLogTouch Touch;
            public readonly List<Image> Lines = new List<Image>();
            public bool IsLink, IsOver;
            /// <summary>A link under the pointer stays light while its row is written anew.</summary>
            public Color LinkInk => IsOver ? TacSimPalette.CyanLight : TacSimPalette.Cyan;
        }

        private sealed class CellView
        {
            public Text First, Words, Unit, Second, Third;
            /// <summary>The bold word before the words, and what of them has no room on its line.</summary>
            public Text Lead, Tail;
            public TacSimKitTag Tag;
            public readonly List<PartView> Parts = new List<PartView>();
            public int PartsUsed;
        }

        private sealed class View
        {
            public string Key;
            public bool IsGroup;
            public TacSimKitTableRow Row;
            public RectTransform Root;
            public Image Fill, Rule, Dot, Diamond, Radio, RadioDisk;
            public TacSimKitTick Tick;
            public Button Open;
            public bool IsOver;
            public readonly List<CellView> Cells = new List<CellView>(), Body = new List<CellView>();
            public Text Group, Aside, Second;
            public ITacSimKitPart Part;
            public object PartShows;
            public readonly List<TacSimKitButton> Acts = new List<TacSimKitButton>();
            public int ActsUsed;
            public readonly List<TacSimKitLine> Lines = new List<TacSimKitLine>();
            public readonly List<string> Says = new List<string>();
            public float Top, Height;
            /// <summary>What the second press of its act does, and how far down in the row that ends. Null while none waits.</summary>
            public (string Says, float Foot)? Deed;

            /// <summary>What was written: the row, the states of its acts, and the scale and the reason of the desk then.</summary>
            public TacSimKitTableRow Written;
            public readonly List<(TacSimKitState State, string Line)> Stands = new List<(TacSimKitState State, string Line)>();
            public (float Scale, string WhyNot) At;
            /// <summary>What its cells and its acts need of each column, and the width of each act.</summary>
            public float[] Needs;
            public readonly List<float> Wide = new List<float>();
            /// <summary>The widths that it was laid out for. Null: not yet.</summary>
            public float[] LaidFor;
        }

        /// <summary>Columns with their widths. The rows of each set stand under each other.</summary>
        private sealed class ColumnSet
        {
            public IReadOnlyList<TacSimKitColumn> Columns = Array.Empty<TacSimKitColumn>();
            public float[] Widths = Array.Empty<float>();
            /// <summary>The part has its place before the acts, also in a row without one.</summary>
            public bool KeepsPart;
        }

        private readonly RectTransform _head, _into;
        private readonly CanvasGroup _fade;
        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly float _rowHeight, _actHeight;
        private readonly Image _headLine;
        private readonly List<Text> _captions = new List<Text>();
        private readonly List<View> _views = new List<View>();
        private readonly List<View> _shown = new List<View>();
        private readonly List<(string Key, float Top, float Height)> _standing = new List<(string Key, float Top, float Height)>();
        private readonly Dictionary<string, View> _byKey = new Dictionary<string, View>();
        private readonly List<View> _free = new List<View>();
        private ColumnSet[] _sets = { new ColumnSet() };
        private Func<Transform, ITacSimKitPart> _makePart;
        private ITacSimKitPart _spare;
        private float _partWidth;
        private int? _partColumn;

        /// <param name="head">Where the head of the columns stands. The table sets its size.</param>
        /// <param name="into">The rows start at its upper left corner. They set no size on it.</param>
        /// <param name="rowHeight"><see cref="Low"/> or <see cref="Tall"/>. A row with more words is higher.</param>
        internal TacSimKitTable(RectTransform head, RectTransform into, Font font, TacSimKitDesk desk, float rowHeight)
        {
            _head = head;
            _into = into;
            _font = font;
            _desk = desk;
            _rowHeight = rowHeight;
            _actHeight = rowHeight >= Tall ? TacSimKitButton.InRow : TacSimKitButton.InTable;
            _fade = into.gameObject.AddComponent<CanvasGroup>();
            _headLine = Box(head, "HeadLine", TacSimPalette.Raised(0.30f));
        }

        internal IReadOnlyList<TacSimKitColumn> Columns
        {
            get => _sets[0].Columns;
            set => Put(_sets[0], value);
        }

        /// <summary>More sets of columns with widths of their own, for rows that have other parts (<see cref="TacSimKitTableRow.Set"/>). The head is that of <see cref="Columns"/>.</summary>
        internal IReadOnlyList<TacSimKitColumn>[] MoreColumns
        {
            set
            {
                if (_sets.Length != value.Length + 1)
                {
                    int before = _sets.Length;
                    Array.Resize(ref _sets, value.Length + 1);
                    for (int i = before; i < _sets.Length; i++) _sets[i] = new ColumnSet();
                    Forget();
                }
                for (int i = 0; i < value.Length; i++) Put(_sets[i + 1], value[i]);
            }
        }

        private void Put(ColumnSet into, IReadOnlyList<TacSimKitColumn> columns)
        {
            var before = into.Columns;
            into.Columns = columns ?? Array.Empty<TacSimKitColumn>();
            // Another word in the head changes no row.
            bool same = before.Count == into.Columns.Count;
            for (int i = 0; same && i < before.Count; i++) same = before[i].IsRight == into.Columns[i].IsRight && before[i].Grows == into.Columns[i].Grows && before[i].Air == into.Columns[i].Air;
            if (!same) Forget();
        }

        /// <summary>How high the head is. Without a word in any column it is only the line over the rows.</summary>
        internal float HeadHigh => HasHead ? HeadHeight : 1f;
        private bool HasHead => Columns.Any(column => !string.IsNullOrEmpty(column.Head));

        private ColumnSet SetOf(View view) => _sets[view.IsGroup ? 0 : Mathf.Clamp(view.Row.Set, 0, _sets.Length - 1)];

        /// <summary>
        /// The part stands at the left end of this column, and the words of its cell behind it, such as a field for an hour in the column of the hours.
        /// Null: it stands before the acts.
        /// </summary>
        internal int? PartColumn
        {
            get => _partColumn;
            set
            {
                if (_partColumn == value) return;
                _partColumn = value;
                Forget();
            }
        }

        /// <summary>All rows are written anew at the next draw.</summary>
        private void Forget()
        {
            foreach (var set in _sets) set.Widths = Array.Empty<float>();
            foreach (var view in _views) view.Written = null;
        }

        /// <summary>Makes the part that stands before the acts. A table that has one gives its acts all that the part leaves of their column, so that both stand at the same place in every row.</summary>
        internal Func<Transform, ITacSimKitPart> MakePart
        {
            get => _makePart;
            set
            {
                _makePart = value;
                _spare = value?.Invoke(_into);
                _partWidth = _spare?.Width ?? 0f;
                if (_spare != null) TacSimKitWords.Switch(_spare.Root, false);
                Forget();
            }
        }

        // ---- The widths -----------------------------------------------------------------------------------------

        /// <summary>
        /// The width of each column. One gets its least width or what it needs, and the one that grows gets the rest. When the others leave
        /// less than that one needs, they give what they do not need themselves.
        /// </summary>
        /// <param name="needs">What the cells of each column need, with the air on both sides.</param>
        internal static float[] Widths(IReadOnlyList<TacSimKitColumn> columns, IReadOnlyList<float> needs, float width)
        {
            var widths = new float[columns.Count];
            if (widths.Length == 0) return widths;
            int grows = 0;
            for (int i = 0; i < widths.Length; i++) if (columns[i].Grows) grows = i;
            float others = 0f, spare = 0f;
            for (int i = 0; i < widths.Length; i++)
            {
                if (i == grows) continue;
                widths[i] = Mathf.Ceil(Mathf.Max(columns[i].Least, needs[i]));
                others += widths[i];
                spare += widths[i] - Mathf.Ceil(needs[i]);
            }
            float missing = Mathf.Ceil(needs[grows]) - (width - others);
            if (missing > 0f && spare > 0f)
            {
                float part = Mathf.Min(1f, missing / spare);
                others = 0f;
                for (int i = 0; i < widths.Length; i++)
                {
                    if (i == grows) continue;
                    float slack = widths[i] - Mathf.Ceil(needs[i]);
                    widths[i] -= Mathf.Min(slack, Mathf.Ceil(slack * part));
                    others += widths[i];
                }
            }
            widths[grows] = Mathf.Max(0f, width - others);
            return widths;
        }

        // ---- Drawing --------------------------------------------------------------------------------------------

        /// <summary>Draws all of it as it is now. Its list calls it again when the desk says that something changed.</summary>
        /// <param name="isOld">The rows may be out of date.</param>
        /// <returns>The height of the rows, without the head.</returns>
        internal float Draw(IReadOnlyList<TacSimKitTableRow> rows, float width, bool isOld)
        {
            Find(rows);
            SeeParts(rows);
            var needs = _sets.Select(set => new float[set.Columns.Count]).ToArray();
            WriteHead(needs[0]);
            string why = _desk.WhyNot;
            float scale = _captions.Count > 0 ? _captions[0].pixelsPerUnit : 1f;
            for (int i = 0; i < rows.Count; i++)
            {
                var view = _shown[i];
                var row = rows[i];
                view.Key = row.Key;
                view.Row = row;
                if (view.Written != null && view.At == (scale, why) && row.ReadsAs(view.Written) && ActsStandAsWritten(view)) Take(view);
                else
                {
                    Write(view, scale, why);
                    WrittenRows++;
                }
                if (view.IsGroup || row.Says != null) continue;
                var of = needs[Array.IndexOf(_sets, SetOf(view))];
                for (int at = 0; at < of.Length; at++) of[at] = Mathf.Max(of[at], view.Needs[at]);
            }

            for (int i = 0; i < _sets.Length; i++)
            {
                var widths = Widths(_sets[i].Columns, needs[i], width);
                // The same ones again, so that a row can see at a glance that it stands right.
                if (!widths.AsSpan().SequenceEqual(_sets[i].Widths)) _sets[i].Widths = widths;
            }
            LayHead(width);
            float y = 0f;
            _standing.Clear();
            for (int i = 0; i < _shown.Count; i++)
            {
                var view = _shown[i];
                bool isLast = i == _shown.Count - 1;
                if (view.LaidFor != SetOf(view).Widths)
                {
                    view.Height = view.IsGroup ? LayGroup(view, width) : view.Row.Says != null ? LaySays(view, width) : Lay(view, width);
                    view.LaidFor = SetOf(view).Widths;
                }
                view.Top = y;
                TacSimPanelColumn.Stand(view.Root, 0f, y, width, view.Height);
                TacSimPanelColumn.Stand(view.Rule.rectTransform, 0f, view.Height - 1f, width, 1f);
                TacSimKitWords.Switch(view.Rule, !isLast);
                TacSimKitWords.Switch(view.Root, true);
                if (view.Root.GetSiblingIndex() != i) view.Root.SetSiblingIndex(i);
                _standing.Add((view.Key, y, view.Height));
                y += view.Height;
            }
            float alpha = isOld ? TacSimKitRows.OldAlpha : 1f;
            if (_fade.alpha != alpha) _fade.alpha = alpha;
            return y;
        }

        /// <summary>
        /// Writes one row anew that changes nothing around it, such as one with another amount: neither a column nor the height of the row. All other
        /// rows stay as they are.
        /// </summary>
        /// <returns>False when the row is not shown, or needs another place now. Then all of it has to be drawn.</returns>
        internal bool DrawRow(TacSimKitTableRow row)
        {
            var view = _shown.Find(one => one.Key == row.Key && !one.IsGroup && row.Group == null);
            if (view?.Written == null || view.Row.Says != null || row.Says != null || row.Set != view.Row.Set || view.LaidFor != SetOf(view).Widths) return false;
            var (needs, high) = (view.Needs, view.Height);
            view.Row = row;
            Write(view, view.At.Scale, view.At.WhyNot);
            WrittenRows++;
            if (!view.Needs.AsSpan().SequenceEqual(needs)) return false;
            view.Height = Lay(view, view.Root.sizeDelta.x);
            if (view.Height != high) return false;
            view.LaidFor = SetOf(view).Widths;
            return true;
        }

        /// <summary>
        /// Where the part has its place. In a table with one set of columns it is before the acts of every row, so that no button moves when one comes.
        /// With more sets only those have it whose rows have a part.
        /// </summary>
        private void SeeParts(IReadOnlyList<TacSimKitTableRow> rows)
        {
            bool other = false;
            for (int i = 0; i < _sets.Length; i++)
            {
                int at = i;
                bool keeps = _makePart != null && _partColumn == null && (_sets.Length == 1 || rows.Any(row => row.Group == null && row.Set == at && row.Part != null));
                other |= _sets[i].KeepsPart != keeps;
                _sets[i].KeepsPart = keeps;
            }
            if (other) Forget();
        }

        /// <summary>How many rows were written since it was made. One that is as it was is only put in its place.</summary>
        internal int WrittenRows { get; private set; }

        /// <summary>Finds the view of each row by its key: whoever holds the mouse over a row still does when another one comes before it.</summary>
        private void Find(IReadOnlyList<TacSimKitTableRow> rows)
        {
            _byKey.Clear();
            _free.Clear();
            foreach (var view in _shown)
            {
                // Of two rows with the same key the first is found, and the other one is free.
                if (view.Key != null && !_byKey.ContainsKey(view.Key)) _byKey.Add(view.Key, view);
                else _free.Add(view);
            }
            _shown.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                View view = null;
                if (rows[i].Key != null && _byKey.TryGetValue(rows[i].Key, out view) && view.IsGroup == (rows[i].Group != null)) _byKey.Remove(rows[i].Key);
                else view = null;
                _shown.Add(view);
            }
            _free.AddRange(_byKey.Values);
            foreach (var view in _views)
                if (view.Row == null) _free.Add(view);
            for (int i = 0; i < rows.Count; i++)
            {
                if (_shown[i] != null) continue;
                bool isGroup = rows[i].Group != null;
                int at = _free.FindIndex(view => view.IsGroup == isGroup);
                if (at < 0) _shown[i] = Make(isGroup);
                else
                {
                    _shown[i] = _free[at];
                    _free.RemoveAt(at);
                }
            }
            foreach (var view in _free)
            {
                if (view.Row == null) continue;
                view.Key = null;
                view.Row = null;
                view.Written = null;
                view.IsOver = false;
                foreach (var act in view.Acts) act.Show(null);
                view.ActsUsed = 0;
                TacSimKitWords.Switch(view.Root, false);
            }
            _free.Clear();
        }

        private bool ActsStandAsWritten(View view)
        {
            for (int i = 0; i < view.ActsUsed; i++)
                if (view.Acts[i].StandingOf(view.Row.Acts[i]) != view.Stands[i]) return false;
            return true;
        }

        /// <summary>The words are the same, and what the buttons call is new.</summary>
        private static void Take(View view)
        {
            for (int i = 0; i < view.ActsUsed; i++) view.Acts[i].Take(view.Row.Acts[i]);
        }

        private View Make(bool isGroup)
        {
            var view = new View { IsGroup = isGroup, Root = TacSimBarParts.Box(_into, "TableRow") };
            view.Root.pivot = Vector2.up;
            view.Fill = Box(view.Root, "Fill", isGroup ? TacSimPalette.Raised(0.07f) : TacSimPalette.QuestFill);
            view.Rule = Box(view.Root, "Rule", TacSimPalette.Raised(0.14f));
            _views.Add(view);
            return view;
        }

        private static Image Box(Transform parent, string name, Color color)
        {
            var image = TacSimBarParts.Box(parent, name).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        // The face is fixed: a name in capitals is still a name, and no caption.
        private Text Word(Transform on, int size, TacSimFace face, Color color)
        {
            var text = TacSimBarParts.Word(on, _font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, TextAnchor.UpperLeft, color);
            TacSimFonts.Wear(text, face);
            TacSimKitWords.OpenLines(text);
            return text;
        }

        private static Color ColorOf(TacSimKitInk ink)
        {
            switch (ink)
            {
                case TacSimKitInk.Quiet: return TacSimPalette.TextMuted;
                case TacSimKitInk.Gain: return TacSimPalette.Green;
                case TacSimKitInk.Loss: return TacSimPalette.Red;
                case TacSimKitInk.Quest: return TacSimPalette.Amber;
                case TacSimKitInk.Second: return TacSimPalette.TextSecondary;
                default: return TacSimPalette.Text;
            }
        }

        private static float WidthOf(Text text) => Mathf.Ceil(text.preferredWidth);

        /// <summary>Writes the words, or takes the text away when there are none. It is made at its first words.</summary>
        private bool Say(ref Text text, Transform on, string words, int size, TacSimFace face, Color color)
        {
            bool any = !string.IsNullOrEmpty(words);
            if (text != null) TacSimKitWords.Switch(text, any);
            if (!any) return false;
            if (text == null) text = Word(on, size, face, color);
            else if (text.fontSize != size || text is TacSimText ours && ours.Face != face)
            {
                text.fontSize = size;
                if (!TacSimFonts.Wear(text, face)) text.fontStyle = TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal;
                TacSimKitWords.OpenLines(text);
            }
            if (text.text != words) text.text = words;
            if (!text.color.Equals(color)) text.color = color;
            return true;
        }

        // ---- The head -------------------------------------------------------------------------------------------

        private void WriteHead(float[] needs)
        {
            for (int i = 0; i < Columns.Count; i++)
            {
                if (i == _captions.Count)
                {
                    var made = TacSimBarParts.Word(_head, _font, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
                    TacSimFonts.Wear(made, TacSimFace.Label);
                    _captions.Add(made);
                }
                string says = (Columns[i].Head ?? string.Empty).ToUpperInvariant();
                if (_captions[i].text != says) _captions[i].text = says;
                // The one that grows is measured by its cells: a long head there takes nothing from the figures.
                needs[i] = Columns[i].Grows || says.Length == 0 ? 0f : WidthOf(_captions[i]) + 2f * Columns[i].Air;
            }
            for (int i = 0; i < _captions.Count; i++) TacSimKitWords.Switch(_captions[i], i < Columns.Count && HasHead);
        }

        private void LayHead(float width)
        {
            TacSimPanelColumn.Stand(_head, 0f, 0f, width, HeadHigh);
            var (columns, widths) = (Columns, _sets[0].Widths);
            float x = 0f;
            for (int i = 0; i < columns.Count; i++)
            {
                bool atRight = columns[i].IsRight || i == columns.Count - 1;
                var align = atRight ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
                if (_captions[i].alignment != align) _captions[i].alignment = align;
                TacSimPanelColumn.Stand(_captions[i].rectTransform, x + columns[i].Air, 0f, Mathf.Max(0f, widths[i] - 2f * columns[i].Air), HeadHeight);
                x += widths[i];
            }
            TacSimPanelColumn.Stand(_headLine.rectTransform, 0f, HeadHigh - 1f, width, 1f);
        }

        // ---- A row: its words, and what they need ---------------------------------------------------------------

        private void Write(View view, float scale, string why)
        {
            var row = view.Row;
            if (view.Root.name != (row.Key ?? "TableRow")) view.Root.name = row.Key ?? "TableRow";
            view.LaidFor = null;
            WriteActs(view);
            if (view.IsGroup) WriteGroup(view);
            else
            {
                var columns = SetOf(view).Columns;
                view.Needs = new float[columns.Count];
                WriteOpen(view);
                PaintFill(view);
                WritePart(view);
                float end = 0f;
                for (int i = 0; i < Mathf.Max(view.Cells.Count, row.Cells?.Length ?? 0); i++)
                {
                    if (i == view.Cells.Count) view.Cells.Add(new CellView());
                    var cell = row.Cells != null && i < row.Cells.Length ? row.Cells[i] : null;
                    int at = i;
                    float need = WriteCell(view, view.Cells[i], cell, () => view.Row?.Cells?[at]), part = PartIn(view, i);
                    if (cell?.Span > 1 && i + cell.Span >= columns.Count && IsOneLine(cell)) end = need + 2f * columns[i].Air;
                    if (i >= view.Needs.Length || cell == null && part <= 0f || cell?.Span > 1) continue;
                    view.Needs[i] = need + part + (i == 0 ? Indent(row) : 0f) + 2f * columns[i].Air;
                }
                for (int i = 0; i < Mathf.Max(view.Body.Count, row.Body?.Length ?? 0); i++)
                {
                    if (i == view.Body.Count) view.Body.Add(new CellView());
                    int at = i;
                    WriteCell(view, view.Body[i], row.Body != null && i < row.Body.Length ? row.Body[i] : null, () => view.Row?.Body?[at]);
                }
                Say(ref view.Second, view.Root, row.Says ?? row.Second, 12, TacSimFace.Body, TacSimPalette.TextMuted);
                if (view.Second != null && view.Second.horizontalOverflow != HorizontalWrapMode.Wrap) view.Second.horizontalOverflow = HorizontalWrapMode.Wrap;
                WriteMarks(view);
                // A figure that stands where other rows have their acts does not wrap, and needs its room also where no row has one.
                if (view.Needs.Length > 0) view.Needs[view.Needs.Length - 1] = Mathf.Max(NeedOfActs(view), end);
                // Its column has no words, and would give all its width to one that lacks some: the ring then stands on the name.
                if ((row.Radio != null || row.Tick != null) && view.Needs.Length > 0) view.Needs[0] = Mathf.Max(view.Needs[0], RadioColumn);
            }
            view.Written = row.Copy();
            view.At = (scale, why);
        }

        /// <summary>What takes a press on the row lies under all else in it, so that its links and its acts keep theirs.</summary>
        private void WriteOpen(View view)
        {
            bool opens = view.Row.Open != null;
            if (view.Open == null)
            {
                if (!opens) return;
                var box = TacSimBarParts.Box(view.Root, "RowOpen");
                box.SetSiblingIndex(1);
                var takes = box.gameObject.AddComponent<Image>();
                takes.color = TacSimBarParts.Clear;
                view.Open = box.gameObject.AddComponent<Button>();
                view.Open.targetGraphic = takes;
                view.Open.colors = new ColorBlock { normalColor = Color.white, highlightedColor = Color.white, pressedColor = Color.white, selectedColor = Color.white, disabledColor = Color.white, colorMultiplier = 1f };
                view.Open.onClick.AddListener(() =>
                {
                    if (!_desk.IsHeld) view.Row?.Open?.Invoke();
                });
                box.gameObject.AddComponent<TacSimLogTouch>().On = (over, _) =>
                {
                    view.IsOver = over;
                    if (view.Row != null && !view.IsGroup) PaintFill(view);
                };
            }
            TacSimKitWords.Switch(view.Open, opens);
        }

        private static void PaintFill(View view)
        {
            var row = view.Row;
            bool over = view.IsOver && row.Open != null;
            var fill = TacSimPalette.Raised(0.05f);
            if (row.IsPicked) fill = TacSimPalette.SelectedFill;
            else if (row.IsOfQuest) fill = TacSimPalette.QuestFill;
            else if (row.IsNew && !over) fill = TacSimPalette.Raised(0.02f);
            if (!view.Fill.color.Equals(fill)) view.Fill.color = fill;
            TacSimKitWords.Switch(view.Fill, row.IsPicked || row.IsOfQuest || row.IsNew || over);
        }

        private static float Indent(TacSimKitTableRow row) => (row.Dot != null ? DotIndent + DotSize + MarkGap : 0f) + (row.IsOfQuest ? DiamondSize + MarkGap : 0f);

        private static void WriteMarks(View view)
        {
            var row = view.Row;
            if (row.Dot != null && view.Dot == null) view.Dot = Box(view.Root, "Dot", TacSimPalette.Cyan);
            if (view.Dot != null)
            {
                TacSimKitWords.Switch(view.Dot, row.Dot != null);
                bool isFull = row.Dot == true;
                view.Dot.sprite = TacSimBarParts.Of(isFull ? TacSimBarParts.Shape.Dot : TacSimBarParts.Shape.Ring);
                view.Dot.color = isFull ? TacSimPalette.Cyan : TacSimPalette.ControlBorder;
            }
            if (row.IsOfQuest && view.Diamond == null)
            {
                view.Diamond = Box(view.Root, "Diamond", TacSimPalette.Amber);
                view.Diamond.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            }
            if (view.Diamond != null) TacSimKitWords.Switch(view.Diamond, row.IsOfQuest);
            if (row.Tick is { } tick)
            {
                view.Tick ??= new TacSimKitTick(view.Root);
                view.Tick.Show(tick);
            }
            if (view.Tick != null) TacSimKitWords.Switch(view.Tick.Root, row.Tick != null);
            if (row.Radio != null && view.Radio == null)
            {
                view.Radio = TacSimPanelShapes.Put(view.Root, TacSimPanelShape.Ring, RadioSize, TacSimPalette.ControlBorder);
                view.RadioDisk = TacSimPanelShapes.Put(view.Root, TacSimPanelShape.Disc, RadioDisk, TacSimPalette.Cyan);
            }
            if (view.Radio == null) return;
            TacSimKitWords.Switch(view.Radio, row.Radio != null);
            TacSimKitWords.Switch(view.RadioDisk, row.Radio == true);
            view.Radio.color = row.Radio == true ? TacSimPalette.Cyan : TacSimPalette.ControlBorder;
        }

        private void WritePart(View view)
        {
            if (view.Row.Part != null && view.Part == null && _makePart != null)
            {
                view.Part = _spare ?? _makePart(_into);
                _spare = null;
                view.Part.Root.SetParent(view.Root, false);
                TacSimKitWords.Switch(view.Part.Root, true);
            }
            // A view that had another row still shows what belonged to that one.
            if (view.Part == null || Equals(view.Row.Part, view.PartShows)) return;
            view.Part.Show(view.Row.Part);
            view.PartShows = view.Row.Part;
        }

        /// <summary>What the part takes of this column, with what is between it and the words.</summary>
        private float PartIn(View view, int column) => _partColumn == column && view.Part != null && view.Row.Part != null ? view.Part.Root.sizeDelta.x + BehindPart : 0f;

        /// <param name="now">The cell that stands there at the time of a press.</param>
        /// <returns>What the cell needs, without the air at its sides.</returns>
        private float WriteCell(View view, CellView on, TacSimKitCell cell, Func<TacSimKitCell> now)
        {
            bool parts = cell?.Parts != null, isSmall = cell != null && !cell.IsFigure && !cell.IsStrong && cell.Ink == TacSimKitInk.Quiet;
            var face = cell == null ? TacSimFace.Body : cell.IsFigure ? TacSimFace.Number : cell.IsStrong ? TacSimFace.Strong : TacSimFace.Body;
            var color = ColorOf(cell?.Ink ?? TacSimKitInk.Plain);
            float need = 0f;
            if (Say(ref on.Words, view.Root, parts ? null : cell?.Words, isSmall ? 12 : 13, face, color)) need = WidthOf(on.Words);
            bool leads = !parts && !string.IsNullOrEmpty(cell?.Lead);
            if (Say(ref on.Lead, view.Root, leads ? cell.Lead : null, 13, TacSimFace.Strong, color)) need += LeadGap + WidthOf(on.Lead);
            Say(ref on.Tail, view.Root, leads ? cell.Words : null, 13, face, color);
            if (Say(ref on.Unit, view.Root, parts ? null : cell?.Unit, 13, cell?.UnitIsWords == true ? TacSimFace.Body : TacSimFace.Number, TacSimPalette.TextMuted)) need += UnitGap + WidthOf(on.Unit);
            if (Say(ref on.First, view.Root, cell?.First, 12, TacSimFace.Body, TacSimPalette.TextMuted)) need = Mathf.Max(need, WidthOf(on.First));
            if (Say(ref on.Second, view.Root, cell?.Second, 12, cell?.SecondIsFigure == true ? TacSimFace.Number : TacSimFace.Body, cell?.SecondInk is { } quiet ? ColorOf(quiet) : TacSimPalette.TextMuted))
            {
                var mode = cell.SecondIsFigure ? HorizontalWrapMode.Overflow : HorizontalWrapMode.Wrap;
                if (on.Second.horizontalOverflow != mode) on.Second.horizontalOverflow = mode;
                if (cell.SecondIsFigure) need = Mathf.Max(need, WidthOf(on.Second));
                // A sum under a figure stays on its line while it is short, such as "you get 11,600 cr".
                else if (cell.IsFigure) need = Mathf.Max(need, Mathf.Min(WidthOf(on.Second) + 2f, LongestSum));
            }

            if (Say(ref on.Third, view.Root, cell?.Third, 12, TacSimFace.Body, cell?.ThirdInk is { } ink ? ColorOf(ink) : TacSimPalette.TextOverWorld) && on.Third.horizontalOverflow != HorizontalWrapMode.Wrap)
                on.Third.horizontalOverflow = HorizontalWrapMode.Wrap;
            if (cell?.Tag != null && on.Tag == null) on.Tag = new TacSimKitTag(view.Root, _font);
            float tag = on.Tag?.Show(cell?.Tag?.Words, cell?.Tag?.Tone ?? TacSimKitTone.Plain) ?? 0f;

            on.PartsUsed = parts ? cell.Parts.Count : 0;
            for (int i = 0; i < Mathf.Max(on.Parts.Count, on.PartsUsed); i++)
            {
                if (i == on.Parts.Count) on.Parts.Add(MakeWordPart(view, now, i));
                var part = on.Parts[i];
                TacSimKitWords.Switch(part.Box, i < on.PartsUsed);
                if (i >= on.PartsUsed) continue;
                part.IsLink = cell.Parts[i].Open != null && !string.IsNullOrWhiteSpace(cell.Parts[i].Words);
                part.Button.interactable = part.IsLink;
                part.Button.targetGraphic.raycastTarget = part.IsLink;
                if (!Say(ref part.Text, part.Box, cell.Parts[i].Words?.Trim(), cell.IsStacked || isSmall ? 12 : 13, face, part.IsLink ? part.LinkInk : color))
                {
                    TacSimKitWords.Switch(part.Box, false);
                    continue;
                }
                need = cell.IsStacked ? Mathf.Max(need, WidthOf(part.Text)) : need + WidthOf(part.Text);
            }
            return Mathf.Max(tag, cell != null && IsOneLine(cell) ? need : Mathf.Min(need, LeastWords));
        }

        private static bool IsOneLine(TacSimKitCell cell) => cell.IsFigure || cell.IsWhole || !string.IsNullOrEmpty(cell.Unit);

        private PartView MakeWordPart(View view, Func<TacSimKitCell> now, int at)
        {
            var part = new PartView { Box = TacSimBarParts.Box(view.Root, "Link") };
            part.Box.pivot = Vector2.up;
            // The whole of it takes the mouse, and not only its letters.
            var fill = part.Box.gameObject.AddComponent<Image>();
            fill.color = TacSimBarParts.Clear;
            part.Button = part.Box.gameObject.AddComponent<Button>();
            part.Button.targetGraphic = fill;
            part.Button.onClick.AddListener(() =>
            {
                // As the desk holds an act: another row can lie under the mouse since a moment.
                if (!_desk.IsHeld) now()?.Parts?[at].Open?.Invoke();
            });
            part.Touch = part.Box.gameObject.AddComponent<TacSimLogTouch>();
            part.Touch.On = (over, _) =>
            {
                part.IsOver = over;
                if (!part.IsLink) return;
                part.Text.color = part.LinkInk;
                foreach (var line in part.Lines) line.color = part.LinkInk;
            };
            return part;
        }

        // ---- The acts -------------------------------------------------------------------------------------------

        private void WriteActs(View view)
        {
            var acts = view.Row.Acts;
            view.ActsUsed = acts?.Length ?? 0;
            view.Stands.Clear();
            view.Wide.Clear();
            for (int i = 0; i < Mathf.Max(view.Acts.Count, view.ActsUsed); i++)
            {
                if (i == view.Acts.Count)
                    view.Acts.Add(new TacSimKitButton(view.Root, "TableAct", _font, _desk, view.IsGroup ? TacSimKitButton.InGroup : _actHeight, ownLine: false, listens: false) { Fills = true, KeepsName = true, OnRaised = view.IsGroup });
                if (i >= view.ActsUsed)
                {
                    view.Acts[i].Show(null);
                    continue;
                }
                view.Stands.Add(view.Acts[i].StandingOf(acts[i]));
                view.Wide.Add(acts[i] == null || !acts[i].Offered ? 0f : WidestOf(view, i));
            }
        }

        /// <summary>
        /// The width of an act in all its states, and at the largest amount that the row says. With a part before it only that amount counts,
        /// when there is one.
        /// </summary>
        private float WidestOf(View view, int at)
        {
            var row = view.Row;
            var button = view.Acts[at];
            float wide = 0f;
            if (row.Widest != null && !view.IsGroup)
                for (int i = 0; i < row.Widest.Length; i++)
                    if (row.Widest[i] != null && row.Widest[i].Offered && (row.Acts.Length == 1 || i == at)) wide = Mathf.Max(wide, button.WidthFor(row.Widest[i]));
            return wide > 0f && SetOf(view).KeepsPart ? wide : Mathf.Max(wide, button.WidthFor(row.Acts[at]));
        }

        private float NeedOfActs(View view)
        {
            float all = 0f;
            foreach (float wide in view.Wide)
                if (wide > 0f) all += (all > 0f ? Between : 0f) + wide;
            // The part keeps its place also in a row without one.
            if (SetOf(view).KeepsPart) return BeforePartOf(view) + _partWidth + (all > 0f ? Between + all : 0f) + Side;
            return all > 0f ? BeforeActsOf(view) + all + Side : 0f;
        }

        /// <summary>The air of the last column, when its owner said one. Else the column before it has enough.</summary>
        private float BeforeActsOf(View view) => BeforePartOf(view) is var air && air == BeforePart ? 0f : air;

        /// <summary>A column whose owner said its air has that before the part.</summary>
        private float BeforePartOf(View view)
        {
            var columns = SetOf(view).Columns;
            float air = columns.Count > 0 ? columns[columns.Count - 1].Air : Side;
            return air == Side ? BeforePart : air;
        }

        /// <returns>Where the first act begins.</returns>
        private float LayActs(View view, float width, float height, float from)
        {
            float right = width - Side;
            for (int i = view.ActsUsed - 1; i >= 0; i--)
            {
                float wide = view.Wide[i];
                // Beside a part the first act takes all that is left, so that the part stands right before it.
                bool fills = i == 0 && !view.IsGroup && SetOf(view).KeepsPart && view.Row.Acts[i]?.Shape == null;
                var button = view.Acts[i];
                if (wide <= 0f)
                {
                    button.Show(view.Row.Acts[i]);
                    continue;
                }
                if (fills) wide = Mathf.Max(0f, right - from);
                button.Show(view.Row.Acts[i], wide);
                var to = new Vector2(right - wide, -(view.Row.Hangs ? TopAir : Mathf.Floor((height - button.Root.sizeDelta.y) / 2f)));
                if (button.Root.anchoredPosition != to) button.Root.anchoredPosition = to;
                right -= wide + Between;
            }
            return right;
        }

        // ---- Laying out -----------------------------------------------------------------------------------------

        /// <summary>A row that is only a text.</summary>
        private float LaySays(View view, float width)
        {
            float words = SmallLine * TacSimKitWords.Lines(view.Second, view.Row.Says, width - 2f * Side), all = SaysTop + words + TopAir + 1f;
            TacSimPanelColumn.Stand(view.Second.rectTransform, Side, SaysTop, width - 2f * Side, words);
            TacSimPanelColumn.Stand(view.Fill.rectTransform, 0f, 0f, width, all);
            return all;
        }

        private float Lay(View view, float width)
        {
            var row = view.Row;
            var set = SetOf(view);
            int columns = set.Columns.Count, cells = Mathf.Min(row.Cells?.Length ?? 0, columns);
            float indent = Indent(row);
            // First how high each cell is.
            var heights = new float[Mathf.Max(cells, 1)];
            float first = 0f, rest = 0f;
            bool hasSecond = !string.IsNullOrEmpty(row.Second);
            int under = hasSecond ? Mathf.Clamp(row.SecondSpan, 1, columns) : 0;
            (float Left, float Room) Of(int i, float x)
            {
                float air = set.Columns[i].Air, left = x + air + PartIn(view, i) + (i == 0 ? indent : 0f);
                return (left, Mathf.Max(0f, x + Across(set, i, row.Cells[i].Span) - air - left));
            }
            float x = 0f;
            for (int i = 0; i < cells; i++)
            {
                if (row.Cells[i] != null)
                {
                    var (left, room) = Of(i, x);
                    heights[i] = LayCell(view.Cells[i], row.Cells[i], left, room, IsRight(set, i, row.Cells[i]), 0f, measuresOnly: true);
                }
                if (i < under) first = Mathf.Max(first, heights[i]);
                else rest = Mathf.Max(rest, heights[i]);
                x += set.Widths[i];
            }
            float secondWide = 0f, second = 0f;
            if (hasSecond)
            {
                secondWide = Mathf.Max(0f, Across(set, 0, under) - 2f * Side - indent);
                second = SmallLine * TacSimKitWords.Lines(view.Second, row.Second, secondWide);
            }
            float words = Mathf.Max(first + second, rest), line = 0f, body = 0f;
            if (row.Body != null)
            {
                // The act hangs beside the first line, which stands at its middle.
                line = Mathf.Max(0f, Mathf.Floor((_actHeight - NameLine) / 2f));
                words = Mathf.Max(_actHeight, line + words);
                for (int i = 0; i < row.Body.Length; i++) body += BodyLine(view, i, 0f, width, measuresOnly: true);
            }
            float height = Mathf.Max(Mathf.Max(_rowHeight, row.LeastHeight), words + body + (row.Hangs ? 2f * TopAir + 1f : Air));

            float top = row.Hangs ? TopAir + line : Mathf.Floor((height - first - second) / 2f);
            x = 0f;
            for (int i = 0; i < cells; i++)
            {
                if (row.Cells[i] != null)
                {
                    var (left, room) = Of(i, x);
                    // The cells over the second line begin with it, on one line. Each of the others stands in the middle.
                    float y = i < under || row.Hangs ? top : Mathf.Floor((height - heights[i]) / 2f);
                    // A pill is higher than a line, and its words stand beside those of the first one.
                    if (row.Hangs && row.Cells[i].Tag != null) y += 1f;
                    LayCell(view.Cells[i], row.Cells[i], left, room, IsRight(set, i, row.Cells[i]), y, measuresOnly: false);
                }
                x += set.Widths[i];
            }
            if (hasSecond) TacSimPanelColumn.Stand(view.Second.rectTransform, Side + indent, top + first, secondWide, second);

            float down = TopAir + words;
            for (int i = 0; row.Body != null && i < row.Body.Length; i++) down += BodyLine(view, i, down, width, measuresOnly: false);

            // The marks stand beside the first line of the name.
            float nameTop = under > 0 || row.Hangs ? top : Mathf.Floor((height - heights[0]) / 2f), mark = Side;
            if (row.Dot != null)
            {
                TacSimPanelColumn.Stand(view.Dot.rectTransform, mark + DotIndent, nameTop + (NameLine - DotSize) / 2f, DotSize, DotSize);
                mark += DotIndent + DotSize + MarkGap;
            }
            if (row.IsOfQuest) TacSimPanelColumn.Stand(view.Diamond.rectTransform, mark, nameTop + (NameLine - DiamondSize) / 2f, DiamondSize, DiamondSize);
            if (row.Radio != null)
            {
                float ring = Mathf.Floor((height - RadioSize) / 2f);
                TacSimPanelColumn.Stand(view.Radio.rectTransform, Side, ring, RadioSize, RadioSize);
                TacSimPanelColumn.Stand(view.RadioDisk.rectTransform, Side + (RadioSize - RadioDisk) / 2f, ring + (RadioSize - RadioDisk) / 2f, RadioDisk, RadioDisk);
            }

            if (row.Tick != null) TacSimPanelColumn.Stand(view.Tick.Root, TickAt, Mathf.Floor((height - TacSimKitTick.Size) / 2f), TacSimKitTick.Size, TacSimKitTick.Size);

            float last = width - (columns > 0 ? set.Widths[columns - 1] : 0f) + (set.KeepsPart ? BeforePartOf(view) : 0f);
            if (view.Part != null)
            {
                var root = view.Part.Root;
                float at = _partColumn is { } its && its < columns ? StartOf(set, its) : last;
                var to = new Vector2(at, -(row.Hangs ? TopAir : Mathf.Floor((height - root.sizeDelta.y) / 2f)));
                if (root.anchoredPosition != to) root.anchoredPosition = to;
            }
            LayActs(view, width, height, last + _partWidth + Between);

            float all = height + LayUnder(view, width, height);
            TacSimPanelColumn.Stand(view.Fill.rectTransform, 0f, 0f, width, all);
            if (view.Open != null) TacSimPanelColumn.Stand((RectTransform)view.Open.transform, 0f, 0f, width, all);
            return all;
        }

        /// <returns>The height of this cell of the <see cref="TacSimKitTableRow.Body"/>.</returns>
        private static float BodyLine(View view, int at, float top, float width, bool measuresOnly) =>
            view.Row.Body[at] is { } cell ? LayCell(view.Body[at], cell, Side, Mathf.Max(0f, width - 2f * Side), false, top, measuresOnly) : 0f;

        /// <summary>A sentence over several columns begins at the first of them, also where their figures stand at the right.</summary>
        private static bool IsRight(ColumnSet set, int column, TacSimKitCell cell) => set.Columns[column].IsRight && (cell.Span <= 1 || IsOneLine(cell));

        /// <summary>The width of a cell with the columns that it goes over.</summary>
        private static float Across(ColumnSet set, int from, int span)
        {
            float wide = 0f;
            for (int i = from; i < Mathf.Min(from + Mathf.Max(1, span), set.Columns.Count); i++) wide += set.Widths[i];
            return wide;
        }

        /// <summary>Where the words of a column begin.</summary>
        private static float StartOf(ColumnSet set, int column) => (column > 0 ? Across(set, 0, column) : 0f) + set.Columns[column].Air;

        /// <returns>The height of its words.</returns>
        private static float LayCell(CellView on, TacSimKitCell cell, float left, float room, bool isRight, float top, bool measuresOnly)
        {
            float y = top;
            if (!string.IsNullOrEmpty(cell.First))
            {
                if (!measuresOnly) Hang(on.First, isRight, left, y, room, SmallLine);
                y += SmallLine;
            }
            if (cell.Parts != null) y += LayParts(on, cell, left, room, isRight, y, measuresOnly);
            else if (!string.IsNullOrEmpty(cell.Lead)) y += LayLead(on, cell, left, room, y, measuresOnly);
            else if (!string.IsNullOrEmpty(cell.Words) || !string.IsNullOrEmpty(cell.Unit))
            {
                bool wraps = !IsOneLine(cell);
                float line = on.Words != null && on.Words.fontSize < 13 ? SmallLine : NameLine;
                var mode = wraps ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
                if (on.Words != null && on.Words.horizontalOverflow != mode) on.Words.horizontalOverflow = mode;
                float high = wraps ? line * TacSimKitWords.Lines(on.Words, cell.Words, room) : line;
                if (!measuresOnly)
                {
                    if (wraps) Hang(on.Words, isRight, left, y, room, high);
                    else
                    {
                        bool counts = !string.IsNullOrEmpty(cell.Words);
                        float words = counts ? WidthOf(on.Words) : 0f, unit = string.IsNullOrEmpty(cell.Unit) ? 0f : WidthOf(on.Unit) + (counts ? UnitGap : 0f);
                        float x = isRight ? left + room - words - unit : left;
                        if (counts) Hang(on.Words, false, x, y, words, high);
                        if (unit > 0f) Hang(on.Unit, false, x + words + (counts ? UnitGap : 0f), y, unit, high);
                    }
                }
                y += high;
            }
            if (!string.IsNullOrEmpty(cell.Second))
            {
                float high = SmallLine * (cell.SecondIsFigure ? 1 : TacSimKitWords.Lines(on.Second, cell.Second, room));
                if (!measuresOnly) Hang(on.Second, isRight, left, y, room, high);
                y += high;
            }
            if (!string.IsNullOrEmpty(cell.Third))
            {
                // A little air over it: it is another sentence.
                float high = 1f + SmallLine * TacSimKitWords.Lines(on.Third, cell.Third, room);
                if (!measuresOnly) Hang(on.Third, isRight, left, y + 1f, room, high - 1f);
                y += high;
            }
            if (cell.Tag != null)
            {
                if (!measuresOnly) on.Tag.Stand(cell.TagIsFirst ? left : left + room - on.Tag.Width, top + cell.OverTag);
                y = Mathf.Max(y, top + cell.OverTag + TacSimKitTag.Height);
            }
            return y - top;
        }

        /// <summary>A bold word, and behind it as many of the words as have room. The others go on under it, over the whole width.</summary>
        private static float LayLead(CellView on, TacSimKitCell cell, float left, float room, float top, bool measuresOnly)
        {
            float from = Mathf.Min(room, WidthOf(on.Lead) + LeadGap), behind = room - from;
            string words = cell.Words ?? string.Empty, head = words, rest = string.Empty;
            bool any = words.Length > 0;
            if (any)
            {
                on.Words.horizontalOverflow = HorizontalWrapMode.Overflow;
                on.Words.text = words;
                if (WidthOf(on.Words) > behind)
                {
                    head = TacSimKitWords.Broken(on.Words, words, behind)[0];
                    on.Words.text = head;
                    if (WidthOf(on.Words) > behind) head = string.Empty;
                    rest = words.Substring(head.Length).TrimStart(' ');
                }
                on.Words.text = head;
                on.Tail.horizontalOverflow = HorizontalWrapMode.Wrap;
                TacSimKitWords.Switch(on.Words, head.Length > 0);
                TacSimKitWords.Switch(on.Tail, rest.Length > 0);
            }
            float more = rest.Length == 0 ? 0f : NameLine * TacSimKitWords.Lines(on.Tail, rest, room);
            if (!measuresOnly)
            {
                Hang(on.Lead, false, left, top, from, NameLine);
                if (any) Hang(on.Words, false, left + from, top, behind, NameLine);
                if (more > 0f) Hang(on.Tail, false, left, top + NameLine, room, more);
            }
            return NameLine + more;
        }

        private static void Hang(Text text, bool isRight, float x, float y, float width, float height)
        {
            var align = isRight ? TextAnchor.UpperRight : TextAnchor.UpperLeft;
            if (text.alignment != align) text.alignment = align;
            TacSimPanelColumn.Stand(text.rectTransform, x, y, width, height);
        }

        /// <summary>
        /// Words and links one behind the other, or each on a line of its own. What has no room goes on the next line, and nothing is cut.
        /// Where each line ends is worked out here, since a link has a line under its words.
        /// </summary>
        private static float LayParts(CellView on, TacSimKitCell cell, float left, float room, bool isRight, float top, bool measuresOnly)
        {
            float x = 0f, y = 0f, line = NameLine;
            int lineFrom = 0;
            void EndLine(int until)
            {
                if (isRight && !measuresOnly && !cell.IsStacked)
                    for (int i = lineFrom; i < until; i++) on.Parts[i].Box.anchoredPosition += new Vector2(room - x, 0f);
                lineFrom = until;
            }
            for (int i = 0; i < on.PartsUsed; i++)
            {
                var part = on.Parts[i];
                if (!part.Box.gameObject.activeSelf) continue;
                string all = cell.Parts[i].Words, words = all.Trim();
                float space = Mathf.Round(part.Text.fontSize * 0.27f), before = x > 0f && all.StartsWith(" ", StringComparison.Ordinal) ? space : 0f;
                line = part.Text.fontSize < 13 ? SmallLine : NameLine;
                var lines = TacSimKitWords.Broken(part.Text, words, room);
                float wide = 0f;
                var widths = new float[lines.Count];
                for (int one = 0; one < lines.Count; one++)
                {
                    part.Text.text = lines[one];
                    wide = Mathf.Max(wide, widths[one] = WidthOf(part.Text));
                }
                part.Text.text = lines.Count == 1 ? words : string.Join("\n", lines);
                if (!cell.IsStacked && x > 0f && x + before + wide > room)
                {
                    EndLine(i);
                    y += line;
                    (x, before) = (0f, 0f);
                }
                if (!measuresOnly)
                {
                    float at = cell.IsStacked && isRight ? room - wide : x + before;
                    part.Box.anchorMin = part.Box.anchorMax = Vector2.up;
                    part.Box.sizeDelta = new Vector2(wide, line * lines.Count);
                    part.Box.anchoredPosition = new Vector2(left + at, -top - y);
                    TacSimPanelColumn.Stand(part.Text.rectTransform, 0f, 0f, wide, line * lines.Count);
                    Underline(part, widths, line);
                }
                y += line * (lines.Count - 1);
                x += before + wide + (all.EndsWith(" ", StringComparison.Ordinal) ? space : 0f);
                if (!cell.IsStacked) continue;
                if (i < on.PartsUsed - 1) y += line;
                x = 0f;
            }
            EndLine(on.PartsUsed);
            return on.PartsUsed == 0 ? 0f : y + line;
        }

        private static void Underline(PartView part, float[] widths, float line)
        {
            int count = part.IsLink ? widths.Length : 0;
            while (part.Lines.Count < count) part.Lines.Add(Box(part.Box, "Underline", TacSimPalette.Cyan));
            for (int i = 0; i < part.Lines.Count; i++)
            {
                TacSimKitWords.Switch(part.Lines[i], i < count);
                if (i >= count) continue;
                part.Lines[i].color = part.Text.color;
                TacSimPanelColumn.Stand(part.Lines[i].rectTransform, 0f, line * (i + 1) - 2f, widths[i], 1f);
            }
        }

        // ---- Under a row ----------------------------------------------------------------------------------------

        /// <returns>The height of all that stands there, with the air under it.</returns>
        private float LayUnder(View view, float width, float top)
        {
            var row = view.Row;
            int used = 0;
            float y = 0f;
            view.Says.Clear();
            view.Deed = null;
            void Put(string says, TacSimKitLine.Tone tone, float? end = null)
            {
                // Two acts can be off for one reason.
                if (string.IsNullOrEmpty(says) || view.Says.Contains(says)) return;
                view.Says.Add(says);
                if (used == view.Lines.Count) view.Lines.Add(new TacSimKitLine(view.Root, _font));
                var line = view.Lines[used++];
                if (row.LineFrom is { } from)
                {
                    var set = SetOf(view);
                    float left = StartOf(set, from);
                    if (y > 0f) y += 4f;
                    float all = line.Show(says, tone, width - Side - left);
                    line.Root.anchoredPosition = new Vector2(left, -top - y);
                    y += all;
                    return;
                }
                // Words that wrap get a little more than they need: with a hair less the last one would go on a line of its own.
                float wide = Mathf.Min(line.WidthOf(says) + 2f, width - 2f * Side);
                if (y > 0f) y += 4f;
                float high = line.Show(says, tone, wide);
                line.Root.anchoredPosition = new Vector2(Mathf.Max(Side, (end ?? width - Side) - wide), -top - y);
                y += high;
            }
            for (int i = 0; i < view.ActsUsed; i++)
            {
                var (state, says) = view.Stands[i];
                if (says == view.At.WhyNot) continue;
                // In the head of a group the next button can be one that is on. So each sentence ends with its own button, or with the last one that it is for.
                float? end = null;
                if (view.IsGroup)
                {
                    int last = i;
                    for (int next = i + 1; next < view.ActsUsed; next++)
                        if (view.Stands[next].Line == says) last = next;
                    var button = view.Acts[last].Root;
                    end = button.anchoredPosition.x + button.sizeDelta.x;
                }
                if (state == TacSimKitState.Armed)
                {
                    Put(Joined(says, row.Then), TacSimKitLine.Tone.Deed, end);
                    view.Deed = (Joined(says, row.Then), top + y);
                }
                else Put(says, TacSimKitLine.Tone.Reason, end);
            }
            Put(row.Under, row.IsRefused ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason);
            for (int i = used; i < view.Lines.Count; i++) view.Lines[i].Show(null, TacSimKitLine.Tone.Quiet, 0f);
            return y > 0f ? y + UnderRow : 0f;
        }

        private static string Joined(string deed, string then) =>
            string.IsNullOrEmpty(then) ? deed : deed.EndsWith(".", StringComparison.Ordinal) ? $"{deed} {then}" : $"{deed}. {then}";

        // ---- The head of a group --------------------------------------------------------------------------------

        private void WriteGroup(View view)
        {
            var row = view.Row;
            if (view.Cells.Count == 0) view.Cells.Add(new CellView());
            var name = row.Cells != null && row.Cells.Length > 0 && row.Cells[0]?.Parts != null ? row.Cells[0] : null;
            WriteCell(view, view.Cells[0], name, () => view.Row?.Cells?[0]);
            Say(ref view.Group, view.Root, name == null ? row.Group : null, 14, TacSimFace.Title, TacSimPalette.Text);
            if (Say(ref view.Aside, view.Root, row.Aside, 12, TacSimFace.Body, TacSimPalette.TextMuted) && view.Aside.horizontalOverflow != HorizontalWrapMode.Wrap)
                view.Aside.horizontalOverflow = HorizontalWrapMode.Wrap;
        }

        private float LayGroup(View view, float width)
        {
            var row = view.Row;
            bool links = view.Group == null || !view.Group.gameObject.activeSelf;
            float acts = 0f;
            foreach (float wide in view.Wide)
                if (wide > 0f) acts += wide + Between;
            float right = width - Side - (acts > 0f ? acts + Between : 0f);
            float nameWide, nameHigh;
            if (links)
            {
                nameHigh = LayParts(view.Cells[0], row.Cells[0], Side, right - Side, false, 0f, measuresOnly: false);
                nameWide = view.Cells[0].Parts.Take(view.Cells[0].PartsUsed).Select(part => part.Box.anchoredPosition.x + part.Box.sizeDelta.x).DefaultIfEmpty(Side).Max() - Side;
            }
            else
            {
                float whole = WidthOf(view.Group);
                bool wraps = whole > right - Side;
                nameWide = wraps ? right - Side : whole;
                // One that has room does not wrap at all: with a hair less its last word would go on a line of its own.
                view.Group.horizontalOverflow = wraps ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
                nameHigh = wraps ? GroupLine * TacSimKitWords.Lines(view.Group, row.Group, nameWide) : GroupLine;
            }
            // What stands beside the name goes on under it where it has no room there.
            bool aside = !string.IsNullOrEmpty(row.Aside), below = aside && right - Side - nameWide - 8f < LeastWords;
            float asideAt = below ? Side : Side + nameWide + 8f, asideWide = Mathf.Max(0f, right - asideAt);
            float asideHigh = aside ? SmallLine * TacSimKitWords.Lines(view.Aside, row.Aside, asideWide) : 0f;
            float inner = below ? nameHigh + asideHigh : Mathf.Max(nameHigh, asideHigh);
            float height = Mathf.Max(GroupHeight, inner + 10f), top = Mathf.Floor((height - inner) / 2f);
            if (links) LayParts(view.Cells[0], row.Cells[0], Side, right - Side, false, top, measuresOnly: false);
            else TacSimPanelColumn.Stand(view.Group.rectTransform, Side, top, nameWide, nameHigh);
            // The first line of both stands on one line, and the smaller letters are a little lower.
            if (aside) TacSimPanelColumn.Stand(view.Aside.rectTransform, asideAt, below ? top + nameHigh : top + 2f, asideWide, asideHigh);
            LayActs(view, width, height, 0f);
            float all = height + LayUnder(view, width, height);
            TacSimPanelColumn.Stand(view.Fill.rectTransform, 0f, 0f, width, height);
            return all;
        }

        // ---- What stands where ----------------------------------------------------------------------------------

        public IReadOnlyList<(string Key, float Top, float Height)> Standing => _standing;

        /// <summary>The row at this height, from the top of the rows down, or null.</summary>
        internal (string Key, float Top)? RowAt(float y)
        {
            foreach (var (key, top, height) in _standing)
                if (y >= top && y < top + height) return (key, top);
            return null;
        }

        /// <summary>How far down this row stands, or null when it is not there.</summary>
        internal float? TopOf(string key)
        {
            foreach (var row in _standing)
                if (row.Key == key) return row.Top;
            return null;
        }

        /// <summary>The key and the place of the row whose act waits for its second press, or null.</summary>
        public (string Key, float Top, float Height)? Armed
        {
            get
            {
                foreach (var view in _shown)
                    for (int i = 0; i < view.ActsUsed; i++)
                        if (view.Acts[i].State == TacSimKitState.Armed) return (view.Key, view.Top, view.Height);
                return null;
            }
        }

        /// <summary>What the second press of the act that waits does, and how far down that sentence ends. Null while none waits.</summary>
        internal (string Says, float Foot)? Deed
        {
            get
            {
                foreach (var view in _shown)
                    if (view.Deed is { } deed) return (deed.Says, view.Top + deed.Foot);
                return null;
            }
        }

        public void AddPlaces(List<TacSimKitPlace> into)
        {
            foreach (var view in _shown)
                for (int i = 0; i < view.ActsUsed; i++)
                {
                    if (!view.Acts[i].HasOwnId) continue;
                    var act = view.Acts[i].Root;
                    into.Add(new TacSimKitPlace(view.Key, view.Acts[i].Id, view.Top - act.anchoredPosition.y, act.sizeDelta.y, act.anchoredPosition.x, act.anchoredPosition.x + act.sizeDelta.x));
                }
        }

        /// <summary>The button of an act of this row, or null when the row has none.</summary>
        internal TacSimKitButton ButtonOf(string key, int act = 0)
        {
            var view = _shown.Find(one => one.Key == key);
            return view != null && act < view.ActsUsed ? view.Acts[act] : null;
        }

        /// <summary>What takes a press on the row itself, or null when a press there does nothing.</summary>
        internal Button OpenOf(string key) => _shown.Find(one => one.Key == key) is { Row: { Open: { } } } view ? view.Open : null;

        /// <summary>How far down this row stands and how high it is, or null when it is not there.</summary>
        internal (float Top, float Height)? PlaceOf(string key)
        {
            foreach (var row in _standing)
                if (row.Key == key) return (row.Top, row.Height);
            return null;
        }

        /// <summary>The part of this row, or null.</summary>
        internal ITacSimKitPart PartOf(string key) => _shown.Find(one => one.Key == key)?.Part;

        /// <summary>The links of this row, as the player sees them.</summary>
        internal Button LinkOf(string key, string words) => _shown.Find(one => one.Key == key) is not { } view ? null : view.Cells.Concat(view.Body).SelectMany(cell => cell.Parts.Take(cell.PartsUsed))
            .FirstOrDefault(part => part.IsLink && part.Text.text.Replace('\n', ' ') == words)?.Button;

        /// <summary>Each row as it reads: its cells, the line under them, its buttons, and what stands under the row.</summary>
        internal IReadOnlyList<string> Shown => _shown.Select(view =>
        {
            var words = new List<string>();
            void Add(string says)
            {
                if (!string.IsNullOrEmpty(says)) words.Add(says.Replace('\n', ' '));
            }
            string Of(Text text) => text != null && text.gameObject.activeSelf ? text.text : string.Empty;
            Add(Of(view.Group));
            if (view.Tick != null && view.Tick.Root.gameObject.activeSelf) Add(TacSimKitTick.WordsOf(view.Tick.State));
            void AddCell(CellView cell, bool isStacked)
            {
                string unit = Of(cell.Unit);
                Add(Of(cell.First));
                Add(Of(cell.Lead).Length > 0 ? $"{Of(cell.Lead)} {Of(cell.Words)} {Of(cell.Tail)}".Replace("  ", " ").Trim() : unit.Length == 0 ? Of(cell.Words) : $"{Of(cell.Words)} {unit}".Trim());
                if (cell.PartsUsed > 0) Add(string.Join(isStacked ? " / " : " ", cell.Parts.Take(cell.PartsUsed).Where(part => part.Box.gameObject.activeSelf).Select(part => part.Text.text)));
                Add(Of(cell.Second));
                Add(Of(cell.Third));
                Add(cell.Tag?.Says);
            }
            bool IsStacked(TacSimKitCell[] cells, int i) => cells != null && i < cells.Length && cells[i]?.IsStacked == true;
            for (int i = 0; i < view.Cells.Count; i++) AddCell(view.Cells[i], IsStacked(view.Row.Cells, i));
            for (int i = 0; i < view.Body.Count; i++) AddCell(view.Body[i], IsStacked(view.Row.Body, i));
            Add(Of(view.Aside));
            Add(Of(view.Second));
            foreach (var act in view.Acts.Take(view.ActsUsed)) Add(act.Says);
            foreach (string says in view.Says) Add(says);
            return string.Join(" | ", words);
        }).ToList();
    }
}
