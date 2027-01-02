using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>One thing that goes on, or one that has to be known now.</summary>
    internal sealed class TacSimGoesOnRow
    {
        /// <summary>`Rig 1: Mining metal ore at J45, cycle 1 of 4`.</summary>
        internal string Words = string.Empty;
        /// <summary>The words stand whole, on as many lines as they need. Without it their end gives way.</summary>
        internal bool IsWhole;
        /// <summary>`2:00 left`, or nothing.</summary>
        internal string Time = string.Empty;
        /// <summary>Under it, in smaller letters, or null. It is never cut.</summary>
        internal string Sentence;
        /// <summary>How much is done, or null while nobody can say. Then there is no bar.</summary>
        internal float? Done01;
        /// <summary>Trouble: red, with a sign.</summary>
        internal bool IsRed;
        /// <summary>How much more there is that has no row now, as `2 more`, or null. Under the pointer <see cref="MoreSays"/> tells it.</summary>
        internal string More;
        internal string MoreSays = string.Empty;
        /// <summary>One button at the right, or null.</summary>
        internal TacSimAct Act;
        /// <summary>Nobody tells of it now, such as without a connection: it is dim, and stands still.</summary>
        internal bool IsOld;
    }

    /// <summary>
    /// What goes on, over the slots: a row for each thing, the first one lowest and the others stacked upward. It says once why acts under it wait, so no
    /// button has to.
    /// </summary>
    internal sealed class TacSimGoesOnLine
    {
        internal const float Width = TacSimSlotBar.Width, Least = 48f, WithSentence = 66f, SentenceLine = 18f, Between = 4f, OverSlots = 8f;
        internal const string Name = "GoesOnLine", RowName = "GoesOnRow", BarName = "GoesOnDone";
        private const float Side = 14f, TextLine = 20f, TextTop = 9f, SentenceTop = 31f, BarHeight = 3f, BarFoot = 7f, AfterSign = 8f, BeforeTime = 16f, OldBar = 0.6f;

        private sealed class View
        {
            internal RectTransform Root, Sign;
            internal TacSimChrome Chrome;
            internal Text Words, Time, Sentence, More;
            internal Image Track, Bar;
            internal TacSimKitButton Button;
            internal TacSimGoesOnRow Row;
            internal float BarTop;
            internal bool HasOpenLines;
            internal CanvasGroup Fade;
        }

        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly List<View> _views = new List<View>();

        internal TacSimGoesOnLine(Transform parent, Font font, TacSimKitDesk desk)
        {
            (_font, _desk) = (font, desk);
            Root = TacSimKitChoices.Root(parent, Name);
        }

        internal RectTransform Root { get; }
        internal float Height { get; private set; }
        private float _width = Width;
        /// <summary>The pointer is on the `2 more` of a row: what there is, or null when it has left.</summary>
        internal event System.Action<string> OnMore;

        private View Make()
        {
            var root = TacSimLogPanel.Framed(Root, RowName, 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            var view = new View
            {
                Root = root, Chrome = root.GetComponent<TacSimChrome>(), Sign = TacSimKitAlert.Put(root, _font),
                Words = TacSimBarParts.Word(root, _font, string.Empty, 14, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text),
                Time = TacSimBarParts.Word(root, _font, string.Empty, 15, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text),
                Sentence = TacSimBarParts.Word(root, _font, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextSecondary),
                Track = Bar(root, "GoesOnTrack", TacSimPalette.Track), Bar = Bar(root, BarName, TacSimPalette.TextSecondary),
                Button = new TacSimKitButton(root, $"GoesOnAct_{_views.Count}", _font, _desk, TacSimKitButton.InRow, ownLine: false, listens: false),
            };
            TacSimFonts.Wear(view.Time, TacSimFace.Number);
            view.More = TacSimBarParts.Word(root, _font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            view.More.raycastTarget = true;
            view.More.gameObject.AddComponent<TacSimLogTouch>().On = (over, _) => OnMore?.Invoke(over ? view.Row?.MoreSays : null);
            view.Fade = view.Bar.gameObject.AddComponent<CanvasGroup>();
            view.Sentence.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(view.Sentence);
            return view;
        }

        private static Image Bar(Transform on, string name, Color color)
        {
            var image = TacSimBarParts.Box(on, name).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>Draws all of them at once, the first one lowest. The root is as high as all of them, and its lower edge is for the owner to put over the slots.</summary>
        /// <param name="width">How wide they are. What has to give way is the end of the words.</param>
        /// <returns>The height, and 0 without a row.</returns>
        internal float Show(IReadOnlyList<TacSimGoesOnRow> rows, float width = Width)
        {
            _width = width;
            while (_views.Count < rows.Count) _views.Add(Make());
            var highs = new List<float>();
            for (int i = 0; i < _views.Count; i++)
            {
                TacSimKitWords.Switch(_views[i].Root, i < rows.Count);
                _views[i].Row = i < rows.Count ? rows[i] : null;
                if (i < rows.Count) highs.Add(Draw(_views[i], rows[i]));
            }
            Height = highs.Count == 0 ? 0f : highs.Sum() + Between * (highs.Count - 1);
            float y = Height;
            for (int i = 0; i < highs.Count; i++)
            {
                y -= highs[i];
                TacSimKitWords.Stand(_views[i].Root, 0f, y, _width, highs[i]);
                y -= Between;
            }
            Root.sizeDelta = new Vector2(_width, Height);
            TacSimKitWords.Switch(Root, Height > 0f);
            return Height;
        }

        private float Draw(View view, TacSimGoesOnRow row)
        {
            bool hasSentence = !string.IsNullOrEmpty(row.Sentence);
            float right = _width - Side;
            if (row.IsWhole && !view.HasOpenLines)
            {
                TacSimKitWords.OpenLines(view.Words);
                view.HasOpenLines = true;
            }
            view.Words.horizontalOverflow = row.IsWhole ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            view.Button.Show(row.Act, row.Act == null ? 0f : view.Button.WidthFor(row.Act));
            if (row.Act != null)
            {
                right -= view.Button.Root.sizeDelta.x;
                view.Button.Root.anchoredPosition = new Vector2(right, -(Least - TacSimKitButton.InRow) / 2f);
                right -= Side;
            }
            TacSimKitWords.Switch(view.More, !string.IsNullOrEmpty(row.More));
            if (!string.IsNullOrEmpty(row.More))
            {
                view.More.text = row.More;
                float more = Mathf.Ceil(view.More.preferredWidth);
                TacSimKitWords.Stand(view.More.rectTransform, right -= more, (Least - TextLine) / 2f, more, TextLine);
                right -= Side;
            }
            view.Chrome.Wear(new TacSimSkin(row.IsRed ? TacSimPalette.HostileFill : TacSimPalette.PanelFill, row.IsRed ? TacSimPalette.Red : TacSimPalette.Hairline));
            // The box stays as it is: the world behind it can be bright.
            view.Words.color = view.Time.color = row.IsOld ? TacSimPalette.TextMuted : TacSimPalette.Text;
            view.Fade.alpha = row.IsOld ? OldBar : 1f;
            view.Time.text = row.Time ?? string.Empty;
            float time = view.Time.text.Length == 0 ? 0f : Mathf.Ceil(view.Time.preferredWidth), left = Side;
            TacSimKitWords.Switch(view.Sign, row.IsRed);
            float top = hasSentence || row.Done01 != null ? TextTop : (Least - TextLine) / 2f;
            if (row.IsRed)
            {
                TacSimKitWords.Stand(view.Sign, Side, top + (TextLine - TacSimKitAlert.Size) / 2f, TacSimKitAlert.Size, TacSimKitAlert.Size);
                left += TacSimKitAlert.Size + AfterSign;
            }
            float room = right - left - (time > 0f ? time + BeforeTime : 0f);
            int whole = row.IsWhole ? TacSimKitWords.Lines(view.Words, row.Words, room) : 1;
            if (!row.IsWhole)
                view.Words.text = TacSimKitWords.Cut(row.Words, room, words =>
                {
                    view.Words.text = words;
                    return Mathf.Ceil(view.Words.preferredWidth);
                });
            TacSimKitWords.Stand(view.Words.rectTransform, left, top, room, whole * TextLine);
            TacSimKitWords.Stand(view.Time.rectTransform, right - time, top, time, TextLine);
            TacSimKitWords.Switch(view.Sentence, hasSentence);
            float height = Least;
            if (hasSentence)
            {
                int lines = TacSimKitWords.Lines(view.Sentence, row.Sentence, right - Side);
                TacSimKitWords.Stand(view.Sentence.rectTransform, Side, SentenceTop, right - Side, lines * SentenceLine);
                height = WithSentence + (lines - 1) * SentenceLine;
            }
            height += (whole - 1) * TextLine;
            // Beside several lines the button and the count stand in the middle.
            if (row.IsWhole && row.Act != null) view.Button.Root.anchoredPosition = new Vector2(view.Button.Root.anchoredPosition.x, -(height - TacSimKitButton.InRow) / 2f);
            if (row.IsWhole && !string.IsNullOrEmpty(row.More)) TacSimKitWords.Stand(view.More.rectTransform, view.More.rectTransform.offsetMin.x, (height - TextLine) / 2f, view.More.rectTransform.sizeDelta.x, TextLine);
            bool hasBar = row.Done01 != null;
            TacSimKitWords.Switch(view.Track, hasBar);
            view.BarTop = height - BarFoot - BarHeight;
            TacSimKitWords.Stand(view.Track.rectTransform, Side, view.BarTop, _width - 2f * Side, BarHeight);
            DrawBar(view, row.Done01);
            return height;
        }

        private void DrawBar(View view, float? done01)
        {
            float done = Mathf.Round((_width - 2f * Side) * Mathf.Clamp01(done01 ?? 0f));
            TacSimKitWords.Switch(view.Bar, done > 0f);
            if (view.Bar.rectTransform.sizeDelta.x != done || done01 == null) TacSimKitWords.Stand(view.Bar.rectTransform, Side, view.BarTop, done, BarHeight);
        }

        /// <summary>Between two draws: how much is done of a row that has a bar.</summary>
        internal void Move(int at, float? done01)
        {
            if (at < _views.Count && _views[at].Row?.Done01 != null && done01 != null) DrawBar(_views[at], done01);
        }

        internal string Words => string.Join("\n", _views.Where(view => view.Row != null).Select(view =>
            string.Join(" | ", new[] { (view.Row.IsRed ? "! " : string.Empty) + view.Row.Words, view.Row.Time, view.Row.Sentence, view.Row.More, view.Row.Act?.Label }.Where(words => !string.IsNullOrEmpty(words)))));
    }

    /// <summary>The sign for trouble: a small red box with a mark of exclamation. It stands beside words that say what the trouble is.</summary>
    internal static class TacSimKitAlert
    {
        internal const float Size = 16f;
        internal const string Name = "Alert";

        internal static RectTransform Put(Transform parent, Font font)
        {
            var box = TacSimLogPanel.Framed(parent, Name, 3f, TacSimBarParts.Clear, TacSimPalette.Red);
            box.GetComponent<Image>().raycastTarget = false;
            var mark = TacSimBarParts.Word(box, font, "!", 11, FontStyle.Bold, TextAnchor.MiddleCenter, TacSimPalette.Red);
            TacSimBarParts.Place(mark.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            TacSimKitWords.Stand(box, 0f, 0f, Size, Size);
            return box;
        }
    }
}
