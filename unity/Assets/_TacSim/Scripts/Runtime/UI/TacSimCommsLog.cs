using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The lines of the log, which of them the tab and the search let through, and where the player reads. A new line goes below the
    /// others, and the pane follows it only while the player is at the end. <see cref="TacSimLogRows"/> draws them. A long line goes
    /// there in pieces: one Text draws some 16,000 characters and no more, and a page of the help has up to 62,000.
    /// </summary>
    internal sealed class TacSimCommsLog
    {
        internal const int PieceChars = 4000;
        internal const int MaxLines = 300;
        /// <summary>Three times the longest page of the help.</summary>
        internal const int MaxChars = 200000;
        /// <summary>How long after `help` its answer opens at its beginning. A page is two lines, and the list of all pages four.</summary>
        private const float AnswerSeconds = 5f;
        /// <summary>A page up or down leaves this much of the text in sight: a line, and what fades out at the top.</summary>
        private const float Overlap = TacSimLogRows.LineHeight + TacSimLogRows.Fade;
        /// <summary>How far back the line of a fight can stand when its frame comes. One second has a few such lines.</summary>
        private const int SideReach = 40;

        private static readonly Regex AsksForHelp = new Regex(@"^\s*\+?help(\s|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Tag = new Regex(@"<(/?)(b|i|size|color)(=[^<>]*)?>", RegexOptions.Compiled);

        private readonly RectTransform _view;
        private readonly RectTransform _content;
        private readonly GameObject _newBelow;
        private readonly Text _newBelowWord;
        private readonly List<(TacSimLogLine line, string shown)> _lines = new List<(TacSimLogLine, string)>();
        /// <summary>The rows of each line, once it was drawn. They keep their height, so that a search and a change of the tab measure nothing again.</summary>
        private readonly List<TacSimLogRow[]> _rowsOf = new List<TacSimLogRow[]>();
        private int _chars;
        /// <summary>What the player fetched of older lines. The log holds that much more, or it would drop just these.</summary>
        private int _fetchedLines;
        private int _fetchedChars;
        private ChatLogTab _tab = ChatLogTab.All;
        private string _query = string.Empty;
        private bool _inRoom = true;
        private int _newLines;
        private float _askedAt = float.NegativeInfinity;
        /// <summary>The height of what came since the player asked for help, and where that put the pane.</summary>
        private float _answerHeight;
        private float _answerPlace;

        /// <param name="scroll">A pane of <see cref="TacSimLogRows.AddPane"/>.</param>
        /// <param name="newBelow">The button that shows while lines wait below what the player reads. Its first text says how many.</param>
        /// <param name="measure">For the tests.</param>
        public TacSimCommsLog(ScrollRect scroll, Font font, Button newBelow, TacSimLogRows.Measure measure = null)
        {
            _view = scroll.viewport;
            _content = scroll.content;
            Rows = new TacSimLogRows(scroll, font, measure);
            _newBelow = newBelow.gameObject;
            _newBelowWord = newBelow.GetComponentInChildren<Text>(true);
            newBelow.onClick.AddListener(ToEnd);
            scroll.onValueChanged.AddListener(_ => { if (AtEnd) NewLines = 0; });
            Clear();
        }

        internal TacSimLogRows Rows { get; }
        public IReadOnlyList<(TacSimLogLine line, string shown)> Lines => _lines;
        /// <summary>How many lines the tab and the search let through.</summary>
        public int Matches { get; private set; }
        public int LinesInTab => _lines.Count(one => InTab(one.line.Tab));
        /// <summary>All that the tab and the search let through, also what is out of sight, or what stands there when that is nothing.</summary>
        public string Shown => Matches == 0 ? string.Join("\n", Rows.Rows.Select(row => row.Words))
            : string.Join("\n", _lines.Where(one => Passes(one.line)).Select(one => one.shown));
        internal bool AtEnd => Place > -4f;
        internal bool SaysNewBelow => _newLines > 0;
        /// <summary>The bar with the new lines came or went, so the pane has another height.</summary>
        internal event Action OnNewBelow;
        /// <summary>The distance from the end of the text to the lower edge of the pane, below zero.</summary>
        internal float Place => _content.anchoredPosition.y;

        /// <summary>How many lines came in below what the player reads.</summary>
        internal int NewLines
        {
            get => _newLines;
            private set
            {
                if (_newLines == value) return;
                bool changes = _newLines > 0 != value > 0;
                _newLines = value;
                if (_newBelowWord != null) _newBelowWord.text = value == 1 ? "1 new line below ↓" : $"{value} new lines below ↓";
                if (!changes) return;
                _newBelow.SetActive(value > 0);
                OnNewBelow?.Invoke();
            }
        }

        /// <summary>
        /// The number of the oldest speech in the log, or null. The numbers grow with each frame of a session, so where they fall
        /// another session ends, whose speech the server does not have any more.
        /// </summary>
        internal ulong? OldestSeq
        {
            get
            {
                ulong? oldest = null;
                foreach (ulong seq in SeqsOfThisSession()) oldest = seq;
                return oldest;
            }
        }

        internal bool HasSeq(ulong seq) => SeqsOfThisSession().Contains(seq);

        /// <summary>From the newest to the oldest.</summary>
        private IEnumerable<ulong> SeqsOfThisSession()
        {
            ulong last = ulong.MaxValue;
            for (int i = _lines.Count - 1; i >= 0; i--)
            {
                ulong seq = _lines[i].line.Seq;
                if (seq == 0) continue;
                if (seq >= last) yield break;
                yield return last = seq;
            }
        }

        /// <summary>Whether the player can use the ways out of the newest room. In a seat they are only words.</summary>
        internal bool InRoom
        {
            get => _inRoom;
            set
            {
                if (_inRoom == value) return;
                _inRoom = value;
                int room = NewestRoom();
                if (room >= 0) Rewrite(room);
            }
        }

        public void Clear()
        {
            _lines.Clear();
            _rowsOf.Clear();
            _chars = _fetchedLines = _fetchedChars = 0;
            _tab = ChatLogTab.All;
            _query = string.Empty;
            Matches = 0;
            _askedAt = float.NegativeInfinity;
            Rows.Set(Array.Empty<TacSimLogRow>());
            ToEnd();
        }

        public void Show(ChatLogTab tab, string query)
        {
            _tab = tab;
            _query = query;
            _askedAt = float.NegativeInfinity;
            Draw();
            ToEnd();
        }

        /// <returns>Whether speech that the server can send again left the log for it.</returns>
        public bool Append(in TacSimLogLine line)
        {
            var dated = line.Dated();
            int room = line.Source == LogSource.Room ? NewestRoom() : -1;
            _lines.Add((dated, dated.Markup));
            _rowsOf.Add(null);
            _chars += dated.Markup.Length;
            // The exits of the room that the player has left are only words now.
            if (room >= 0) Rewrite(room);
            if (Passes(dated))
            {
                bool answers = Time.unscaledTime - _askedAt < AnswerSeconds && Mathf.Abs(Place - _answerPlace) < 1f;
                bool follows = AtEnd;
                float before = Matches == 0 ? 0f : Rows.RowsHeight;
                if (Matches++ == 0) Rows.Set(Array.Empty<TacSimLogRow>());
                foreach (var row in RowsOf(_lines.Count - 1)) Rows.Add(row);
                float grew = Rows.RowsHeight - before;
                if (answers)
                {
                    // The command stays at the top of the pane, under what fades out there, and what it brings goes on below it.
                    _answerHeight += grew;
                    MoveTo(Mathf.Min(0f, _view.rect.height - _answerHeight - TacSimLogRows.Margin - TacSimLogRows.Fade + TacSimLogRows.Between));
                    _answerPlace = Place;
                }
                else if (follows) MoveTo(0f);
                else
                {
                    MoveTo(Place - grew);
                    NewLines++;
                }
            }
            return DropOldest();
        }

        /// <summary>Older lines, that the player asked for. What they read stays where it is.</summary>
        public void Prepend(IReadOnlyList<TacSimLogLine> older)
        {
            _lines.InsertRange(0, older.Select(line => (line, line.Markup)));
            _rowsOf.InsertRange(0, older.Select(_ => (TacSimLogRow[])null));
            int chars = older.Sum(line => line.Markup.Length);
            _chars += chars;
            _fetchedLines += older.Count;
            _fetchedChars += chars;
            Draw();
            MoveTo(Place);
        }

        /// <summary>
        /// The frame of a fight comes after the server's line about the same event, and only the frame says who was hit. Its
        /// words are the same to the letter, so they find the line. They are compared and not read.
        /// </summary>
        public void TakeSides(IEnumerable<(string plain, LogSide side)> events)
        {
            foreach (var (plain, side) in events)
            {
                if (side == LogSide.None || string.IsNullOrEmpty(plain)) continue;
                for (int i = _lines.Count - 1; i >= Math.Max(0, _lines.Count - SideReach); i--)
                {
                    var (line, shown) = _lines[i];
                    if (line.Source != LogSource.Fight || line.Side != LogSide.None || line.Plain != plain) continue;
                    var told = line.On(side);
                    bool passed = Passes(line);
                    _lines[i] = (told, told.Markup);
                    _chars += told.Markup.Length - shown.Length;
                    // A search can let the line through only now, and then it stands nowhere yet.
                    if (passed) Rewrite(i);
                    else if (Passes(told)) Redraw();
                    break;
                }
            }
        }

        private void Redraw()
        {
            bool follows = AtEnd;
            float before = Rows.RowsHeight;
            Draw();
            MoveTo(follows ? 0f : Place - (Rows.RowsHeight - before));
        }

        /// <summary>Draws one line again whose words are others now. The text that is read stays where it is.</summary>
        private void Rewrite(int at)
        {
            var old = _rowsOf[at];
            _rowsOf[at] = null;
            if (old == null || !Passes(_lines[at].line)) return;
            int first = Rows.Rows.Count;
            for (int i = _lines.Count - 1; i >= at; i--)
                if (Passes(_lines[i].line)) first -= i == at ? old.Length : _rowsOf[i]?.Length ?? 0;
            bool follows = AtEnd;
            // What is above the pane moves nothing in it, since all of it hangs from its lower end.
            bool above = Rows.TopOf(first) < Rows.Height + Place - _view.rect.height;
            float before = Rows.RowsHeight;
            Rows.Replace(first, old.Length, RowsOf(at));
            MoveTo(follows ? 0f : above ? Place : Place - (Rows.RowsHeight - before));
        }

        /// <summary>The player gives a command: they see its answer, and that to `help` from its first line.</summary>
        public void Sent(string command)
        {
            ToEnd();
            _askedAt = AsksForHelp.IsMatch(command) ? Time.unscaledTime : float.NegativeInfinity;
            _answerHeight = 0f;
            _answerPlace = 0f;
        }

        public void ToEnd()
        {
            MoveTo(0f);
            NewLines = 0;
        }

        /// <summary>One page up (-1) or down (1).</summary>
        public void Page(int down)
        {
            MoveTo(Place + down * Mathf.Max(TacSimLogRows.LineHeight, _view.rect.height - Overlap));
            if (AtEnd) NewLines = 0;
        }

        /// <summary>The lower edge of the pane went up by this much, for a row of buttons. The text that is read stays.</summary>
        public void BottomRose(float by)
        {
            if (by != 0f) MoveTo(AtEnd ? 0f : Place - by);
        }

        /// <summary>The pane got another size, or the screen another scale.</summary>
        internal void Follow()
        {
            if (Rows.Follow()) MoveTo(AtEnd ? 0f : Place);
        }

        internal bool WithTimes
        {
            get => Rows.WithTimes;
            set
            {
                Rows.WithTimes = value;
                MoveTo(AtEnd ? 0f : Place);
            }
        }

        private void MoveTo(float place)
        {
            float hidden = Mathf.Max(0f, _content.rect.height - _view.rect.height);
            _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, Mathf.Clamp(place, -hidden, 0f));
            Rows.Draw();
        }

        // ---- What passes --------------------------------------------------------------------------------------

        private bool InTab(ChatLogTab tab) => _tab == ChatLogTab.All || _tab == tab;

        private bool Passes(in TacSimLogLine line) => InTab(line.Tab) &&
            (_query.Length == 0 || Has(TacSimHudController.StripUnityRichTextTags(line.Markup)) || line.Exits != null && line.Exits.Any(exit => Has(TacSimExitWords.Plain(exit))));

        private bool Has(string words) => words.IndexOf(_query, StringComparison.OrdinalIgnoreCase) >= 0;

        private void Draw()
        {
            var rows = new List<TacSimLogRow>();
            Matches = 0;
            for (int i = 0; i < _lines.Count; i++)
            {
                if (!Passes(_lines[i].line)) continue;
                Matches++;
                rows.AddRange(RowsOf(i));
            }
            if (Matches == 0)
            {
                string says = _query.Length > 0 ? $"No matches for \"{MushProtocol.EscapeUnityRichText(_query)}\" in {_tab}."
                    : _tab == ChatLogTab.All ? "No entries yet." : $"No {_tab.ToString().ToLowerInvariant()} entries yet.";
                rows.Add(new TacSimLogRow($"<color={TacSimLogLine.MutedHex}>{says}</color>", string.Empty));
            }
            Rows.Set(rows);
        }

        private int NewestRoom() => _lines.FindLastIndex(one => one.line.Source == LogSource.Room);

        private TacSimLogRow[] RowsOf(int at)
        {
            if (_rowsOf[at] != null) return _rowsOf[at];
            var line = _lines[at].line;
            bool isCommand = line.Source == LogSource.Command;
            // The sign before a command is for the bug report. Here its letters say what it is.
            string words = isCommand ? MushProtocol.EscapeUnityRichText(line.Plain) : line.Markup;
            bool hasExits = line.Exits != null && line.Exits.Count > 0, asButtons = hasExits && _inRoom && at == NewestRoom();
            if (hasExits && !asButtons)
                words += $"\n<color={TacSimLogLine.MutedHex}>Exits: {MushProtocol.EscapeUnityRichText(string.Join(", ", line.Exits.Select(TacSimExitWords.Plain)))}</color>";
            var rows = Pieces(words, PieceChars).Select((piece, i) => new TacSimLogRow(piece, i == 0 ? line.Clock : string.Empty, isCommand, i > 0)).ToArray();
            if (asButtons) rows[rows.Length - 1].Exits = line.Exits;
            return _rowsOf[at] = rows;
        }

        /// <summary>The oldest lines leave the log.</summary>
        private bool DropOldest()
        {
            int drop = 0, rows = 0;
            bool speech = false;
            while (_lines.Count - drop > MaxLines + _fetchedLines || _chars > MaxChars + _fetchedChars && drop < _lines.Count - 1)
            {
                var (line, shown) = _lines[drop];
                _chars -= shown.Length;
                speech |= line.Seq > 0;
                if (Passes(line))
                {
                    Matches--;
                    rows += _rowsOf[drop]?.Length ?? 0;
                }
                drop++;
            }
            if (drop == 0) return false;
            _lines.RemoveRange(0, drop);
            _rowsOf.RemoveRange(0, drop);
            Rows.DropFirst(rows);
            MoveTo(Place);
            return speech;
        }

        /// <summary>
        /// A line in pieces that each fit in a block, cut at the end of a row or else between two words. A color or a bold
        /// face that is open at a cut ends there and goes on in the next piece.
        /// </summary>
        internal static IEnumerable<string> Pieces(string line, int most)
        {
            var open = new List<(string name, string tag)>();
            for (int at = 0; at < line.Length;)
            {
                string before = string.Concat(open.Select(one => one.tag));
                int end = line.Length, next = line.Length;
                // The tags that are put in at both ends need room too.
                int room = Math.Max(most / 2, most - 100 - before.Length);
                if (line.Length - at > room)
                {
                    end = line.LastIndexOf('\n', at + room, room);
                    if (end < 0) end = line.LastIndexOf(' ', at + room, room);
                    next = end + 1;
                    if (end < 0)
                    {
                        end = at + room;
                        int tag = line.LastIndexOf('<', end - 1, Math.Min(room - 1, 40));
                        if (tag > at && line.IndexOf('>', tag) >= end) end = tag;
                        else if (char.IsLowSurrogate(line[end])) end--;
                        next = end;
                    }
                }
                string piece = line.Substring(at, end - at);
                foreach (Match tag in Tag.Matches(piece))
                {
                    string name = tag.Groups[2].Value;
                    if (tag.Groups[1].Length == 0) open.Add((name, tag.Value));
                    else if (open.FindLastIndex(one => one.name == name) is int last && last >= 0) open.RemoveAt(last);
                }
                yield return before + piece + string.Concat(Enumerable.Reverse(open).Select(one => $"</{one.name}>"));
                at = next;
            }
        }
    }
}
