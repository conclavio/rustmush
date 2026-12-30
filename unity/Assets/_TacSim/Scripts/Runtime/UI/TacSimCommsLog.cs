using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The lines of the chat window, and the pane that shows them. A new line goes below the others, and the pane follows it
    /// only while the player is at the end. The text stands in blocks: one Text draws some 16,000 characters and no more, a
    /// page of the help has up to 62,000, and a new line measures and draws only the last block again.
    /// </summary>
    internal sealed class TacSimCommsLog
    {
        internal const int BlockChars = 4000;
        internal const int MaxLines = 300;
        /// <summary>Three times the longest page of the help.</summary>
        internal const int MaxChars = 200000;
        /// <summary>How long after `help` its answer opens at its beginning. A page is two lines, and the list of all pages four.</summary>
        private const float AnswerSeconds = 5f;
        /// <summary>A page up or down leaves this much of the text in sight.</summary>
        private const float Overlap = 30f;
        /// <summary>How far back the line of a fight can stand when its frame comes. One second has a few such lines.</summary>
        private const int SideReach = 40;

        private static readonly Regex AsksForHelp = new Regex(@"^\s*\+?help(\s|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Tag = new Regex(@"<(/?)(b|i|size|color)(=[^<>]*)?>", RegexOptions.Compiled);

        private sealed class Block
        {
            public Text Text;
            /// <summary>How many lines of the log begin in it.</summary>
            public int Begins;
        }

        /// <summary>
        /// A text whose width nobody asks for: the column gives each its own width. A Text remembers one measure, and a
        /// column that asks for its width and then its height makes it lay out all its words twice, at every new line and
        /// in every block. Asked only for the height, a block that did not change answers from memory.
        /// </summary>
        internal sealed class BlockText : Text
        {
            public override float preferredWidth => 0f;
        }

        private readonly Font _font;
        private readonly ScrollRect _scroll;
        private readonly RectTransform _view;
        private readonly RectTransform _content;
        private readonly GameObject _newBelow;
        /// <summary>Each line with its text as it is drawn, so that a search and a change of the tab write no line again.</summary>
        private readonly List<(TacSimLogLine line, string shown)> _lines = new List<(TacSimLogLine, string)>();
        private readonly List<Block> _blocks = new List<Block>();
        private int _chars;
        /// <summary>What the player fetched of older lines. The log holds that much more, or it would drop just these.</summary>
        private int _fetchedLines;
        private int _fetchedChars;
        private ChatLogTab _tab = ChatLogTab.All;
        private string _query = string.Empty;
        /// <summary>Lines that the log has dropped and that the first block still shows.</summary>
        private int _dropped;
        private float _askedAt = float.NegativeInfinity;
        /// <summary>The height of what came since the player asked for help, and where that put the pane.</summary>
        private float _answerHeight;
        private float _answerPlace;

        /// <param name="newBelow">The button that shows while lines wait below what the player reads.</param>
        public TacSimCommsLog(ScrollRect scroll, RectTransform content, Font font, Button newBelow)
        {
            _scroll = scroll;
            _view = scroll.viewport;
            _content = content;
            _font = font;
            // The text hangs from its lower end, so that a line which the log drops at the top moves nothing.
            content.anchorMin = Vector2.zero;
            content.anchorMax = new Vector2(1f, 0f);
            content.pivot = new Vector2(0.5f, 0f);
            _newBelow = newBelow.gameObject;
            newBelow.onClick.AddListener(ToEnd);
            scroll.onValueChanged.AddListener(_ => { if (AtEnd) _newBelow.SetActive(false); });
            Clear();
        }

        public IReadOnlyList<(TacSimLogLine line, string shown)> Lines => _lines;
        /// <summary>How many lines the tab and the search let through.</summary>
        public int Matches { get; private set; }
        public int LinesInTab => _lines.Count(one => InTab(one.line.Tab));
        public string Shown => string.Join("\n", _blocks.Select(block => block.Text.text));
        internal IEnumerable<Text> Blocks => _blocks.Select(block => block.Text);
        internal bool AtEnd => Place > -4f;
        internal bool SaysNewBelow => _newBelow.activeSelf;
        /// <summary>The distance from the end of the text to the lower edge of the pane, below zero.</summary>
        internal float Place => _content.anchoredPosition.y;

        public void Clear()
        {
            _lines.Clear();
            _chars = _fetchedLines = _fetchedChars = 0;
            _tab = ChatLogTab.All;
            _query = string.Empty;
            Matches = 0;
            _askedAt = float.NegativeInfinity;
            Empty();
            AddBlock();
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

        public void Append(in TacSimLogLine line, bool withTime = false)
        {
            string shown = Drawn(line, withTime);
            _lines.Add((line, shown));
            _chars += shown.Length;
            if (Passes(line, shown))
            {
                bool answers = Time.unscaledTime - _askedAt < AnswerSeconds && Mathf.Abs(Place - _answerPlace) < 1f;
                bool follows = AtEnd;
                float before = Matches == 0 ? 0f : _content.rect.height;
                if (Matches++ == 0) Empty();
                Write(shown);
                LayoutRebuilder.ForceRebuildLayoutImmediate(_content);
                float grew = _content.rect.height - before;
                if (answers)
                {
                    // The command stays at the top of the pane, and what it brings goes on below it.
                    _answerHeight += grew;
                    MoveTo(Mathf.Min(0f, _view.rect.height - _answerHeight));
                    _answerPlace = Place;
                }
                else if (follows) MoveTo(0f);
                else
                {
                    MoveTo(Place - grew);
                    _newBelow.SetActive(true);
                }
            }
            DropOldest();
        }

        /// <summary>Older lines, that the player asked for. What they read stays where it is.</summary>
        public void Prepend(IReadOnlyList<TacSimLogLine> older, bool withTime = false)
        {
            _lines.InsertRange(0, older.Select(line => (line, Drawn(line, withTime))).ToList());
            int chars = _lines.Take(older.Count).Sum(one => one.shown.Length);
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
            bool follows = AtEnd, changed = false;
            float before = _content.rect.height;
            foreach (var (plain, side) in events)
            {
                if (side == LogSide.None || string.IsNullOrEmpty(plain)) continue;
                for (int i = _lines.Count - 1; i >= Math.Max(0, _lines.Count - SideReach); i--)
                {
                    var (line, shown) = _lines[i];
                    if (line.Source != LogSource.Fight || line.Side != LogSide.None || line.Plain != plain) continue;
                    var told = line.On(side);
                    string now = shown.Substring(0, shown.Length - line.Markup.Length) + told.Markup;
                    _lines[i] = (told, now);
                    _chars += now.Length - shown.Length;
                    // A search can let the line through only now, and then it stands nowhere yet.
                    if (!InTab(line.Tab)) break;
                    if (_query.Length > 0) Draw();
                    else Rewrite(shown, now);
                    changed = true;
                    break;
                }
            }
            if (!changed) return;
            LayoutRebuilder.ForceRebuildLayoutImmediate(_content);
            MoveTo(follows ? 0f : Place - (_content.rect.height - before));
        }

        /// <summary>Puts a line in the place of another in the last blocks. The others are not measured again.</summary>
        private void Rewrite(string line, string now)
        {
            for (int i = _blocks.Count - 1; i >= 0; i--)
            {
                string text = _blocks[i].Text.text;
                for (int at = text.LastIndexOf(line, StringComparison.Ordinal); at >= 0; at = at == 0 ? -1 : text.LastIndexOf(line, at - 1, StringComparison.Ordinal))
                {
                    int end = at + line.Length;
                    if (at > 0 && text[at - 1] != '\n' || end < text.Length && text[end] != '\n') continue;
                    _blocks[i].Text.text = text.Substring(0, at) + now + text.Substring(end);
                    return;
                }
            }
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
            _newBelow.SetActive(false);
        }

        /// <summary>One page up (-1) or down (1).</summary>
        public void Page(int down)
        {
            MoveTo(Place + down * (_view.rect.height - Overlap));
            if (AtEnd) _newBelow.SetActive(false);
        }

        /// <summary>The lower edge of the pane went up by this much, for a row of buttons. The text that is read stays.</summary>
        public void BottomRose(float by)
        {
            if (!AtEnd) MoveTo(Place - by);
        }

        private void MoveTo(float place)
        {
            float hidden = Mathf.Max(0f, _content.rect.height - _view.rect.height);
            _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, Mathf.Clamp(place, -hidden, 0f));
        }

        private bool InTab(ChatLogTab tab) => _tab == ChatLogTab.All || _tab == tab;

        private static string Drawn(in TacSimLogLine line, bool withTime) => withTime ? line.TimeMark + line.Markup : line.Markup;

        private bool Passes(in TacSimLogLine line, string shown) => InTab(line.Tab) &&
            (_query.Length == 0 || TacSimHudController.StripUnityRichTextTags(shown).IndexOf(_query, StringComparison.OrdinalIgnoreCase) >= 0);

        private void Draw()
        {
            Empty();
            Matches = 0;
            foreach (var (line, shown) in _lines)
            {
                if (!Passes(line, shown)) continue;
                Matches++;
                Write(shown);
            }
            if (Matches == 0)
                AddBlock().Text.text = _query.Length > 0
                    ? $"<color={TacSimLogLine.MutedHex}>No matches for \"{Net.MushProtocol.EscapeUnityRichText(_query)}\" in {_tab}.</color>"
                    : $"<color={TacSimLogLine.MutedHex}>No {_tab.ToString().ToLowerInvariant()} entries yet.</color>";
            LayoutRebuilder.ForceRebuildLayoutImmediate(_content);
        }

        private void Write(string line)
        {
            bool begins = true;
            foreach (string piece in Pieces(line, BlockChars))
            {
                var block = _blocks.Count > 0 ? _blocks[_blocks.Count - 1] : AddBlock();
                if (block.Text.text.Length > 0 && block.Text.text.Length + piece.Length >= BlockChars) block = AddBlock();
                block.Text.text = block.Text.text.Length == 0 ? piece : block.Text.text + "\n" + piece;
                if (begins) block.Begins++;
                begins = false;
            }
        }

        /// <summary>The oldest lines leave the log, and a block leaves the pane when none of its lines is left.</summary>
        private void DropOldest()
        {
            int drop = 0;
            while (_lines.Count - drop > MaxLines + _fetchedLines || _chars > MaxChars + _fetchedChars && drop < _lines.Count - 1)
            {
                var (line, shown) = _lines[drop++];
                _chars -= shown.Length;
                if (!Passes(line, shown)) continue;
                Matches--;
                _dropped++;
            }
            if (drop == 0) return;
            _lines.RemoveRange(0, drop);
            bool left = false;
            while (_blocks.Count > 1 && _dropped >= _blocks[0].Begins)
            {
                _dropped -= _blocks[0].Begins;
                UnityEngine.Object.DestroyImmediate(_blocks[0].Text.gameObject);
                _blocks.RemoveAt(0);
                left = true;
            }
            if (!left) return;
            LayoutRebuilder.ForceRebuildLayoutImmediate(_content);
            MoveTo(Place);
        }

        private void Empty()
        {
            foreach (var block in _blocks) UnityEngine.Object.DestroyImmediate(block.Text.gameObject);
            _blocks.Clear();
            _dropped = 0;
        }

        private Block AddBlock()
        {
            var text = new GameObject("Text", typeof(RectTransform), typeof(BlockText)).GetComponent<BlockText>();
            text.transform.SetParent(_content, false);
            text.font = _font;
            text.fontSize = 13;
            // The lines of Plex are higher than those that the pane was made for.
            if (_font != null && _font == TacSimFonts.Of(TacSimFace.Body)) text.lineSpacing = TacSimFonts.BuiltInLine / TacSimFonts.PlexLine;
            text.color = TacSimLogLine.TextColor;
            text.raycastTarget = false;
            TacSimEconomyPanels.LetGrow(text);
            var block = new Block { Text = text };
            _blocks.Add(block);
            return block;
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
