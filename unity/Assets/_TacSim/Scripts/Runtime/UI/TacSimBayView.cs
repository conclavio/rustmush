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
    /// Brings the sentence of a second press into the list when the row of its act is the last that can be seen: nobody confirms what they could not read.
    /// It does so once for each first press, so that the player can scroll away again.
    /// </summary>
    internal sealed class TacSimArmedRow
    {
        private string _shown;

        /// <summary>Right after a draw of the list.</summary>
        internal void Look(TacSimKitList list, float height)
        {
            string armed = list.Table.Armed?.Key;
            if (armed == _shown) return;
            _shown = armed;
            if (armed != null && list.Deed is { } deed && deed.Needs > height) list.Show(armed);
        }
    }

    /// <summary>
    /// The ship bay: the hulls that the player can have worked on, how the open one is, its work with boxes to tick, its parts and magazines, and the foot
    /// with the two orders. What the rows say is in <see cref="TacSimBayTable"/>. Nothing is ticked for the player.
    /// </summary>
    internal sealed class TacSimBayView : ITacSimDeskPage
    {
        internal const string PageName = "BayPage", PillName = "BayHull", ButtonName = "BayFoot_", NoHull = "No ship and no rig of yours is here.", NotTold = "The bay tells you nothing of that hull.";
        private const float UnderPills = 10f, TextLine = 18f, SmallLine = 16f, LineGap = 4f, OverMeters = 10f, MeterGap = 16f, MeterRowGap = 8f, UnderMeters = 12f, OverFoot = 12f, MoreHigh = 20f, LeastList = 120f, OrderLeast = 230f;
        private const int MostColumns = 6;

        private readonly TacSimHudController _hud;
        private readonly TacSimWorksTab _works;
        private readonly Font _font;
        private readonly RectTransform _root;
        private readonly List<TacSimKitPills> _pills = new List<TacSimKitPills>();
        private readonly Text _condition, _stands, _noSections, _measureName, _measureFigure;
        private readonly List<TacSimKitLine> _lines = new List<TacSimKitLine>();
        private readonly List<TacSimKitMeter> _meters = new List<TacSimKitMeter>();
        private readonly TacSimKitList _list;
        private readonly Image _rule;
        private readonly TacSimKitFoot _foot;
        /// <summary>The list, whose first hull alone has everything, and the whole row of another one.</summary>
        private readonly PortFeedPane _hulls = new PortFeedPane(TacSimBayDesk.Feed, TacSimBayDesk.Section), _other = new PortFeedPane(TacSimBayDesk.Feed, TacSimBayDesk.Section);
        private readonly List<string> _ticks = new List<string>();
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        private JsonNode _asks, _readFrom, _hold;
        /// <summary>The number of the hull that the player picked, or null for the first of the list.</summary>
        private string _hull;
        private bool _isShown, _counts;
        private float _readAt, _looksAt;
        private int _linesUsed;

        internal TacSimBayView(TacSimHudController hud, TacSimWorksTab works, Font font)
        {
            (_hud, _works, _font) = (hud, works, font);
            _root = TacSimKitChoices.Root(works.Host.Into, PageName);
            Text Says(int size, TacSimFace face, Color ink)
            {
                var text = TacSimBarParts.Word(_root, font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, TextAnchor.UpperLeft, ink);
                TacSimFonts.Wear(text, face);
                TacSimKitWords.OpenLines(text);
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                return text;
            }
            _condition = Says(13, TacSimFace.Strong, TacSimPalette.Text);
            _stands = Says(12, TacSimFace.Body, TacSimPalette.TextMuted);
            _noSections = Says(12, TacSimFace.Body, TacSimPalette.TextMuted);
            // They are never seen: they tell how wide the words of a bar are.
            _measureName = Says(13, TacSimFace.Body, TacSimPalette.Text);
            _measureFigure = Says(13, TacSimFace.Number, TacSimPalette.Text);
            TacSimKitWords.Switch(_measureName, false);
            TacSimKitWords.Switch(_measureFigure, false);
            _list = new TacSimKitList(TacSimBarParts.Box(_root, "BayList"), font, works.Acts, Ask, TacSimBayTable.WorkColumns, TacSimKitTable.Low);
            _list.Table.MoreColumns = new IReadOnlyList<TacSimKitColumn>[] { TacSimBayTable.PartColumns };
            _rule = TacSimPanelColumn.Hairline(_root);
            _foot = new TacSimKitFoot(_root, ButtonName, font, works.Acts);
            TacSimKitWords.Switch(_root, false);
        }

        // ---- For the tests ----------------------------------------------------------------------------------------------

        internal TacSimBaySheet Sheet { get; private set; }
        internal TacSimKitList List => _list;
        internal TacSimKitFoot Foot => _foot;
        internal IReadOnlyList<string> Ticks => _ticks;
        /// <summary>The bars as they read, each on a line.</summary>
        internal string Meters => string.Join("\n", _meters.Where(meter => meter.Root.gameObject.activeSelf).Select(meter => meter.Says));

        // ---- Which hull -------------------------------------------------------------------------------------------------

        private PortSectionView ListView => _hulls.View(TacSimBayDesk.Section);
        private List<JsonNode> Hulls => TacSimFeedWords.Rows(ListView.Data);
        /// <summary>The number of a hull other than the first, whose whole row has to be asked for, or null.</summary>
        private string Other => _hull != null && Hulls.FirstOrDefault()?.Str("hull_id") != _hull ? _hull : null;
        private PortSectionView View => (Other != null ? _other : _hulls).View(TacSimBayDesk.Section);

        private void Pick(string hull)
        {
            string open = _hull ?? Hulls.FirstOrDefault()?.Str("hull_id");
            if (hull == open) return;
            _hull = hull;
            _ticks.Clear();
            // A first press on the work of one hull does not wait beside that of another.
            _works.Acts.Disarm();
            _list.ToTop();
            _works.Acts.RowsMoved();
            FollowFeeds();
            _works.Draw();
        }

        private void Tick(string selector)
        {
            if (!_ticks.Remove(selector)) _ticks.Add(selector);
            _works.Draw();
        }

        // ---- As a page --------------------------------------------------------------------------------------------------

        public string Title => "Ship bay";
        public string Line => null;
        public string Words => TacSimPlanView.WordsOn(_root);

        public void SetShown(bool on)
        {
            _isShown = on;
            TacSimKitWords.Switch(_root, on);
            FollowFeeds();
        }

        private void FollowFeeds()
        {
            _hulls.Follow(_isShown, _works.Feeds);
            string other = Other;
            // A pane compares its parameters by reference, so they are made once for each hull.
            if (other != null && _asks?.Str("hull_id") != other) _asks = TacSimBayDesk.OfHull(other);
            _other.Follow(_isShown && other != null, _works.Feeds, _asks);
        }

        public void Follow()
        {
            FollowFeeds();
            // What the bay can do hangs on the hold, and no hint tells the bay of that.
            var hold = _hud.Trade?.ShipView?.Data;
            if (!ReferenceEquals(hold, _hold))
            {
                bool isFirst = _hold == null;
                _hold = hold;
                if (!isFirst && hold != null) Ask();
            }
            if (!_counts || Time.unscaledTime < _looksAt) return;
            _looksAt = Time.unscaledTime + 1f;
            _works.Draw();
        }

        public bool Leaves() => false;
        public void Ask() => _hulls.Refresh();

        public void Reset()
        {
            (_hull, _asks, _readFrom, _hold, Sheet) = (null, null, null, null, null);
            _ticks.Clear();
            _list.ToTop();
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        private void Wire(TacSimAct act)
        {
            act.Reads = () => View;
            act.After = Ask;
        }

        public void Draw(Vector2 size)
        {
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            var hulls = Hulls;
            // It is no longer here, such as a rig that was launched.
            if (_hull != null && ListView.State == PortSectionState.Data && !hulls.Exists(one => one.Str("hull_id") == _hull))
            {
                _hull = null;
                _ticks.Clear();
            }
            var view = View;
            var row = TacSimFeedWords.Rows(view.Data).FirstOrDefault();
            if (row != null && !ReferenceEquals(view.Data, _readFrom)) (_readFrom, _readAt) = (view.Data, Time.unscaledTime);
            Sheet = row == null ? null : TacSimBayTable.Of(row, new TacSimBayAsks
            {
                Ticks = _ticks, Tick = Tick, IsOut = _works.Acts.IsOut, Refused = _works.State.Refusals.Of, Passed = Math.Max(0d, Time.unscaledTime - _readAt) * TacSimIcRate.Now, Wire = Wire,
            });
            _counts = row != null && row["last_order"].Str("status") == "open";

            float y = DrawHulls(hulls, size.x);
            y = DrawHead(hulls, y, size.x);
            DrawFoot(row);
            float foot = _foot.High(size.x), below = foot > 0f ? foot + OverFoot : 0f, high = Mathf.Max(LeastList, size.y - y - below);
            _list.Place(0f, y, size.x, high);
            // The list has the states around the rows. What the server cut is told beside the hulls, since this is one of them.
            var shown = row == null ? view : new PortSectionView(view.State, row, view.Frame, view.Old, view.Trouble, view.FailedAsk);
            bool isList = view.Data?["rows"].AsArray() != null;
            _list.Draw(shown, row != null ? Sheet.Rows : isList ? new List<TacSimKitTableRow>() : null, Other != null ? NotTold : NoHull);
            _armed.Look(_list, high);
            TacSimKitWords.Switch(_rule, foot > 0f);
            TacSimPanelColumn.Stand(_rule.rectTransform, 0f, y + high, size.x, 1f);
            _foot.Lay(0f, y + high + OverFoot);
        }

        /// <summary>A pill for each hull, in the order of the server. Those that have no room go under the others.</summary>
        private float DrawHulls(List<JsonNode> hulls, float width)
        {
            string on = _hull ?? hulls.FirstOrDefault()?.Str("hull_id");
            var choices = hulls.ConvertAll(hull => new TacSimKitChoice(hull.Str("hull_id"), TacSimBayDesk.Said(hull, "hull_name"), TacSimBayTable.IsRig(hull) ? "rig" : "ship"));
            float y = 0f;
            int used = 0;
            for (int from = 0; from < choices.Count;)
            {
                if (used == _pills.Count) _pills.Add(new TacSimKitPills(_root, $"{PillName}{used}", _font, Pick));
                var pills = _pills[used++];
                TacSimKitWords.Switch(pills.Root, true);
                int count = choices.Count - from;
                for (; count > 0; count--)
                {
                    pills.Show(choices.GetRange(from, count), on);
                    if (pills.LayOut(0f, y) <= width || count == 1) break;
                }
                from += count;
                y += TacSimKitPills.Height + 6f;
            }
            for (int i = used; i < _pills.Count; i++) TacSimKitWords.Switch(_pills[i].Root, false);
            return used > 0 ? y - 6f + UnderPills : 0f;
        }

        private float DrawHead(List<JsonNode> hulls, float y, float width)
        {
            _linesUsed = 0;
            float Write(Text text, string words, float line)
            {
                bool any = !string.IsNullOrEmpty(words);
                TacSimKitWords.Switch(text, any);
                if (!any) return 0f;
                float high = line * TacSimKitWords.Lines(text, words, width);
                TacSimPanelColumn.Stand(text.rectTransform, 0f, y, width, high);
                return high + LineGap;
            }
            void Say(string words, TacSimKitLine.Tone tone)
            {
                if (string.IsNullOrEmpty(words)) return;
                if (_linesUsed == _lines.Count) _lines.Add(new TacSimKitLine(_root, _font));
                var line = _lines[_linesUsed++];
                float high = line.Show(words, tone, width);
                line.Root.anchoredPosition = new Vector2(0f, -y);
                y += high + LineGap + 2f;
            }
            string cut = ListView.Data is { } list ? TacSimFeedWords.CutLine(list) : null;
            Say(cut, TacSimKitLine.Tone.Quiet);
            y += Write(_condition, Sheet?.Condition, TextLine);
            y += Write(_stands, Sheet?.Stands, SmallLine);
            foreach (var (words, isBad) in Sheet?.Warnings ?? new List<(string, bool)>()) Say(words, isBad ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason);
            Say(Sheet?.Held, TacSimKitLine.Tone.Reason);
            for (int i = _linesUsed; i < _lines.Count; i++) _lines[i].Show(null, TacSimKitLine.Tone.Quiet, 0f);
            y += Write(_noSections, Sheet?.NoSections, SmallLine);
            y = DrawMeters(y, width);
            return Sheet != null ? y + UnderMeters : y;
        }

        /// <summary>The sections beside each other, as many in a row as leaves each its whole name.</summary>
        private float DrawMeters(float y, float width)
        {
            var sections = Sheet?.Sections ?? new List<TacSimBaySection>();
            for (int i = sections.Count; i < _meters.Count; i++) TacSimKitWords.Switch(_meters[i].Root, false);
            if (sections.Count == 0) return y;
            float WidthOf(Text text, string words)
            {
                text.text = words ?? string.Empty;
                return Mathf.Ceil(text.preferredWidth);
            }
            float need = sections.Max(one => WidthOf(_measureName, one.Name) + WidthOf(_measureFigure, one.Figure ?? TacSimKitMeter.Unknown) + (one.Word == null ? 0f : WidthOf(_measureName, one.Word) + 6f)) + 12f;
            int columns = Mathf.Clamp(Mathf.FloorToInt((width + MeterGap) / (need + MeterGap)), 1, Mathf.Min(MostColumns, Mathf.Max(1, sections.Count)));
            float wide = Mathf.Floor((width - (columns - 1) * MeterGap) / columns);
            y += OverMeters;
            for (int from = 0; from < sections.Count; from += columns)
            {
                float high = TacSimKitMeter.Height + (Sheet.CanTickArmor ? MoreHigh : 0f);
                for (int i = from; i < Mathf.Min(from + columns, sections.Count); i++)
                {
                    if (i == _meters.Count) _meters.Add(new TacSimKitMeter(_root, _font));
                    var (meter, one) = (_meters[i], sections[i]);
                    TacSimKitWords.Switch(meter.Root, true);
                    high = Mathf.Max(high, meter.Show(one.Name, one.Figure, one.Share, one.More, one.MoreWords, wide, one.Word));
                    meter.Root.anchoredPosition = new Vector2((i - from) * (wide + MeterGap), -y);
                }
                y += high + MeterRowGap;
            }
            return y - MeterRowGap;
        }

        private void DrawFoot(JsonNode row)
        {
            _foot.Begin();
            if (Sheet == null) return;
            _foot.Button(Sheet.Order, least: OrderLeast);
            _foot.Button(Sheet.All);
            var facility = row["facility"];
            string shop = facility.Str("workshop_name");
            var walk = _hud.WalkTo(facility.Str("room_entry", null), $"the {(string.IsNullOrEmpty(shop) ? "workshop" : shop)}");
            if (walk != null) walk.Kind = TacSimKitKind.Leads;
            _foot.Button(walk);
            _foot.Why(Sheet.Refused, TacSimKitLine.Tone.Refused);
            // One of the two, so that the foot is as high with a tick as without.
            if (Sheet.Order?.Reason != TacSimBayTable.TickFirst) _foot.Why(Sheet.OneAtATime, TacSimKitLine.Tone.Quiet);
        }
    }
}
