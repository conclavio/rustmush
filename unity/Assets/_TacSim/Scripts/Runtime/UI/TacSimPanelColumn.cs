using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>How the words of a paragraph look.</summary>
    internal enum TacSimPanelInk
    {
        /// <summary>What a person or a quest says at its start.</summary>
        Body,
        /// <summary>The text of a thing.</summary>
        Plain,
        /// <summary>The same, less important.</summary>
        Muted,
        Small,
        /// <summary>A talk: what the player asked, with a sign before it.</summary>
        Asked,
        /// <summary>A talk: what the person says. Their name is the lead.</summary>
        Said,
        /// <summary>A talk: the person is still thinking.</summary>
        Waiting
    }

    internal enum TacSimPanelTone { Done, Note, Trouble }

    internal enum TacSimActRow
    {
        /// <summary>All of the same width.</summary>
        Even,
        /// <summary>The first takes what the others leave, and they are as wide as their words.</summary>
        FirstWide
    }

    /// <summary>The quest of a person as one row, with its button.</summary>
    internal sealed class TacSimPanelQuest
    {
        /// <summary><see cref="Ready"/> says how far it is, such as "Ready to hand in" or what is short.</summary>
        public string Id, Title, Line, Ready;
        public TacSimMark Mark;
        public bool IsReadyShort;
        /// <summary>Opens its page. <see cref="Next"/> is the one next act beside that, or null.</summary>
        public TacSimAct Open, Next;
    }

    /// <summary>
    /// The blocks of a side panel, from top to bottom. The owner writes all of them anew at each draw. The objects are kept and used
    /// again by their kind and order, and a button by the id of its act, so that it stays the same one under the mouse. In a column that
    /// grows up from its lower edge what a press brings stands over its row and the reason why an act is off under it, so that no button
    /// leaves the pointer by its own press.
    /// </summary>
    internal sealed class TacSimPanelColumn
    {
        /// <summary>From the lines of the panel to the words, and the width between: of the words, and from line to line.</summary>
        internal const float Side = 20f, Inner = TacSimSidePanel.Inner, Whole = Inner + 2f * Side;
        private const float Pad = 12f, UnderLabel = 6f, LineGap = 6f, AtFoot = 16f;
        /// <summary>Between two buttons.</summary>
        internal const float Between = 8f;

        private readonly RectTransform _blocks, _acts;
        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly bool _growsUp;
        private readonly float _gap;
        private readonly Dictionary<(Type, int), List<Block>> _pools = new Dictionary<(Type, int), List<Block>>();
        private readonly Dictionary<(Type, int), int> _used = new Dictionary<(Type, int), int>();
        private readonly List<Block> _standing = new List<Block>();
        private readonly List<TacSimKitLine> _lines = new List<TacSimKitLine>();
        private int _linesUsed;
        private readonly List<ActView> _views = new List<ActView>();
        private readonly HashSet<RectTransform> _parts = new HashSet<RectTransform>();
        private float _extra;
        private TacSimLinesOf _linesOf;

        private sealed class ActView
        {
            public TacSimKitButton Button;
            public float High;
            public bool Half;
            public string Id;
            public TacSimAct Act;
            public float Top, Left, Wide;
        }

        /// <param name="growsUp">It stands on its lower edge: the acts of a talk, and the foot.</param>
        internal TacSimPanelColumn(Transform content, Font font, TacSimKitDesk desk, bool growsUp)
        {
            _font = font;
            _desk = desk;
            _growsUp = growsUp;
            _gap = growsUp ? Between : 10f;
            // The buttons lie over the boxes that they stand in.
            _blocks = Layer("Blocks");
            _acts = Layer("Acts");

            RectTransform Layer(string name)
            {
                var layer = TacSimBarParts.Box(content, name);
                layer.anchorMin = layer.anchorMax = layer.pivot = Vector2.up;
                layer.anchoredPosition = Vector2.zero;
                layer.sizeDelta = Vector2.zero;
                return layer;
            }
        }

        /// <summary>The width of a part that does not go to the edges.</summary>
        internal float Width => Inner;

        // ---- The blocks ---------------------------------------------------------------------------------------

        /// <param name="lead">Bold words in front, plain, such as the name of the one who speaks.</param>
        /// <param name="isMarkup">The words are rich text, as the log gets them.</param>
        internal void Words(string words, TacSimPanelInk ink = TacSimPanelInk.Body, string lead = null, bool isMarkup = false)
        {
            if (string.IsNullOrEmpty(words) && string.IsNullOrEmpty(lead)) return;
            Take((int)ink, () => new WordsBlock(this, ink)).Set(words ?? string.Empty, lead, isMarkup);
        }

        /// <summary>A message from edge to edge. Its mark tells how it is meant.</summary>
        internal void Band(TacSimPanelTone tone, string words) => Take((int)tone, () => new BandBlock(this, tone)).Words = words ?? string.Empty;

        /// <summary>The caption of a group. It is written in capitals.</summary>
        internal void Label(string words) => Take(0, () => new LabelBlock(this)).Words = (words ?? string.Empty).ToUpperInvariant();

        /// <summary>A name at the left and a value at the right, a row each. A value that has no room beside its name goes under it.</summary>
        internal void Amounts(IReadOnlyList<(string Name, string Value, bool IsFigure, Color? Ink)> rows, bool inCard = false)
        {
            if (rows == null || rows.Count == 0) return;
            Take(inCard ? 1 : 0, () => new AmountsBlock(this, inCard)).Rows = rows;
        }

        internal void Quest(TacSimPanelQuest quest)
        {
            if (quest == null) return;
            var block = Take(0, () => new QuestBlock(this));
            block.Quest = quest;
            block.Acts.Clear();
            block.Acts.AddRange(new[] { quest.Open, quest.Next }.Where(act => act != null && act.Offered));
        }

        /// <summary>
        /// Buttons beside each other. One that is not offered has no button, and one alone takes the whole width. Where a name does not
        /// fit, they stand under each other, uncut.
        /// </summary>
        internal void Acts(TacSimActRow row, float height, params TacSimAct[] acts)
        {
            var offered = acts.Where(act => act != null && act.Offered).ToList();
            if (offered.Count == 0) return;
            var block = Take(0, () => new ActsBlock(this));
            block.Row = row;
            block.High = height;
            block.Acts.Clear();
            block.Acts.AddRange(offered);
        }

        /// <summary>A line of the kit with a rule at its left: a refusal of the server, or a reason.</summary>
        internal void Line(string plain, TacSimKitLine.Tone tone)
        {
            if (!string.IsNullOrEmpty(plain)) Take(0, () => new LineBlock(this)).Set(plain, tone);
        }

        /// <summary>
        /// A part that only its owner has. The column puts it in place, gives it its width, and switches it off when it is not put again.
        /// </summary>
        /// <param name="toEdges">It is <see cref="Whole"/> wide, and stands on the one before it without a gap when that goes to the edges too.</param>
        internal void Put(RectTransform part, float height, bool toEdges = false)
        {
            if (part == null) return;
            var block = Take(0, () => new PartBlock(this));
            block.Part = part;
            block.High = height;
            block.IsWide = toEdges;
            _parts.Add(part);
        }

        /// <summary>A thin line between two groups.</summary>
        internal void Rule() => Take(0, () => new RuleBlock(this));

        /// <summary>So much more air before the next block.</summary>
        internal void Gap(float units) => _extra += units;

        private T Take<T>(int kind, Func<T> make) where T : Block
        {
            var key = (typeof(T), kind);
            if (!_pools.TryGetValue(key, out var pool)) _pools.Add(key, pool = new List<Block>());
            _used.TryGetValue(key, out int at);
            if (at == pool.Count) pool.Add(make());
            _used[key] = at + 1;
            var block = (T)pool[at];
            block.Extra = _extra;
            _extra = 0f;
            _standing.Add(block);
            return block;
        }

        // ---- What the panel asks of it ------------------------------------------------------------------------

        /// <summary>Before the owner writes the blocks.</summary>
        internal void Begin()
        {
            _standing.Clear();
            _used.Clear();
            _extra = 0f;
        }

        internal bool IsEmpty => _standing.Count == 0;

        /// <summary>Whether an act stands here that sends something.</summary>
        internal bool Sends => ActsHere.Any(act => act.Local == null);

        private IEnumerable<TacSimAct> ActsHere => _standing.SelectMany(block => block.Acts);

        /// <summary>After the owner has written them: gives each act its button, and puts all of it in place.</summary>
        /// <param name="why">Why nothing can be sent now, which stands on top, or null.</param>
        /// <param name="isLast">Nothing stands under it in the panel.</param>
        /// <returns>The height of all of it, and 0 when there is nothing.</returns>
        internal float End(TacSimLinesOf linesOf, string why = null, bool isLast = false)
        {
            _linesOf = linesOf;
            _linesUsed = 0;
            if (why != null)
            {
                Line(why, TacSimKitLine.Tone.Reason);
                var said = _standing[_standing.Count - 1];
                _standing.RemoveAt(_standing.Count - 1);
                _standing.Insert(0, said);
            }
            GiveButtons();
            Armed = null;

            float y = 0f;
            Block before = null;
            bool inGroup = false;
            foreach (var block in _standing)
            {
                y += block.Extra + GapBetween(before, block, inGroup);
                if (block is LabelBlock) inGroup = _growsUp;
                else if (block is RuleBlock || block.ToEdges) inGroup = false;
                y += block.Lay(y);
                before = block;
            }
            if (before != null && !before.ToEdges) y += isLast ? AtFoot : Pad;

            foreach (var pair in _pools)
            {
                _used.TryGetValue(pair.Key, out int used);
                for (int i = 0; i < pair.Value.Count; i++) pair.Value[i].Show(i < used);
            }
            var put = _standing.OfType<PartBlock>().Select(block => block.Part).ToList();
            _parts.RemoveWhere(part =>
            {
                if (part == null) return true;
                if (put.Contains(part)) return false;
                // Its owner can have put it in another column by now.
                if (part.parent == _blocks) part.gameObject.SetActive(false);
                return true;
            });
            for (int i = _linesUsed; i < _lines.Count; i++) _lines[i].Show(null, TacSimKitLine.Tone.Quiet, 0f);
            return y;
        }

        private float GapBetween(Block before, Block block, bool inGroup)
        {
            if (before == null) return block.ToEdges ? 0f : Pad;
            if (before.ToEdges || block.ToEdges) return before.ToEdges && block.ToEdges ? 0f : Pad;
            if (before is LabelBlock) return UnderLabel;
            return inGroup && !(block is LabelBlock) ? UnderLabel : _gap;
        }

        /// <summary>A button stays with its act, so that whoever holds the mouse on it still does when a row before it goes.</summary>
        private void GiveButtons()
        {
            foreach (var view in _views) view.Act = null;
            ActView Free(float high, bool half, Predicate<ActView> also) => _views.Find(view => view.Act == null && view.High == high && view.Half == half && also(view));
            foreach (var block in _standing)
            {
                block.Buttons.Clear();
                foreach (var act in block.Acts)
                {
                    var (high, half) = block.SizeOf(act);
                    var same = Free(high, half, view => view.Id == IdOf(act));
                    if (same != null) same.Act = act;
                    block.Buttons.Add(same);
                }
            }
            foreach (var block in _standing)
                for (int i = 0; i < block.Acts.Count; i++)
                {
                    if (block.Buttons[i] != null) continue;
                    var (high, half) = block.SizeOf(block.Acts[i]);
                    var view = Free(high, half, _ => true);
                    if (view == null) _views.Add(view = new ActView { Button = new TacSimKitButton(_acts, "PanelAct", _font, _desk, high, ownLine: false, half: half) { Fills = true }, High = high, Half = half });
                    view.Act = block.Acts[i];
                    view.Id = IdOf(view.Act);
                    block.Buttons[i] = view;
                }
            foreach (var view in _views)
                if (view.Act == null)
                {
                    view.Id = null;
                    view.Button.Show(null);
                }
        }

        private static string IdOf(TacSimAct act) => act.Id ?? act.Label;

        /// <summary>The act that waits for its second press, with the place of its row and its line, or null.</summary>
        internal (string Id, float Top, float Height)? Armed { get; private set; }

        /// <summary>Where the button of each act stands: how far down, and from where to where.</summary>
        internal IEnumerable<(string Id, float Top, float Left, float Right)> Places =>
            _views.Where(view => view.Act != null).Select(view => (view.Id, view.Top, view.Left, view.Left + view.Wide))
                .Concat(_standing.OfType<PartBlock>().SelectMany(block => block.Places()));

        /// <summary>What stands here, a line each, without markup.</summary>
        internal void Say(List<string> into)
        {
            foreach (var block in _standing) block.Say(into);
        }

        /// <summary>The buttons with the whole label of each.</summary>
        internal IEnumerable<(string Label, Button Button)> Labeled()
        {
            foreach (var block in _standing)
            {
                foreach (var view in block.Buttons) yield return (view.Act.Label ?? string.Empty, view.Button.Button);
                if (!(block is PartBlock part)) continue;
                foreach (var button in part.Part.GetComponentsInChildren<Button>(false))
                {
                    var touch = button.GetComponent<TacSimKitTouch>();
                    yield return (touch != null && touch.On != null ? touch.On.Label : button.GetComponentInChildren<Text>(true)?.text ?? string.Empty, button);
                }
            }
        }

        /// <summary>The fields that their owner has put here.</summary>
        internal IEnumerable<TacSimKitField> Fields =>
            _standing.OfType<PartBlock>().Where(block => block.Part != null).SelectMany(block => block.Part.GetComponentsInChildren<TacSimKitFieldTag>(false)).Select(tag => tag.Field);

        // ---- What they are made of ----------------------------------------------------------------------------

        /// <summary>Puts a part so far from the upper left corner of what it is in, and writes nothing when it is there.</summary>
        internal static void Stand(RectTransform part, float x, float y, float width, float height)
        {
            if (part.anchorMin == Vector2.up && part.anchorMax == Vector2.up && part.sizeDelta == new Vector2(width, height) &&
                part.offsetMin == new Vector2(x, -y - height) && part.offsetMax == new Vector2(x + width, -y)) return;
            TacSimKitWords.Stand(part, x, y, width, height);
        }

        internal static Image Hairline(Transform parent, Color? ink = null)
        {
            var line = TacSimBarParts.Box(parent, "Rule").gameObject.AddComponent<Image>();
            line.color = ink ?? TacSimPalette.Hairline;
            line.raycastTarget = false;
            return line;
        }

        private static RectTransform Frame(Transform parent, string name, Color fill, Color line)
        {
            var frame = TacSimLogPanel.Framed(parent, name, 4f, fill, line);
            frame.GetComponent<Image>().raycastTarget = false;
            return frame;
        }

        /// <summary>A line of the kit under or over a row.</summary>
        private float LayLine(string says, TacSimKitLine.Tone tone, float y)
        {
            if (_linesUsed == _lines.Count) _lines.Add(new TacSimKitLine(_blocks, _font));
            var line = _lines[_linesUsed++];
            float height = line.Show(says, tone, Inner);
            line.Root.anchoredPosition = new Vector2(Side, -y);
            return height;
        }

        private abstract class Block
        {
            protected readonly TacSimPanelColumn On;
            protected readonly RectTransform Root;
            public float Extra;
            public readonly List<TacSimAct> Acts = new List<TacSimAct>();
            public readonly List<ActView> Buttons = new List<ActView>();

            protected Block(TacSimPanelColumn on, string name)
            {
                On = on;
                if (name == null) return;
                Root = TacSimBarParts.Box(on._blocks, name);
                Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            }

            public virtual bool ToEdges => false;
            /// <returns>The height.</returns>
            public abstract float Lay(float y);
            public abstract void Say(List<string> into);
            public virtual (float High, bool IsHalf) SizeOf(TacSimAct act) => (TacSimKitButton.Wide, false);
            public virtual void Show(bool isOn)
            {
                if (Root != null && Root.gameObject.activeSelf != isOn) Root.gameObject.SetActive(isOn);
            }

            /// <summary>The lines of these buttons, which stand in one row: what the press brings, and why one is off.</summary>
            protected (List<string> Deeds, List<string> Reasons) LinesOf(IReadOnlyList<ActView> row)
            {
                var deeds = new List<string>();
                var why = new List<(string Label, string Says)>();
                foreach (var view in row)
                {
                    string says = view.Button.Line;
                    if (says.Length == 0) continue;
                    if (view.Button.State == TacSimKitState.Armed) deeds.Add(says);
                    else if (says != On._desk.WhyNot) why.Add((view.Act.Label, says));
                }
                // With two of them nobody could tell which one is meant.
                var reasons = why.GroupBy(one => one.Says)
                    .Select(same => why.Select(one => one.Says).Distinct().Count() < 2 ? same.Key : $"{string.Join(", ", same.Select(one => one.Label))}: {same.Key}").ToList();
                return (deeds, reasons);
            }

            /// <summary>Puts buttons side by side, with the lines that belong to them.</summary>
            /// <returns>The height of all of it.</returns>
            protected float LayRow(IReadOnlyList<ActView> row, IReadOnlyList<float> widths, float high, float x, float y)
            {
                for (int i = 0; i < row.Count; i++)
                {
                    row[i].Button.Show(row[i].Act);
                    row[i].Button.LayOut(widths[i]);
                }
                var (deeds, reasons) = LinesOf(row);
                float top = y;
                if (On._growsUp)
                    foreach (string deed in deeds) y += On.LayLine(deed, TacSimKitLine.Tone.Deed, y) + LineGap;
                for (int i = 0; i < row.Count; i++)
                {
                    Place(row[i], x, y, widths[i]);
                    x += widths[i] + Between;
                }
                y += high;
                if (!On._growsUp)
                    foreach (string deed in deeds) y += LineGap + On.LayLine(deed, TacSimKitLine.Tone.Deed, y + LineGap);
                foreach (string reason in reasons) y += LineGap + On.LayLine(reason, TacSimKitLine.Tone.Reason, y + LineGap);
                if (row.FirstOrDefault(view => view.Button.State == TacSimKitState.Armed) is { } armed) On.Armed = (armed.Id, top, y - top);
                return y - top;
            }

            protected static void Place(ActView view, float x, float y, float wide)
            {
                view.Top = y;
                view.Left = x;
                view.Wide = wide;
                var at = new Vector2(x, -y);
                if (view.Button.Root.anchoredPosition != at) view.Button.Root.anchoredPosition = at;
            }

            protected void SayActs(List<string> into, IReadOnlyList<ActView> row)
            {
                into.AddRange(row.Select(view => view.Button.Says).Where(says => says.Length > 0));
                var (deeds, reasons) = LinesOf(row);
                into.AddRange(deeds);
                into.AddRange(reasons);
            }
        }

        private sealed class WordsBlock : Block
        {
            private readonly TacSimPanelInk _ink;
            private readonly Color _color;
            private readonly TacSimPanelText _text;
            private readonly TacSimPanelText _sign;
            private string _plain;

            public WordsBlock(TacSimPanelColumn on, TacSimPanelInk ink) : base(on, "Words")
            {
                _ink = ink;
                _color = ink switch
                {
                    TacSimPanelInk.Plain => TacSimPalette.LogBody,
                    TacSimPanelInk.Asked => TacSimPalette.CyanLight,
                    TacSimPanelInk.Said => TacSimPalette.Text,
                    TacSimPanelInk.Body => TacSimPalette.TextSecondary,
                    _ => TacSimPalette.TextMuted,
                };
                bool small = ink == TacSimPanelInk.Small;
                _text = new TacSimPanelText(Root, on._font, small ? 13 : 14, small ? 19f : 21f, ink == TacSimPanelInk.Waiting ? TacSimFace.Slanted : TacSimFace.Body, _color, isMarkup: true);
                if (ink == TacSimPanelInk.Waiting && TacSimFonts.Of(TacSimFace.Slanted) == null) _text.Text.fontStyle = FontStyle.Italic;
                if (ink == TacSimPanelInk.Asked) _sign = new TacSimPanelText(Root, on._font, 14, 21f, TacSimFace.Code, _color);
            }

            public void Set(string words, string lead, bool isMarkup)
            {
                _plain = isMarkup ? TacSimButtonWords.Plain(words) : words;
                if (!string.IsNullOrEmpty(lead)) _plain = _plain.Length == 0 ? lead : $"{lead} {_plain}";
                bool styled = isMarkup || !string.IsNullOrEmpty(lead);
                // Without markup the words stand as they are, also those with a bracket in them.
                _text.Text.supportRichText = styled;
                string body = !styled || isMarkup ? words : MushProtocol.EscapeUnityRichText(words);
                if (!string.IsNullOrEmpty(lead))
                {
                    string bold = $"<b>{MushProtocol.EscapeUnityRichText(lead)}</b>";
                    if (_ink == TacSimPanelInk.Small) bold = $"<color=#C3CEDB>{bold}</color>";
                    body = body.Length == 0 ? bold : $"{bold} {body}";
                }
                _text.Say(body, _color);
                _sign?.Say(">", _color);
            }

            public override float Lay(float y)
            {
                float left = 0f;
                if (_sign != null)
                {
                    left = _sign.Width + 6f;
                    _sign.LayOutLine(0f, 0f);
                }
                float height = _text.LayOut(left, 0f, Inner - left, On._linesOf);
                Stand(Root, Side, y, Inner, height);
                return height;
            }

            public override void Say(List<string> into) => into.Add(_sign != null ? $"> {_plain}" : _plain);
        }

        private sealed class BandBlock : Block
        {
            private const float MarkSize = 16f, MarkGap = 10f, Air = 10f;
            private readonly bool _marked;
            private readonly TacSimPanelText _text;
            private readonly Image _rule;
            public string Words = string.Empty;

            public BandBlock(TacSimPanelColumn on, TacSimPanelTone tone) : base(on, "Band")
            {
                var fill = Root.gameObject.AddComponent<Image>();
                fill.raycastTarget = false;
                fill.color = tone switch
                {
                    TacSimPanelTone.Done => TacSimPalette.OnPanel(TacSimPalette.Green, 0.10f),
                    TacSimPanelTone.Trouble => TacSimPalette.HostileFill,
                    _ => TacSimPalette.Raised(0.07f),
                };
                _marked = tone != TacSimPanelTone.Note;
                if (tone == TacSimPanelTone.Done)
                {
                    var disc = TacSimPanelShapes.Put(Root, TacSimPanelShape.Disc, MarkSize, TacSimPalette.Green);
                    Stand(disc.rectTransform, Side, Air + 2f, MarkSize, MarkSize);
                    TacSimPanelShapes.Put(disc.transform, TacSimPanelShape.Check, MarkSize, TacSimPalette.OnGreen);
                }
                else if (_marked)
                {
                    var cross = TacSimBarParts.Box(Root, "Cross").gameObject.AddComponent<Image>();
                    cross.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Cross);
                    cross.color = TacSimPalette.Red;
                    cross.raycastTarget = false;
                    Stand(cross.rectTransform, Side + 2f, Air + 4f, MarkSize - 4f, MarkSize - 4f);
                }
                _text = new TacSimPanelText(Root, on._font, 13, 19f, TacSimFace.Body, TacSimPalette.LogBody);
                _rule = Hairline(Root);
            }

            public override bool ToEdges => true;

            public override float Lay(float y)
            {
                float left = Side + (_marked ? MarkSize + MarkGap : 0f);
                _text.Say(Words, TacSimPalette.LogBody);
                float height = Air + _text.LayOut(left, Air, Whole - Side - left, On._linesOf) + Air + 1f;
                Stand(_rule.rectTransform, 0f, height - 1f, Whole, 1f);
                Stand(Root, 0f, y, Whole, height);
                return height;
            }

            public override void Say(List<string> into) => into.Add(Words);
        }

        private sealed class LabelBlock : Block
        {
            private readonly TacSimPanelText _text;
            public string Words = string.Empty;

            public LabelBlock(TacSimPanelColumn on) : base(on, "Label") => _text = new TacSimPanelText(Root, on._font, 11, 15f, TacSimFace.Label, TacSimPalette.TextOff);

            public override float Lay(float y)
            {
                _text.Say(Words, TacSimPalette.TextOff);
                float height = _text.LayOut(0f, 0f, Inner, On._linesOf);
                Stand(Root, Side, y, Inner, height);
                return height;
            }

            public override void Say(List<string> into) => into.Add(Words);
        }

        private sealed class AmountsBlock : Block
        {
            private const float Gap = 16f;
            private sealed class Row
            {
                public TacSimPanelText Name, Words, Figure;
                public Image Rule;
            }

            private readonly bool _inCard;
            private readonly RectTransform _card;
            private readonly Image _last;
            private readonly List<Row> _rows = new List<Row>();
            public IReadOnlyList<(string Name, string Value, bool IsFigure, Color? Ink)> Rows;

            public AmountsBlock(TacSimPanelColumn on, bool inCard) : base(on, inCard ? "AmountCard" : "Amounts")
            {
                _inCard = inCard;
                if (inCard) _card = Frame(Root, "Card", TacSimPalette.Raised(0.07f), new Color(0f, 0f, 0f, 0f));
                else _last = Hairline(Root);
            }

            public override float Lay(float y)
            {
                float side = _inCard ? 14f : 0f, width = Inner - 2f * side, line = _inCard ? 19f : 21f, at = _inCard ? 12f : 0f;
                int size = _inCard ? 13 : 14;
                while (_rows.Count < Rows.Count)
                    _rows.Add(new Row
                    {
                        Name = new TacSimPanelText(Root, On._font, size, line, TacSimFace.Body, TacSimPalette.TextMuted),
                        Words = new TacSimPanelText(Root, On._font, size, line, TacSimFace.Body, TacSimPalette.Text),
                        Figure = new TacSimPanelText(Root, On._font, size, line, TacSimFace.Number, TacSimPalette.Text),
                        Rule = _inCard ? null : Hairline(Root),
                    });
                for (int i = 0; i < _rows.Count; i++)
                {
                    var row = _rows[i];
                    bool used = i < Rows.Count;
                    row.Name.Text.gameObject.SetActive(used);
                    if (row.Rule != null) row.Rule.gameObject.SetActive(used);
                    row.Words.Text.gameObject.SetActive(used && !Rows[i].IsFigure);
                    row.Figure.Text.gameObject.SetActive(used && Rows[i].IsFigure);
                    if (!used) continue;
                    var value = Rows[i].IsFigure ? row.Figure : row.Words;
                    row.Name.Say(Rows[i].Name, TacSimPalette.TextMuted);
                    value.Say(Rows[i].Value, Rows[i].Ink ?? TacSimPalette.Text);
                    if (!_inCard)
                    {
                        Stand(row.Rule.rectTransform, 0f, at, Inner, 1f);
                        at += 9f;
                    }
                    else if (i > 0) at += 4f;
                    float wide = value.Width, forName = width - wide - Gap;
                    if (row.Name.Width <= forName)
                    {
                        row.Name.LayOut(side, at, forName, On._linesOf);
                        at += value.LayOutLine(side + width - wide, at, atRight: true);
                    }
                    else
                    {
                        at += row.Name.LayOut(side, at, width, On._linesOf);
                        at += value.LayOut(side, at, width, On._linesOf);
                    }
                    if (!_inCard) at += 9f;
                }
                if (_inCard)
                {
                    at += 12f;
                    Stand(_card, 0f, 0f, Inner, at);
                }
                else
                {
                    Stand(_last.rectTransform, 0f, at, Inner, 1f);
                    at += 1f;
                }
                Stand(Root, Side, y, Inner, at);
                return at;
            }

            public override void Say(List<string> into) => into.AddRange(Rows.Select(row => $"{row.Name} {row.Value}"));
        }

        private sealed class QuestBlock : Block
        {
            private const float OpenHeight = 34f, Air = 10f, Edge = 12f;
            private readonly RectTransform _card, _mark;
            private readonly TacSimPanelText _title, _line, _ready;
            public TacSimPanelQuest Quest;

            public QuestBlock(TacSimPanelColumn on) : base(on, "QuestRow")
            {
                _card = Frame(Root, "Card", TacSimPalette.QuestFill, TacSimPalette.Amber);
                _mark = TacSimMarkBox.Make(Root, on._font);
                _title = new TacSimPanelText(Root, on._font, 16, 20f, TacSimFace.Title, TacSimPalette.Text);
                _line = new TacSimPanelText(Root, on._font, 12, 17f, TacSimFace.Body, TacSimPalette.TextSecondary);
                _ready = new TacSimPanelText(Root, on._font, 13, 18f, TacSimFace.Body, TacSimPalette.Text);
            }

            public override (float High, bool IsHalf) SizeOf(TacSimAct act) => (act == Quest.Open ? OpenHeight : TacSimKitButton.Wide, false);

            private ActView OfOpen => Acts.IndexOf(Quest.Open) is var at && at >= 0 ? Buttons[at] : null;
            private ActView OfNext => Quest.Next != null && Acts.IndexOf(Quest.Next) is var at && at >= 0 ? Buttons[at] : null;

            public override float Lay(float y)
            {
                float left = Edge, right = Inner - Edge, top = y;
                ActView open = OfOpen, next = OfNext;
                float act = open == null ? 0f : Mathf.Min(open.Button.WidthFor(open.Act), Mathf.Floor(Inner / 2f));
                if (open != null)
                {
                    open.Button.Show(open.Act);
                    open.Button.LayOut(act);
                    right -= act + Edge;
                }
                TacSimMarkBox.Show(_mark, Quest.Mark);
                if (Quest.Mark != TacSimMark.None) left += TacSimMarkBox.Size + Edge;
                float at = Air, room = right - left;
                void Words(TacSimPanelText text, string says, Color ink)
                {
                    bool any = !string.IsNullOrEmpty(says);
                    text.Text.gameObject.SetActive(any);
                    text.Say(says, ink);
                    if (any) at += text.LayOut(left, at, room, On._linesOf);
                }
                Words(_title, Quest.Title, TacSimPalette.Text);
                Words(_line, Quest.Line, TacSimPalette.TextSecondary);
                Words(_ready, Quest.Ready, Quest.IsReadyShort ? TacSimPalette.Red : TacSimPalette.Text);
                float height = Mathf.Max(at, Air + OpenHeight) + Air;
                Stand(_card, 0f, 0f, Inner, height);
                _mark.anchoredPosition = new Vector2(Edge, -Mathf.Floor((height - TacSimMarkBox.Size) / 2f));
                Stand(Root, Side, y, Inner, height);
                if (open != null) Place(open, Side + Inner - Edge - act, y + Mathf.Floor((height - OpenHeight) / 2f), act);
                y += height;
                // The way to the page sends nothing, so it never waits.
                if (open != null)
                    foreach (string reason in LinesOf(new[] { open }).Reasons) y += LineGap + On.LayLine(reason, TacSimKitLine.Tone.Reason, y + LineGap);
                if (next != null) y += LineGap + LayRow(new[] { next }, new[] { Inner }, TacSimKitButton.Wide, Side, y + LineGap);
                return y - top;
            }

            public override void Say(List<string> into)
            {
                into.AddRange(new[] { Quest.Title, Quest.Line, Quest.Ready }.Where(words => !string.IsNullOrEmpty(words)));
                foreach (var view in Buttons) SayActs(into, new[] { view });
            }
        }

        private sealed class ActsBlock : Block
        {
            private readonly List<List<ActView>> _rows = new List<List<ActView>>();
            public TacSimActRow Row;
            public float High;

            public ActsBlock(TacSimPanelColumn on) : base(on, null) { }

            public override (float High, bool IsHalf) SizeOf(TacSimAct act) => (High, Row == TacSimActRow.Even && Acts.Count > 1 && High <= TacSimKitButton.Wide);

            public override float Lay(float y)
            {
                var needs = Buttons.Select(view => view.Button.WidthFor(view.Act)).ToList();
                float top = y;
                _rows.Clear();
                void One(int from, int count, Func<int, float> width)
                {
                    var row = Buttons.GetRange(from, count);
                    if (_rows.Count > 0) y += Between;
                    _rows.Add(row);
                    y += LayRow(row, Enumerable.Range(0, count).Select(width).ToList(), High, Side, y);
                }
                float others = Row == TacSimActRow.FirstWide ? needs.Skip(1).Sum(need => need + Between) : 0f;
                if (Row == TacSimActRow.FirstWide && needs[0] <= Inner - others) One(0, Buttons.Count, i => i == 0 ? Inner - others : needs[i]);
                else
                {
                    int from = 0;
                    if (Row == TacSimActRow.FirstWide)
                    {
                        One(0, 1, _ => Inner);
                        from = 1;
                    }
                    // As many beside each other as all names allow, so that they stand in columns.
                    int left = Buttons.Count - from, many = Mathf.Max(1, left);
                    float widest = left > 0 ? needs.Skip(from).Max() : 0f;
                    while (many > 1 && widest > WidthOf(many)) many--;
                    for (; from < Buttons.Count; from += many)
                    {
                        int count = Mathf.Min(many, Buttons.Count - from);
                        One(from, count, _ => WidthOf(count));
                    }
                }
                return y - top;
            }

            private static float WidthOf(int count) => (Inner - (count - 1) * Between) / count;

            public override void Say(List<string> into)
            {
                foreach (var row in _rows) SayActs(into, row);
            }
        }

        private sealed class LineBlock : Block
        {
            private string _says;
            private TacSimKitLine.Tone _tone;

            public LineBlock(TacSimPanelColumn on) : base(on, null) { }

            public void Set(string says, TacSimKitLine.Tone tone) => (_says, _tone) = (says, tone);
            public override float Lay(float y) => On.LayLine(_says, _tone, y);
            public override void Say(List<string> into) => into.Add(_says);
        }

        private sealed class RuleBlock : Block
        {
            private readonly Image _rule;

            public RuleBlock(TacSimPanelColumn on) : base(on, "RuleBlock") => _rule = Hairline(Root);

            public override float Lay(float y)
            {
                Stand(_rule.rectTransform, 0f, 0f, Inner, 1f);
                Stand(Root, Side, y, Inner, 1f);
                return 1f;
            }

            public override void Say(List<string> into) { }
        }

        private sealed class PartBlock : Block
        {
            public RectTransform Part;
            public float High;
            public bool IsWide;
            private float _top;

            public PartBlock(TacSimPanelColumn on) : base(on, null) { }

            public override bool ToEdges => IsWide;

            public override float Lay(float y)
            {
                if (Part.parent != On._blocks) Part.SetParent(On._blocks, false);
                if (!Part.gameObject.activeSelf) Part.gameObject.SetActive(true);
                Part.localScale = Vector3.one;
                Stand(Part, IsWide ? 0f : Side, y, IsWide ? Whole : Inner, High);
                _top = y;
                // Its owner drew the buttons in it, each in the row that it belongs to.
                if (Kit().FirstOrDefault(button => button.State == TacSimKitState.Armed) is { } armed)
                {
                    var row = (RectTransform)(armed.Root.parent == Part ? armed.Root : armed.Root.parent);
                    On.Armed = (armed.Id, y - PlaceOf(row).y, row.sizeDelta.y);
                }
                return High;
            }

            private IEnumerable<TacSimKitButton> Kit() => Part.GetComponentsInChildren<TacSimKitTouch>(false).Select(touch => touch.On).Where(button => button?.Id != null);

            /// <summary>From the upper left corner of the part. What stands in a part hangs from there.</summary>
            private Vector2 PlaceOf(RectTransform one)
            {
                var at = Vector2.zero;
                for (; one != null && one != Part; one = one.parent as RectTransform) at += one.anchoredPosition;
                return at;
            }

            public IEnumerable<(string Id, float Top, float Left, float Right)> Places()
            {
                float side = IsWide ? 0f : Side;
                foreach (var button in Kit())
                {
                    var at = PlaceOf(button.Root);
                    yield return (button.Id, _top - at.y, side + at.x, side + at.x + button.Root.sizeDelta.x);
                }
            }

            public override void Say(List<string> into)
            {
                foreach (var text in Part.GetComponentsInChildren<Text>(false))
                {
                    string says = text.supportRichText ? TacSimButtonWords.Plain(text.text) : text.text;
                    if (says.Length > 0) into.Add(says);
                }
            }
        }
    }
}
