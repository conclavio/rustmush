using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What the panel of the helm shows for one board or more. It makes its parts once, in <see cref="TacSimHelmDesk.Into"/>, and draws its whole state in one call.</summary>
    internal interface ITacSimHelmPage
    {
        /// <param name="width">That of the panel, with the air at both sides.</param>
        /// <returns>How high it is, with the air over and under it.</returns>
        float Draw(float width);
        void SetShown(bool on);
        /// <summary>In each frame while it is shown, for what counts down. It calls <see cref="TacSimHelmDesk.Draw"/> when something has to move.</summary>
        void Follow();
        /// <summary>Esc: closes what is open on it, and says whether there was anything.</summary>
        bool Leaves();
        /// <summary>All that it says, for the tests and for the state of the screen.</summary>
        string Words { get; }
    }

    /// <summary>
    /// The panel of the quiet helm: one at a time, over the bar with the acts, with the page of the board that <see cref="TacSimHelmState"/> gives.
    /// It stands on the bar and grows upward, so a button keeps its place when a sentence comes over it.
    /// </summary>
    internal sealed class TacSimHelmDesk
    {
        /// <summary>`TacSimWindowRoom` knows it by this name.</summary>
        internal const string PanelName = "HelmPanel";
        internal const float OverBar = 14f, Least = 185f;

        private readonly TacSimHudController _hud;
        private readonly Dictionary<TacSimHelmBoard, ITacSimHelmPage> _pages = new Dictionary<TacSimHelmBoard, ITacSimHelmPage>();
        private ITacSimHelmPage _page;
        private TacSimHelmBoard _board;
        private bool _isStale;
        private (float Width, float Foot, float High) _placed;
        private long _minute;

        internal TacSimHelmDesk(TacSimHudController hud, Transform parent, Font font)
        {
            _hud = hud;
            Into = TacSimBarParts.Box(parent, PanelName);
            Into.anchorMin = Into.anchorMax = Into.pivot = Vector2.zero;
            TacSimUiTheme.ApplyPanelChrome(Into.gameObject.AddComponent<Image>(), TacSimBarParts.Panel);
            Into.gameObject.SetActive(false);
            Acts = new TacSimKitDesk(hud.SendCommand, () => hud.WhyNothingGoes, () => IsShown);
            Acts.OnChanged += Touch;
        }

        /// <summary>The panel. A page puts its own box into it.</summary>
        internal RectTransform Into { get; }
        /// <summary>The desk of every act on the panel. Another board drops a press that waits.</summary>
        internal TacSimKitDesk Acts { get; }
        internal bool IsShown => _page != null && Into.gameObject.activeSelf;
        /// <summary>How far up from the lower edge of the screen the panel reaches, or 0 while it is not there.</summary>
        internal float Top => IsShown ? _placed.Foot + _placed.High : 0f;
        internal string Words => IsShown ? _page.Words : string.Empty;
        /// <summary>The page of this board, or null: then the older helm stands.</summary>
        internal ITacSimHelmPage PageOf(TacSimHelmBoard board) => _pages.TryGetValue(board, out var page) ? page : null;

        /// <summary>One page can stand for several boards.</summary>
        internal void Put(TacSimHelmBoard board, ITacSimHelmPage page)
        {
            _pages[board] = page;
            page.SetShown(false);
        }

        /// <summary>Puts the page of this board on the screen, or takes the panel off it with <see cref="TacSimHelmBoard.None"/>.</summary>
        internal void Show(TacSimHelmBoard board)
        {
            var page = PageOf(board);
            bool isOther = board != _board;
            _board = board;
            if (page != _page)
            {
                _page?.SetShown(false);
                _page = page;
                _page?.SetShown(true);
            }
            if (Into.gameObject.activeSelf != (page != null)) Into.gameObject.SetActive(page != null);
            if (!isOther) return;
            Acts.Disarm();
            // What lay under the mouse was another button.
            Acts.RowsMoved();
            Draw();
        }

        /// <summary>Something that the panel shows has changed. It is drawn once, in this frame.</summary>
        internal void Touch() => _isStale = true;

        /// <summary>Draws the page now and puts the panel in its place.</summary>
        internal void Draw()
        {
            _isStale = false;
            if (!IsShown) return;
            _minute = TacSimOwnTime.Now / 60L;
            float width = _hud.HelmWidth, high = Mathf.Max(Least, Mathf.Ceil(_page.Draw(width)));
            Stand(width, high);
        }

        private void Stand(float width, float high)
        {
            var now = (width, _hud.QuickBarTop + OverBar, high);
            if (now.Equals(_placed)) return;
            _placed = now;
            Into.anchoredPosition = new Vector2(TacSimFrameLayout.RightAreaLeft, _placed.Foot);
            Into.sizeDelta = new Vector2(width, high);
        }

        /// <summary>In each frame: the bar under it can be another row higher, a side panel can come, and every minute its hours move.</summary>
        internal void Follow()
        {
            if (!IsShown) return;
            Acts.TickInFrame();
            _page.Follow();
            if (_isStale || _placed.Width != _hud.HelmWidth || _minute != TacSimOwnTime.Now / 60L) Draw();
            else Stand(_placed.Width, _placed.High);
        }

        internal bool Leaves() => IsShown && _page.Leaves();

        /// <summary>Another character plays, or nobody.</summary>
        internal void Reset()
        {
            Show(TacSimHelmBoard.None);
            Acts.Forget();
        }
    }

    /// <summary>
    /// Writes a page of the helm from its upper edge down: a kicker, a title with a block at its right, and sentences, each under the one before. The
    /// foot has the row of buttons, over it the sentence of the second press, and under it a place for the reasons. That place is there whenever there
    /// is a button, so no button moves when it goes off or waits.
    /// </summary>
    internal sealed class TacSimHelmPen
    {
        internal const float Pad = 18f, PadTop = 18f, PadFoot = 13f, Gap = 8f;
        internal const float ReasonPlace = 36f, UnderButtons = 6f, OverButtons = 9f, BetweenButtons = 10f, BetweenReasons = 2f;
        /// <summary>The least width of the next step of a quest.</summary>
        internal const float StepWidth = 220f;
        private const float TitleTop = 36f, TitleLine = 27f, UnderTitle = 5f, BesideRight = 24f;

        private sealed class Row
        {
            public TacSimAct Act;
            public TacSimKitButton Button;
            public float Width;
        }

        private readonly RectTransform _into;
        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly Dictionary<string, TacSimKitButton> _made = new Dictionary<string, TacSimKitButton>();
        private readonly List<Row> _row = new List<Row>();
        private readonly List<(string Plain, TacSimKitLine.Tone Tone)> _why = new List<(string, TacSimKitLine.Tone)>();
        private (string Words, System.Action Open)? _link;
        private string _then;
        private float _width;

        internal TacSimHelmPen(RectTransform into, Font font, TacSimKitDesk desk)
        {
            (_into, _font, _desk) = (into, font, desk);
            Pen = new TacSimPagePen(into, font);
        }

        /// <summary>For parts that have a place of their own. It is begun and ended with this one.</summary>
        internal TacSimPagePen Pen { get; }
        /// <summary>Where the next part goes, from the upper edge of the panel.</summary>
        internal float Y { get; private set; }
        /// <summary>The width between the air at both sides. Parts begin at <see cref="Pad"/>.</summary>
        internal float Room => _width - 2f * Pad;
        /// <summary>All that it says, a line each.</summary>
        internal string Words { get; private set; } = string.Empty;
        /// <summary>The button of an act on the page, or null.</summary>
        internal TacSimKitButton ButtonOf(string id) => _row.Find(one => one.Button.Id == id)?.Button;

        internal void Begin(float width)
        {
            _width = width;
            Y = PadTop;
            _row.Clear();
            _why.Clear();
            (_link, _then) = (null, null);
            Pen.Begin();
        }

        /// <param name="kicker">`Under way · leg 1 of 2`.</param>
        /// <param name="label">That of the block at the right, such as `Arrives in`, or null for none.</param>
        /// <param name="value">`7 h 41 min`, or a name.</param>
        /// <param name="under">What stands under it, or null.</param>
        /// <param name="isFigure">The value is one large figure, and no name.</param>
        internal void Head(string kicker, string title, string label = null, string value = null, string under = null, bool isFigure = false, Color? kickerInk = null)
        {
            float right = _width - Pad, wide = 0f, foot = 0f;
            if (!string.IsNullOrEmpty(label))
            {
                wide = Pen.Text(label.ToUpperInvariant(), 0f, PadTop, 0f, 11, TacSimFace.Label, TacSimPalette.TextMuted, 14f, rightEnd: right, says: false);
                Pen.Says.Add(label);
                float line = isFigure ? 34f : 24f;
                wide = Mathf.Max(wide, Pen.Text(value, 0f, TitleTop, 0f, isFigure ? 30 : 18, isFigure ? TacSimFace.Readout : TacSimFace.Title, line: line, rightEnd: right));
                foot = TitleTop + line;
                if (!string.IsNullOrEmpty(under))
                {
                    wide = Mathf.Max(wide, Pen.Text(under, 0f, foot + 1f, 0f, ink: TacSimPalette.TextSecondary, rightEnd: right));
                    foot += 1f + TacSimPagePen.Body;
                }
            }
            Pen.Text(kicker.ToUpperInvariant(), Pad, PadTop, Room - wide - (wide > 0f ? BesideRight : 0f), 11, TacSimFace.Label, kickerInk ?? TacSimPalette.TextMuted, 14f, says: false);
            Pen.Says.Insert(0, kicker);
            float room = Room - wide - (wide > 0f ? BesideRight : 0f);
            Pen.Says.Insert(1, title);
            Y = Mathf.Max(TitleTop + Pen.Text(title, Pad, TitleTop, room, 22, TacSimFace.Title, line: TitleLine, says: false) + UnderTitle, foot + Gap);
        }

        /// <summary>A sentence over the whole width, or nothing for none.</summary>
        internal void Say(string words, Color? ink = null, TacSimFace face = TacSimFace.Body, int size = 13)
        {
            if (string.IsNullOrEmpty(words)) return;
            Y += Pen.Text(words, Pad, Y, Room, size, face, ink);
        }

        /// <summary>A sentence with a rule at its left, such as a line of the server.</summary>
        internal void Line(string words, TacSimKitLine.Tone tone)
        {
            if (string.IsNullOrEmpty(words)) return;
            Y += Pen.Line(words, tone, Pad, Y, Room);
        }

        internal void Space(float height = Gap) => Y += height;

        /// <summary>A place of this height for a part of the page's own.</summary>
        /// <returns>Where it begins.</returns>
        internal float Take(float height)
        {
            float at = Y;
            Y += height;
            return at;
        }

        /// <summary>A button in the row at the foot, behind the others. Its number tells it apart, and it keeps its width while it waits and after it has gone.</summary>
        /// <param name="then">What stands behind its deed while it waits: all that moves by itself.</param>
        internal void Button(TacSimAct act, string then = null, float height = TacSimKitButton.Normal, float least = 0f)
        {
            if (act == null || !act.Offered) return;
            string id = act.Id ?? act.Label;
            if (!_made.TryGetValue(id, out var button) || button.Height != height)
            {
                if (button != null) button.Root.gameObject.SetActive(false);
                _made[id] = button = new TacSimKitButton(_into, $"Helm_{id}", _font, _desk, height, ownLine: false, listens: false) { Fills = true };
            }
            _row.Add(new Row { Act = act, Button = button, Width = Mathf.Max(least, button.WidthFor(act)) });
            if (_desk.IsArmed(act)) _then = then;
        }

        /// <summary>A reason under the buttons that no act has, whole. Those of the acts come by themselves, each once.</summary>
        internal void Why(string plain, TacSimKitLine.Tone tone = TacSimKitLine.Tone.Reason)
        {
            if (!string.IsNullOrEmpty(plain) && !_why.Exists(line => line.Plain == plain)) _why.Add((plain, tone));
        }

        /// <summary>Words that open a window, at the right end of the place for the reasons. One of them at most.</summary>
        internal void Link(string words, System.Action open) => _link = (words, open);

        /// <summary>Draws the foot, and takes off the screen what this draw has not used.</summary>
        /// <returns>The height of the whole panel.</returns>
        internal float End()
        {
            foreach (var button in _made.Values.Where(one => !_row.Exists(row => row.Button == one))) TacSimKitWords.Switch(button.Root, false);
            string deed = null;
            foreach (var row in _row)
            {
                row.Button.Show(row.Act, row.Width);
                Pen.Says.Add(row.Button.Says);
                if (row.Button.State == TacSimKitState.Armed) deed = TacSimKitCard.Joined(row.Button.Line, _then);
                else Why(row.Button.Line);
            }

            // From the lower edge up, so each part is measured before the height is known.
            float linkWide = _link is { } link ? Pen.WidthOf(link.Words, face: TacSimFace.Strong) + 16f : 0f;
            var rows = Rows();
            float whyHigh = _why.Sum(line => Measure(line.Plain, Room - linkWide)) + Mathf.Max(0, _why.Count - 1) * BetweenReasons;
            bool hasFoot = _row.Count > 0 || _why.Count > 0 || _link != null;
            float place = !hasFoot ? 0f : Mathf.Max(_row.Count > 0 ? ReasonPlace : TacSimPagePen.Body, whyHigh);
            float buttons = rows.Sum(row => row.Max(one => one.Button.Height)) + Mathf.Max(0, rows.Count - 1) * Gap;
            float deedHigh = deed == null ? 0f : Measure(deed, Room);
            float foot = (deed == null ? 0f : deedHigh + OverButtons) + (buttons > 0f ? buttons + UnderButtons : 0f) + place;
            float high = Mathf.Max(TacSimHelmDesk.Least, Y + (foot > 0f ? OverButtons + foot : 0f) + PadFoot);

            float y = high - PadFoot - foot;
            if (deed != null) y += Pen.Line(deed, TacSimKitLine.Tone.Deed, Pad, y, Room) + OverButtons;
            foreach (var row in rows)
            {
                float x = Pad, tall = row.Max(one => one.Button.Height);
                foreach (var one in row)
                {
                    one.Button.Root.anchoredPosition = new Vector2(x, -y - (tall - one.Button.Height) / 2f);
                    x += Mathf.Min(one.Width, Room) + BetweenButtons;
                }
                y += tall + Gap;
            }
            if (rows.Count > 0) y += UnderButtons - Gap;
            if (_link is { } opens) Pen.Link(opens.Words, _width - Pad, y, opens.Open);
            foreach (var (plain, tone) in _why) y += Pen.Line(plain, tone, Pad, y, Room - linkWide) + BetweenReasons;
            Pen.End();
            Words = string.Join("\n", Pen.Says);
            return high;
        }

        private TacSimKitLine _measure;
        private float Measure(string plain, float width)
        {
            _measure ??= new TacSimKitLine(_into, _font);
            float high = _measure.Show(plain, TacSimKitLine.Tone.Reason, width);
            _measure.Show(null, TacSimKitLine.Tone.Reason, 0f);
            return high;
        }

        /// <summary>The buttons that stand beside each other. One that has no room goes under them.</summary>
        private List<List<Row>> Rows()
        {
            var rows = new List<List<Row>>();
            float left = 0f;
            foreach (var one in _row)
            {
                if (rows.Count == 0 || one.Width > left)
                {
                    rows.Add(new List<Row>());
                    left = Room;
                }
                rows[rows.Count - 1].Add(one);
                left -= one.Width + BetweenButtons;
            }
            return rows;
        }
    }
}
