using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    internal enum TacSimPromptTone
    {
        Plain,
        /// <summary>The next step of a quest is behind the key.</summary>
        Quest,
        /// <summary>It cannot be done now, and the line says why.</summary>
        Blocked
    }

    /// <summary>What one key does, in plain text. Without a key it is news for the player, and nothing to press.</summary>
    internal readonly struct TacSimPromptBlock : IEquatable<TacSimPromptBlock>
    {
        public readonly string Key, Title, Line;
        /// <summary>The end of the line, which is never cut: how far it is, or what the person offers.</summary>
        public readonly string End;
        public readonly TacSimPromptTone Tone;

        public TacSimPromptBlock(string key, string title, string line, string end = null, TacSimPromptTone tone = TacSimPromptTone.Plain)
        {
            Key = key;
            Title = title ?? string.Empty;
            Line = line ?? string.Empty;
            End = end ?? string.Empty;
            Tone = tone;
        }

        public bool Equals(TacSimPromptBlock other) => (Key, Title, Line, End, Tone).Equals((other.Key, other.Title, other.Line, other.End, other.Tone));
        public override bool Equals(object other) => other is TacSimPromptBlock block && Equals(block);
        public override int GetHashCode() => (Key, Title, Line, End, Tone).GetHashCode();
        /// <summary>For the messages of the tests.</summary>
        public override string ToString() => $"{Key}: {Title} / {World.TacSimNearby.Joined(Line, End)} ({Tone})";
    }

    /// <summary>
    /// The panel at the foot of the view that says what E and F do with who or what is before the player
    /// (`docs/interface/12-unity-hud-second-round.md`, board Frame-states-2). Each of its blocks is a button too.
    /// </summary>
    internal sealed class TacSimTalkPrompt
    {
        /// <summary>The window room finds it by this name, and takes it away while a window is open.</summary>
        internal const string ObjectName = "InteractBanner";
        internal const float Height = 62f;
        private const float CapSize = 34f, Left = 12f, Right = 18f, Gap = 12f;
        /// <summary>The widest words of a block: of one that stands alone, and of each of two, which then fit between the column and the tracker.</summary>
        internal const float WidestAlone = 690f, WidestOfTwo = 312f;
        /// <summary>What a block has beside its words.</summary>
        private const float AroundWords = Left + CapSize + Gap + Right;

        private sealed class Block
        {
            public RectTransform Root;
            public Button Button;
            public Text Title, Line, Letter;
            public RectTransform Cap;
            public float CapWidth;
        }

        private readonly RectTransform _root;
        private readonly TacSimChrome _chrome;
        private readonly Block _first, _second;
        private readonly Image _rule;
        private TacSimPromptBlock? _shownFirst, _shownSecond;
        private float _foot, _side = TacSimFrameLayout.TrackerWidth;
        private float _widest = WidestAlone, _widestOfTwo = WidestOfTwo;

        public TacSimTalkPrompt(Transform hud, Font font, Action use, Action talk)
        {
            _root = TacSimBarParts.Box(hud, ObjectName);
            var fill = _root.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(fill, TacSimPalette.PanelFill);
            _chrome = fill.GetComponent<TacSimChrome>();
            _first = Make(font, "PromptUse", "E", use);
            _second = Make(font, "PromptTalk", "F", talk);
            _rule = TacSimBarParts.Box(_root, "Rule").gameObject.AddComponent<Image>();
            _rule.color = TacSimPalette.Hairline;
            _rule.raycastTarget = false;
            Hide();
        }

        public GameObject Root => _root.gameObject;
        /// <summary>The words of the first block.</summary>
        public Text Title => _first.Title;
        public Text Line => _first.Line;
        public bool IsShown => _root.gameObject.activeSelf;
        internal TacSimPromptBlock? First => IsShown ? _shownFirst : null;
        internal TacSimPromptBlock? Second => IsShown ? _shownSecond : null;

        private Block Make(Font font, string name, string key, Action press)
        {
            var button = TacSimBarParts.Flat(_root, name, press);
            var block = new Block { Root = (RectTransform)button.transform, Button = button };
            block.Title = TacSimBarParts.Word(block.Root, font, string.Empty, 16, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text);
            TacSimFonts.Wear(block.Title, TacSimFace.Strong);
            block.Line = TacSimBarParts.Word(block.Root, font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            block.Cap = TacSimBarParts.Cap(block.Root, font, key, out block.CapWidth, CapSize);
            block.Letter = block.Cap.GetComponentInChildren<Text>();
            return block;
        }

        /// <summary>Draws one block, or two with a line between them. It is laid out again only when its words are others.</summary>
        public void Show(TacSimPromptBlock first, TacSimPromptBlock? second = null)
        {
            _root.gameObject.SetActive(true);
            if (_shownFirst is { } was && was.Equals(first) && Nullable.Equals(_shownSecond, second)) return;
            _shownFirst = first;
            _shownSecond = second;
            float widest = second.HasValue ? _widestOfTwo : _widest;
            float width = Draw(_first, first, 0f, widest);
            _second.Root.gameObject.SetActive(second.HasValue);
            _rule.gameObject.SetActive(second.HasValue);
            if (second is { } other)
            {
                TacSimKitWords.Stand(_rule.rectTransform, width, 0f, 1f, Height);
                width += 1f + Draw(_second, other, width + 1f, widest);
            }
            _chrome.Wear(new TacSimSkin(TacSimPalette.PanelFill, first.Tone == TacSimPromptTone.Blocked ? TacSimPalette.Red : TacSimPalette.Hairline));
            Stand(width);
        }

        public void Hide()
        {
            _root.gameObject.SetActive(false);
            _shownFirst = _shownSecond = null;
        }

        /// <summary>How far up from the edge of the screen its foot is, over the quick bar.</summary>
        public void StandOn(float foot)
        {
            if (_foot == foot) return;
            _foot = foot;
            Stand(_root.offsetMax.x - _root.offsetMin.x);
        }

        /// <summary>What stands at the right edge leaves this much room. Beside a panel long words are cut sooner.</summary>
        public void StandBeside(float side, float screenWidth)
        {
            float room = TacSimFrameLayout.RoomBeside(screenWidth, side);
            float widest = Mathf.Min(WidestAlone, room - AroundWords), ofTwo = Mathf.Min(WidestOfTwo, Mathf.Floor((room - 1f) / 2f - AroundWords));
            if (_side == side && _widest == widest && _widestOfTwo == ofTwo) return;
            (_side, _widest, _widestOfTwo) = (side, widest, ofTwo);
            if (!IsShown || !(_shownFirst is { } first)) return;
            var second = _shownSecond;
            _shownFirst = null;
            Show(first, second);
        }

        // The middle between the column and the tracker is as far beside the middle of the screen at every width.
        private void Stand(float width)
        {
            float middle = TacSimFrameLayout.MiddleOf(0f, _side);
            var at = new Vector2(0.5f, 0f);
            TacSimBarParts.Place(_root, at, at, new Vector2(middle - width * 0.5f, _foot), new Vector2(middle + width * 0.5f, _foot + Height));
        }

        private static float Draw(Block block, TacSimPromptBlock says, float x, float widest)
        {
            var ink = says.Tone == TacSimPromptTone.Quest ? TacSimPalette.Amber : says.Tone == TacSimPromptTone.Blocked ? TacSimPalette.Red : (Color?)null;
            bool hasKey = says.Key != null;
            block.Button.interactable = hasKey;
            block.Cap.gameObject.SetActive(hasKey);
            block.Cap.GetComponent<TacSimChrome>().Wear(ink is { } line ? new TacSimSkin(TacSimSkin.Button.Fill, line) : (TacSimSkin?)null);
            block.Letter.text = says.Key ?? string.Empty;
            block.Letter.color = ink ?? TacSimPalette.Text;
            block.Title.color = says.Tone == TacSimPromptTone.Blocked ? TacSimPalette.Red : TacSimPalette.Text;

            block.Title.text = TacSimKitWords.Cut(says.Title, widest, words => WidthOf(block.Title, words));
            string end = says.Line.Length > 0 && says.End.Length > 0 ? $" · {says.End}" : says.End;
            block.Line.text = TacSimKitWords.Cut(says.Line, widest - WidthOf(block.Line, end), words => WidthOf(block.Line, words)) + end;
            float inside = Mathf.Max(Mathf.Ceil(block.Title.preferredWidth), Mathf.Ceil(block.Line.preferredWidth));

            float at = hasKey ? Left + block.CapWidth + Gap : Right;
            float width = at + inside + Right;
            TacSimKitWords.Stand(block.Root, x, 0f, width, Height);
            TacSimKitWords.Stand(block.Cap, Left, (Height - CapSize) * 0.5f, block.CapWidth, CapSize);
            bool two = block.Line.text.Length > 0;
            TacSimKitWords.Stand(block.Title.rectTransform, at, two ? 10f : 0f, inside, two ? 22f : Height);
            TacSimKitWords.Stand(block.Line.rectTransform, at, 33f, inside, 18f);
            return width;
        }

        /// <summary>A text tells the width of its own words alone.</summary>
        private static float WidthOf(Text text, string words)
        {
            text.text = words;
            return Mathf.Ceil(text.preferredWidth);
        }
    }
}
