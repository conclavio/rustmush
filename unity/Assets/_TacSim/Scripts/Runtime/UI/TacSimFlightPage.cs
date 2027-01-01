using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The page Departure of a ship that is on its way, or that stopped there (boards B4 and B5): the time that is left, what the drive does, the
    /// flight leg by leg, and under it the orders that wait for the port ahead. A ship that is cleared and still lies at its berth has the orders
    /// alone here, since nobody knows its hours yet. Nothing on it is pressed but the way to the plan.
    /// </summary>
    internal sealed class TacSimFlightPage
    {
        internal const string OrdersName = "FlightOrders", CardName = "FlightCard", UnknownTime = TacSimHelmWords.UnknownTime, ForThePort = "New orders for the port ahead can be added there:", OpenThePlan = "Open the plan";
        internal const float LeastCard = 252f;
        private const float Pad = 23f, Right = 431f, LeftWide = 380f, UnderCard = 22f, LegRow = 24f, LegLine = 18f, MarkSize = 12f;
        private static readonly TacSimKitColumn[] Columns =
        {
            new TacSimKitColumn { Head = "#", Least = 44f, IsRight = true }, new TacSimKitColumn { Head = "Order, in the order they run", Grows = true }, new TacSimKitColumn { Head = "State", Least = 128f, IsRight = true }, new TacSimKitColumn { Air = 0f },
        };

        private readonly TacSimHudController _hud;
        private readonly RectTransform _root, _card;
        private readonly TacSimPagePen _onCard, _under;
        private readonly TacSimKitFlightBar _bar;
        private readonly TacSimKitList _orders;
        private readonly RectTransform _ordersBox;
        private long _countdown = -1;

        internal TacSimFlightPage(TacSimHudController hud, RectTransform into, Font font, TacSimKitDesk desk)
        {
            _hud = hud;
            _root = TacSimKitChoices.Root(into, "FlightPage");
            _card = TacSimLogPanel.Framed(_root, CardName, 5f, TacSimPalette.Raised(0.07f), TacSimPalette.Hairline);
            _onCard = new TacSimPagePen(_card, font);
            _under = new TacSimPagePen(_root, font);
            _bar = new TacSimKitFlightBar(_card, font);
            _ordersBox = TacSimBarParts.Box(_root, OrdersName);
            _orders = new TacSimKitList(_ordersBox, font, desk, () => hud.AskAgainFor(TacSimSailingPage.Plan), Columns, TacSimKitTable.Low);
            SetShown(false);
        }

        internal TacSimKitFlightBar Bar => _bar;
        internal bool IsShown { get; private set; }
        internal IEnumerable<string> Words => !IsShown ? Enumerable.Empty<string>() : (_card.gameObject.activeSelf ? _onCard.Says : new List<string>()).Concat(_under.Says).Concat(_ordersBox.gameObject.activeSelf ? _orders.Table.Shown : Array.Empty<string>());

        internal void SetShown(bool on)
        {
            IsShown = on;
            TacSimKitWords.Switch(_root, on);
        }

        // ---- What is read -------------------------------------------------------------------------------------------

        /// <summary>The row of the ship in `hulls`, or null while nobody has said.</summary>
        internal static JsonNode RowOf(TacSimHudController hud)
        {
            var view = hud.HullsView;
            return view.State != PortSectionState.Data ? null : view.Data["rows"].AsArray()?.FirstOrDefault(row => row.Bool("is_commanded"));
        }

        /// <summary>The passage of the ship, leg by leg, or null while nobody has said.</summary>
        internal static TacSimPassageNow NowOf(TacSimHudController hud) => RowOf(hud) is { } row ? TacSimPassageNow.Of(row, hud.HullsView.Frame, PassedSince(hud)) : null;

        /// <summary>The passage that the ship is cleared for and has not begun, or null.</summary>
        internal static TacSimPassagePending PendingOf(TacSimHudController hud) => RowOf(hud) is { } row ? TacSimPassagePending.Of(row, hud.HullsView.Frame, PassedSince(hud)) : null;

        /// <summary>The real seconds since the answer with the legs came, without those of an encounter: it stops the passage.</summary>
        private static double PassedSince(TacSimHudController hud) =>
            Math.Max(0.0, TacSimTravelFeeds.SecondsSince(hud.HullsView.Frame, Time.unscaledTime) - (hud.Trade?.VoyageClockHeldFor(Time.unscaledTime) ?? 0f));

        /// <summary>`4 h 00 min`, `1 d 4 h`, and `33:20` or `8:12` for less than an hour, as at the helm.</summary>
        internal static string TimeLeft(long seconds) => seconds < 0L ? UnknownTime : TacSimHelmWords.TimeLeft(seconds);

        /// <summary>Where each leg ends, by the times of the legs themselves. Null when the server did not say all of them.</summary>
        internal static List<float> SharesOf(JsonNode legs)
        {
            var secs = (legs.AsArray() ?? new List<JsonNode>()).Select(leg => leg["ic_secs"].IsNumber ? leg.Long("ic_secs") : 0L).ToList();
            if (secs.Count == 0 || secs.Exists(one => one <= 0L)) return null;
            double all = secs.Sum(), at = 0.0;
            return secs.Select((one, i) => i == secs.Count - 1 ? 1f : (float)((at += one) / all)).ToList();
        }

        /// <summary>How much of a flight that stopped lies behind it: the legs that are done. Null for none, and while nobody knows how long they are.</summary>
        internal static float? PassedOf(TacSimPassageNow passage, IReadOnlyList<float> legs)
        {
            int done = passage.Legs.TakeWhile(leg => leg.IsDone == true).Count();
            return done == 0 || legs == null || done > legs.Count ? (float?)null : legs[done - 1];
        }

        private long Remaining => _hud.Trade.GetRemainingRealSeconds(Time.unscaledTime);

        /// <summary>In each frame: under an hour the seconds count down.</summary>
        internal bool WantsDraw => IsShown && Remaining is var left && left >= 0L && left < 3_600L && left != _countdown;

        // ---- Drawing ------------------------------------------------------------------------------------------------

        /// <param name="isCleared">The ship still lies at its berth.</param>
        internal void Draw(Vector2 size, TacSimPassageNow passage, bool isCleared)
        {
            SetShown(true);
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            TacSimKitWords.Switch(_card, !isCleared);
            _countdown = Remaining;
            float y = 0f;
            if (!isCleared)
            {
                float high = DrawCard(size.x, passage);
                TacSimKitChoices.Place(_card, 0f, 0f, size.x, high);
                y = high + UnderCard;
            }
            DrawPlan(y, size, isAhead: passage?.IsStopped != true);
        }

        private float DrawCard(float width, TacSimPassageNow passage)
        {
            var (trade, pen) = (_hud.Trade, _onCard);
            bool isStopped = passage?.IsStopped == true;
            float wide = width - Right - Pad;
            pen.Begin();
            float left;
            if (isStopped)
            {
                left = Pad;
                left += pen.Line(passage.StoppedWords[0], TacSimKitLine.Tone.Refused, Pad, left, LeftWide) + 9f;
                left += pen.Text(passage.StoppedWords[1], Pad, left, LeftWide);
            }
            else
            {
                long secs = Remaining, now = TacSimOwnTime.Now;
                pen.Label("Time left", Pad, Pad);
                pen.Text(TimeLeft(secs), Pad, 46f, LeftWide, secs < 0L ? 22 : 34, TacSimFace.Readout, line: 38f);
                if (secs > 0L) pen.Text($"there {TacSimOwnTime.Clock(now + secs)} {TacSimOwnTime.Day(now + secs, now)}", Pad, 92f, LeftWide);
                left = 92f + TacSimPagePen.Body;
                if (trade.VoyageFlight is { } flight)
                {
                    pen.Label("The drive", Pad, 136f);
                    left = 157f + pen.Text(flight.NowWords(trade.GetVoyageProgress01()), Pad, 157f, LeftWide, 16, TacSimFace.Strong, line: 22f);
                }
            }

            pen.Label("The flight", Right, Pad);
            var parts = isStopped ? null : trade.VoyageFlight?.Parts;
            var legs = parts != null ? TacSimKitFlightBar.LegsOf(parts) : RowOf(_hud) is { } row ? SharesOf(row["voyage"]["legs"]) : null;
            _bar.Show(parts, legs, isStopped ? (float?)null : trade.GetVoyageProgress01(), wide, isStopped ? PassedOf(passage, legs) : null);
            TacSimKitChoices.Place(_bar.Root, Right, 54f, wide, _bar.Root.sizeDelta.y);
            float y = 111f;
            for (int i = 0; i < (passage?.Legs.Count ?? 0); i++)
            {
                var leg = passage.Legs[i];
                bool isPassed = leg.IsDone == true, isMissed = !isPassed && isStopped;
                pen.Mark(isPassed ? TacSimPanelShapes.Of(TacSimPanelShape.Disc) : isMissed ? TacSimBarParts.Of(TacSimBarParts.Shape.Cross) : TacSimPanelShapes.Of(TacSimPanelShape.Ring),
                    isPassed ? TacSimPalette.Green : isMissed ? TacSimPalette.Red : TacSimPalette.TextMuted, Right, y + 3f, MarkSize);
                string says = passage.LegSays(i);
                float its = pen.Text(says, 0f, y, 0f, 13, isPassed || isMissed ? TacSimFace.Strong : TacSimFace.Body, isPassed ? TacSimPalette.Green : isMissed ? TacSimPalette.Red : TacSimPalette.Text, rightEnd: Right + wide, joins: passage.LegName(i));
                pen.Text(passage.LegName(i), Right + MarkSize + 14f, y, wide - MarkSize - 14f - its - 12f, says: false);
                y += LegRow;
            }
            if (!isStopped && TakesWords(passage) is { } takes)
            {
                y += 10f;
                pen.Hairline(Right, y, wide);
                y += 14f;
                y += pen.Text(takes, Right, y, wide);
            }
            pen.End();
            return Mathf.Max(LeastCard, Mathf.Max(y, left) + Pad);
        }

        /// <summary>What the whole trip takes, as it was cleared. Whether it is out of the tank yet is not said here: the client does not know.</summary>
        internal static string TakesWords(TacSimPassageNow passage)
        {
            if (passage == null) return null;
            var takes = new List<string>(2);
            if (passage.DepartedBurnT is { } burn) takes.Add($"{TacSimTradeWords.Count(burn)} t of fuel");
            if (passage.DepartedCrewDays is { } days) takes.Add($"{TacSimChartWords.CrewDays(days)} of provisions");
            return takes.Count == 0 ? null : $"This trip takes {string.Join(" and ", takes)}.";
        }

        // ---- The orders ---------------------------------------------------------------------------------------------

        /// <param name="isAhead">The ship goes on to a port. One that stopped has none ahead.</param>
        private void DrawPlan(float y, Vector2 size, bool isAhead)
        {
            var plan = _hud.SailingPlan;
            var pen = _under;
            pen.Begin();
            float top = y, beside = size.x - pen.WidthOf(OpenThePlan, face: TacSimFace.Strong) - 12f;
            // Beside the card of a place it has no room for the sentence, and the link says enough.
            string forIt = isAhead && size.x > 800f ? ForThePort : null;
            float title = beside - (forIt == null ? 0f : pen.WidthOf(forIt) + 24f);
            y += pen.Text(plan.Title.Length > 0 ? plan.Title : TacSimSailingPlan.NotRead, 0f, y, title, 14, TacSimFace.Strong, line: 20f);
            pen.Text(forIt, 0f, top + 1f, 0f, ink: TacSimPalette.TextMuted, rightEnd: beside);
            pen.Link(OpenThePlan, size.x, top + 1f, () => _hud.Sailing.Show(TacSimSailingPage.Plan));
            if (plan.NextDue.Length > 0) y += 4f + pen.Text(plan.NextDue, 0f, y + 4f, size.x, ink: TacSimPalette.TextMuted);
            // The order says only that it is held, or that it tries again. Why stands over all of them, as on the page with the plan.
            if (plan.StandsStill is { } still) y += 8f + pen.Line(still.Why, still.Tone, 0f, y + 8f, size.x);
            pen.End();
            y += 10f;
            bool any = plan.Steps.Count > 0;
            TacSimKitWords.Switch(_ordersBox, any);
            if (!any) return;
            _orders.Place(0f, y, size.x, Mathf.Max(0f, size.y - y));
            _orders.Draw(_hud.HullsView, plan.Steps.Select((step, i) => OrderOf(plan, step, i)).ToList(), string.Empty);
        }

        private TacSimKitTableRow OrderOf(TacSimSailingPlan plan, TacSimSailingStep step, int at) => new TacSimKitTableRow
        {
            Key = step.Id?.ToString() ?? $"at:{at}",
            Cells = new[]
            {
                new TacSimKitCell { Words = step.Id?.ToString() ?? "?", IsFigure = true, Ink = TacSimKitInk.Quiet },
                new TacSimKitCell { Words = step.Summary, IsStrong = true, Second = $"{step.Where} · {step.Waits}" },
                new TacSimKitCell { Tag = (step.State, step.IsHeld ? TacSimKitTone.Bad : step.IsAtCounter || step.State == "next" ? TacSimKitTone.Live : TacSimKitTone.Plain) },
            },
        };
    }

    /// <summary>
    /// Writes a page part by part. The objects are kept and used again in their order, and what a draw does not use goes off the screen at its end.
    /// </summary>
    internal sealed class TacSimPagePen
    {
        /// <summary>A line of letters of 13.</summary>
        internal const float Body = 18f;
        internal const string LinkName = "PageLink";

        private sealed class LinkPart
        {
            public RectTransform Root;
            public Text Words;
            public Image Line;
            public Action Open;
        }

        private readonly RectTransform _into;
        private readonly Font _font;
        private readonly List<Text> _texts = new List<Text>();
        private readonly List<Image> _images = new List<Image>();
        private readonly List<TacSimKitLine> _lines = new List<TacSimKitLine>();
        private readonly List<LinkPart> _links = new List<LinkPart>();
        private int _text, _image, _line, _link;

        internal TacSimPagePen(RectTransform into, Font font) => (_into, _font) = (into, font);

        /// <summary>All that it wrote since <see cref="Begin"/>, a line each.</summary>
        internal List<string> Says { get; } = new List<string>();

        internal void Begin()
        {
            (_text, _image, _line, _link) = (0, 0, 0, 0);
            Says.Clear();
        }

        internal void End()
        {
            for (int i = _text; i < _texts.Count; i++) TacSimKitWords.Switch(_texts[i], false);
            for (int i = _image; i < _images.Count; i++) TacSimKitWords.Switch(_images[i], false);
            for (int i = _line; i < _lines.Count; i++) _lines[i].Show(null, TacSimKitLine.Tone.Quiet, 0f);
            for (int i = _link; i < _links.Count; i++) TacSimKitWords.Switch(_links[i].Root, false);
        }

        private Text Next(int size, TacSimFace face, Color ink, bool wraps)
        {
            if (_text == _texts.Count)
            {
                var made = TacSimBarParts.Word(_into, _font, string.Empty, size, FontStyle.Normal, TextAnchor.UpperLeft, ink);
                _texts.Add(made);
            }
            var text = _texts[_text++];
            TacSimKitWords.Switch(text, true);
            if (text.fontSize != size) text.fontSize = size;
            if (!TacSimFonts.Wear(text, face)) text.fontStyle = TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal;
            TacSimKitWords.OpenLines(text);
            var mode = wraps ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            if (text.horizontalOverflow != mode) text.horizontalOverflow = mode;
            if (!text.color.Equals(ink)) text.color = ink;
            return text;
        }

        /// <summary>Words that wrap at this width.</summary>
        /// <param name="rightEnd">Where they end, on one line. They have the width that they need then, and that is what comes back.</param>
        /// <param name="joins">What stands before them in <see cref="Says"/>, on the same line.</param>
        /// <param name="says">False for words that another part has put into <see cref="Says"/>.</param>
        /// <returns>Their height, or their width with a right end.</returns>
        internal float Text(string words, float x, float y, float width, int size = 13, TacSimFace face = TacSimFace.Body, Color? ink = null, float line = Body, float? rightEnd = null, string joins = null, bool says = true)
        {
            if (string.IsNullOrEmpty(words)) return 0f;
            var text = Next(size, face, ink ?? TacSimPalette.Text, rightEnd == null);
            if (says) Says.Add(joins == null ? words : $"{joins} {words}");
            if (rightEnd is { } end)
            {
                text.text = words;
                float wide = Mathf.Ceil(text.preferredWidth);
                TacSimPanelColumn.Stand(text.rectTransform, end - wide, y, wide, line);
                return wide;
            }
            float high = line * TacSimKitWords.Lines(text, words, width);
            TacSimPanelColumn.Stand(text.rectTransform, x, y, width, high);
            return high;
        }

        /// <summary>How wide words are on one line. They are written and go with the next ones.</summary>
        internal float WidthOf(string words, int size = 13, TacSimFace face = TacSimFace.Body)
        {
            if (string.IsNullOrEmpty(words)) return 0f;
            var text = Next(size, face, TacSimPalette.Text, false);
            text.text = words;
            _text--;
            return Mathf.Ceil(text.preferredWidth);
        }

        /// <summary>A small caption in capitals.</summary>
        internal void Label(string words, float x, float y)
        {
            var text = Next(11, TacSimFace.Label, TacSimPalette.TextMuted, false);
            text.text = words.ToUpperInvariant();
            Says.Add(words);
            TacSimPanelColumn.Stand(text.rectTransform, x, y, Mathf.Ceil(text.preferredWidth), 14f);
        }

        /// <summary>A sentence with a rule at its left.</summary>
        internal float Line(string words, TacSimKitLine.Tone tone, float x, float y, float width)
        {
            if (string.IsNullOrEmpty(words)) return 0f;
            if (_line == _lines.Count) _lines.Add(new TacSimKitLine(_into, _font));
            var line = _lines[_line++];
            float high = line.Show(words, tone, width);
            line.Root.anchoredPosition = new Vector2(x, -y);
            Says.Add(words);
            return high;
        }

        internal void Box(float x, float y, float width, float height, Color ink) => Put(null, ink, x, y, width, height);
        internal void Hairline(float x, float y, float width) => Put(null, TacSimPalette.Hairline, x, y, width, 1f);
        internal void Mark(Sprite shape, Color ink, float x, float y, float size) => Put(shape, ink, x, y, size, size);

        private void Put(Sprite sprite, Color ink, float x, float y, float width, float height)
        {
            if (_image == _images.Count)
            {
                var made = TacSimBarParts.Box(_into, "PageMark").gameObject.AddComponent<Image>();
                made.raycastTarget = false;
                _images.Add(made);
            }
            var image = _images[_image++];
            TacSimKitWords.Switch(image, true);
            if (image.sprite != sprite) image.sprite = sprite;
            image.color = ink;
            TacSimPanelColumn.Stand(image.rectTransform, x, y, width, height);
        }

        /// <summary>Words with a line under them that open something, with their right end here.</summary>
        /// <returns>Their width.</returns>
        internal float Link(string words, float rightEnd, float y, Action open)
        {
            if (_link == _links.Count) _links.Add(Make());
            var link = _links[_link++];
            TacSimKitWords.Switch(link.Root, true);
            link.Open = open;
            link.Words.text = words;
            Says.Add(words);
            float wide = Mathf.Ceil(link.Words.preferredWidth);
            TacSimPanelColumn.Stand(link.Root, rightEnd - wide, y, wide, Body);
            TacSimPanelColumn.Stand(link.Words.rectTransform, 0f, 0f, wide, Body);
            TacSimPanelColumn.Stand(link.Line.rectTransform, 0f, Body - 2f, wide, 1f);
            return wide;
        }

        private LinkPart Make()
        {
            var link = new LinkPart { Root = TacSimBarParts.Box(_into, LinkName) };
            var fill = link.Root.gameObject.AddComponent<Image>();
            fill.color = TacSimBarParts.Clear;
            var button = link.Root.gameObject.AddComponent<Button>();
            button.targetGraphic = fill;
            button.onClick.AddListener(() => link.Open?.Invoke());
            link.Words = TacSimBarParts.Word(link.Root, _font, string.Empty, 13, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.Cyan);
            TacSimKitWords.OpenLines(link.Words);
            link.Line = TacSimBarParts.Box(link.Root, "Underline").gameObject.AddComponent<Image>();
            link.Line.raycastTarget = false;
            link.Line.color = TacSimPalette.Cyan;
            link.Root.gameObject.AddComponent<TacSimLogTouch>().On = (over, _) =>
            {
                link.Words.color = over ? TacSimPalette.CyanLight : TacSimPalette.Cyan;
                link.Line.color = link.Words.color;
            };
            return link;
        }
    }
}
