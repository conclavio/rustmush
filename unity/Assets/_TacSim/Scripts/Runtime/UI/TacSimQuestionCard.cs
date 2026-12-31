using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>How much of a time is left, as a length. No figure says how long the whole of it is.</summary>
    internal sealed class TacSimTimeBar
    {
        internal const float Height = 4f;
        private readonly RectTransform _fill;
        private float _wide = -1f;

        internal TacSimTimeBar(Transform parent)
        {
            Root = TacSimBarParts.Box(parent, "TimeBar");
            TacSimUiTheme.ApplyBarFillChrome(Root.gameObject.AddComponent<Image>(), TacSimPalette.Track);
            _fill = TacSimBarParts.Box(Root, "Left");
            TacSimUiTheme.ApplyBarFillChrome(_fill.gameObject.AddComponent<Image>(), TacSimPalette.Cyan);
        }

        internal RectTransform Root { get; }
        internal float Filled => _wide;

        internal void Stand(float x, float y, float width, float part)
        {
            TacSimPanelColumn.Stand(Root, x, y, width, Height);
            Show(part, width);
        }

        /// <param name="part">From 1 down to 0.</param>
        internal void Show(float part, float width)
        {
            float wide = Mathf.Round(width * Mathf.Clamp01(part));
            if (wide == _wide) return;
            _wide = wide;
            _fill.gameObject.SetActive(wide > 0f);
            TacSimPanelColumn.Stand(_fill, 0f, 0f, wide, Height);
        }
    }

    /// <summary>
    /// The card of a question that waits, in the log over what is offered (board Detail-questions). The high log has the words of the
    /// question and a bar for its time, the low one two short lines. It never answers: its button opens the page in the side panel.
    /// </summary>
    internal sealed class TacSimQuestionCard
    {
        /// <summary>The whole height in the low log, so that the one line of the offers has room under it too.</summary>
        internal const float LowHeight = 54f;
        /// <summary>Between the card and what stands under it.</summary>
        internal const float Under = 8f, LowUnder = 4f;
        private const float Side = 12f, Top = 10f, Gap = 8f, HeadLine = 17f, WordLine = 18f, AnswerHeight = TacSimKitButton.InCard;
        private const int MostLines = 4;
        private const string Title = "A question for you";

        private readonly RectTransform _root;
        private readonly TacSimPanelText _head, _time, _words;
        private readonly Text _oneLine;
        private readonly TacSimKitButton _answer;
        private readonly TacSimKitDesk _desk;
        private readonly TacSimTimeBar _bar;
        private readonly Action<TacSimQuestion> _open;
        private readonly Func<double?> _now;
        private TacSimQuestion _on;
        private string _drawnTime = string.Empty, _drawnKey;
        private (string words, float width, float scale) _cutFor;
        private string _cut = string.Empty;
        private float _barWidth;

        /// <param name="slot">The place in the log, over the whole width of the card.</param>
        /// <param name="open">The player wants to answer this one.</param>
        /// <param name="now">The time of the server, or null.</param>
        internal TacSimQuestionCard(RectTransform slot, Font font, Action<TacSimQuestion> open, Func<double?> now)
        {
            _open = open;
            _now = now;
            _root = TacSimBarParts.Box(slot, "QuestionCard");
            var fill = _root.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(fill, TacSimPalette.PanelSolid);
            fill.GetComponent<TacSimChrome>().Wear(new TacSimSkin(TacSimPalette.PanelSolid, TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.60f)));
            _head = new TacSimPanelText(_root, font, 11, HeadLine, TacSimFace.Label, TacSimPalette.CyanLight);
            _time = new TacSimPanelText(_root, font, 12, HeadLine, TacSimFace.Number, TacSimPalette.TextMuted);
            _words = new TacSimPanelText(_root, font, 13, WordLine, TacSimFace.Body, TacSimPalette.Text);
            _oneLine = TacSimBarParts.Word(_root, font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            // It sends nothing, so it can be pressed without a connection as well.
            _desk = new TacSimKitDesk(_ => { }, () => null);
            _answer = new TacSimKitButton(_root, "QuestionAnswer", font, _desk, AnswerHeight, ownLine: false);
            _bar = new TacSimTimeBar(_root);
            _root.gameObject.SetActive(false);
        }

        internal Button AnswerButton => _answer.Button;
        internal bool IsShown => _root.gameObject.activeSelf;
        internal bool IsLow { get; private set; }

        /// <summary>What stands there, a line each.</summary>
        internal string Shown => !IsShown ? string.Empty : string.Join("\n", _head.Plain, _time.Plain, IsLow ? _oneLine.text : _words.Plain);

        /// <summary>It lies somewhere else now, or another question is on it. For a moment its button takes no press.</summary>
        internal void Moved() => _desk.RowsMoved();

        /// <summary>Whether its time reads otherwise by now. The bar is drawn here.</summary>
        internal bool HasTimeMoved()
        {
            if (_on == null || !IsShown) return false;
            _bar.Show(_on.PartLeft(_now()), _barWidth);
            return _on.TimeLeft(_now()) != _drawnTime;
        }

        /// <summary>Draws all of it.</summary>
        /// <param name="one">The question on it, or null for no card.</param>
        /// <param name="others">How many wait behind it.</param>
        /// <param name="isLogOpen">Whether the log is high.</param>
        /// <param name="room">How high it may be.</param>
        /// <returns>The height with the air under it, and 0 without a card.</returns>
        internal float Draw(TacSimQuestion one, int others, bool isLogOpen, float room)
        {
            _on = one;
            if (_root.gameObject.activeSelf != (one != null)) _root.gameObject.SetActive(one != null);
            if (one == null)
            {
                _drawnKey = null;
                return 0f;
            }
            if (_drawnKey != one.Key) Moved();
            _drawnKey = one.Key;
            var act = new TacSimAct { Id = one.Key, Label = "Answer", Local = () => _open(one) };
            const float width = TacSimFrameLayout.ColumnWidth - 2f * Side;
            float button = _answer.WidthFor(act), forWords = width - 3f * Side - button;
            _answer.Show(act);
            _answer.LayOut(button);
            _drawnTime = one.TimeLeft(_now());
            string head = others > 0 ? $"{Title} · {others} more" : Title;

            float high = isLogOpen ? LayHigh(one, head, width, forWords, button) : 0f;
            IsLow = !isLogOpen || high + Under > room;
            if (IsLow) high = LayLow(one, others, width, forWords, button);
            _words.Text.gameObject.SetActive(!IsLow);
            _oneLine.gameObject.SetActive(IsLow);
            _bar.Root.gameObject.SetActive(!IsLow && one.Asked.DeadlineMs > 0);
            TacSimPanelColumn.Stand(_root, 0f, 0f, width, high);
            return high + (IsLow ? LowUnder : Under);
        }

        private float LayHigh(TacSimQuestion one, string head, float width, float forWords, float button)
        {
            float y = Top;
            _time.Say(_drawnTime, TacSimPalette.TextMuted);
            float time = _time.Width;
            _time.LayOutLine(width - Side - time, y, atRight: true);
            _head.Say(head.ToUpperInvariant(), TacSimPalette.CyanLight);
            _head.LayOutLine(Side, y);
            y += HeadLine + Gap;
            float words = LayWords(one.Asked.PlainPrompt, forWords), row = Mathf.Max(words, AnswerHeight);
            _words.LayOut(Side, y + Mathf.Floor((row - words) / 2f), forWords, null);
            _answer.Root.anchoredPosition = new Vector2(width - Side - button, -y - Mathf.Floor((row - AnswerHeight) / 2f));
            y += row;
            if (one.Asked.DeadlineMs > 0)
            {
                y += Gap;
                _barWidth = width - 2f * Side;
                _bar.Stand(Side, y, _barWidth, one.PartLeft(_now()));
                y += TacSimTimeBar.Height;
            }
            return y + Side;
        }

        /// <summary>Writes the words, or as many of them as four lines hold. The page has them whole.</summary>
        private float LayWords(string words, float width)
        {
            float HeightOf(string part)
            {
                _words.Say(part, TacSimPalette.Text);
                return _words.LayOut(0f, 0f, width, null);
            }
            const float most = MostLines * WordLine;
            var now = (words, width, _words.Text.pixelsPerUnit);
            if (_cutFor == now) return HeightOf(_cut);
            _cutFor = now;
            // As one line of so much width that the words fit, or not: the kit cuts by that.
            _cut = TacSimKitWords.Cut(words, most, HeightOf);
            return HeightOf(_cut);
        }

        private float LayLow(TacSimQuestion one, int others, float width, float forWords, float button)
        {
            const float high = LowHeight - LowUnder, top = 7f;
            // Where it has no room, the number of the others goes before the time does.
            string line = string.Join(" · ", new[] { Title, _drawnTime, others > 0 ? $"{others} more" : string.Empty }.Where(part => part.Length > 0)).ToUpperInvariant();
            _time.Say(string.Empty, TacSimPalette.TextMuted);
            _head.Say(TacSimKitWords.Cut(line, forWords, part =>
            {
                _head.Say(part, TacSimPalette.CyanLight);
                return _head.Width;
            }), TacSimPalette.CyanLight);
            _head.LayOutLine(Side, top);
            _oneLine.text = TacSimKitWords.Cut(one.Asked.PlainPrompt.Replace('\n', ' '), forWords, part =>
            {
                _oneLine.text = part;
                return Mathf.Ceil(_oneLine.preferredWidth);
            });
            TacSimPanelColumn.Stand(_oneLine.rectTransform, Side, top + HeadLine, forWords, WordLine);
            _answer.Root.anchoredPosition = new Vector2(width - Side - button, -Mathf.Floor((high - AnswerHeight) / 2f));
            return high;
        }
    }
}
