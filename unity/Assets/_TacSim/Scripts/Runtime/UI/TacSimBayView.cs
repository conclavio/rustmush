using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The ship bay (boards 9b-1 to 9b-3): over two columns the hulls that the player can have worked on and how the open one is, at the left what it is
    /// made of (<see cref="TacSimBayHull"/>), and at the right its work (<see cref="TacSimBayWork"/>). What all of it says is in
    /// <see cref="TacSimBayTable"/>. Nothing is ticked for the player.
    /// </summary>
    internal sealed class TacSimBayView : ITacSimDeskPage
    {
        internal const string PageName = "BayPage", PillName = "BayHull", PlaceName = "BayPlace_", MenuName = "BayStow", StowInId = "bay:stow", NoHull = "No ship and no rig of yours is here.", NotTold = "The bay tells you nothing of that hull.", MayBeOld = "This may be out of date.";
        private const float WorkAt = 356f, PlaceHigh = TacSimKitButton.InCard, UnderPills = 10f, PillGap = 6f, PlaceGap = 8f, BesidePills = 16f, TitleLine = 26f, BesideTitle = 12f, LeastTells = 200f, SmallLine = 16f, LineGap = 6f, UnderHead = 16f;

        private readonly TacSimHudController _hud;
        private readonly TacSimWorksTab _works;
        private readonly Font _font;
        private readonly RectTransform _root;
        private readonly TacSimPagePen _pen;
        private readonly List<TacSimKitPills> _pills = new List<TacSimKitPills>();
        private readonly Dictionary<string, TacSimKitButton> _place = new Dictionary<string, TacSimKitButton>();
        private readonly TacSimKitMenu _menu;
        private readonly TacSimBayHull _left;
        private readonly TacSimBayWork _work;
        /// <summary>The list, whose first hull alone has everything, and the whole row of another one.</summary>
        private readonly PortFeedPane _hulls = new PortFeedPane(TacSimBayDesk.Feed, TacSimBayDesk.Section), _other = new PortFeedPane(TacSimBayDesk.Feed, TacSimBayDesk.Section);
        private readonly List<string> _ticks = new List<string>();
        /// <summary>When each answer was first seen, so that one that stands again after another hull is as old as it is.</summary>
        private readonly ConditionalWeakTable<JsonNode, object> _readAt = new ConditionalWeakTable<JsonNode, object>();
        private JsonNode _asks, _hold;
        /// <summary>The number of the hull that the player picked, or null for the first of the list.</summary>
        private string _hull;
        /// <summary>The hull that was drawn last.</summary>
        private string _openThen;
        private bool _isShown, _counts;
        private float _looksAt;
        private Vector2 _size, _menuAt;

        internal TacSimBayView(TacSimHudController hud, TacSimWorksTab works, Font font)
        {
            (_hud, _works, _font) = (hud, works, font);
            _root = TacSimKitChoices.Root(works.Host.Into, PageName);
            _pen = new TacSimPagePen(_root, font);
            _left = new TacSimBayHull(_root, font, works.Acts, Ask);
            _work = new TacSimBayWork(_root, font, works.Acts, Ask);
            _menu = new TacSimKitMenu(works.Host.Lists, MenuName, font, Stow);
            TacSimKitWords.Switch(_root, false);
        }

        // ---- For the tests ----------------------------------------------------------------------------------------------

        internal TacSimBaySheet Sheet { get; private set; }
        internal TacSimBayHull Left => _left;
        internal TacSimBayWork Work => _work;
        internal TacSimKitMenu Menu => _menu;
        internal IReadOnlyList<string> Ticks => _ticks;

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
            Turned();
            FollowFeeds();
            _works.Draw();
        }

        /// <summary>Another hull stands on the page. What was ticked and pressed was about the one before.</summary>
        private void Turned()
        {
            _ticks.Clear();
            // A first press on the work of one hull does not wait beside that of another.
            _works.Acts.Disarm();
            ToTop();
            _works.Acts.RowsMoved();
        }

        private void ToTop()
        {
            _left.ToTop();
            _work.ToTop();
        }

        private void Tick(string selector)
        {
            if (!_ticks.Remove(selector)) _ticks.Add(selector);
            _works.State.Refusals.Turned(TacSimBayTable.OrderId);
            _works.Draw();
        }

        // ---- As a page --------------------------------------------------------------------------------------------------

        public string Title => "Ship bay";
        public string Line => null;
        public string Words => TacSimPlanView.WordsOn(_root);

        public void SetShown(bool on)
        {
            _isShown = on;
            // The window can have gone first, and then the list no longer counts as open.
            if (!on) _menu.Leave();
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
            if (_menu.Root.gameObject.activeSelf) _menu.Follow();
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

        public bool Leaves() => _menu.IsOpen && _menu.Leave();
        public void Ask() => _hulls.Refresh();

        public void Reset()
        {
            Leaves();
            (_hull, _openThen, _asks, _hold, Sheet) = (null, null, null, null, null);
            _ticks.Clear();
            ToTop();
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        private void Wire(TacSimAct act)
        {
            act.Reads = () => View;
            act.After = Ask;
            act.WaitForNews(View);
        }

        /// <summary>Real seconds since an answer was first seen here.</summary>
        private float AgeOf(JsonNode answer) => answer == null ? 0f : Mathf.Max(0f, Time.unscaledTime - (float)_readAt.GetValue(answer, _ => Time.unscaledTime));

        public void Draw(Vector2 size)
        {
            _size = size;
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            var hulls = Hulls;
            // It is no longer here, such as a rig that was launched.
            if (_hull != null && ListView.State == PortSectionState.Data && !hulls.Exists(one => one.Str("hull_id") == _hull))
            {
                _hull = null;
                _ticks.Clear();
            }
            string open = _hull ?? hulls.FirstOrDefault()?.Str("hull_id");
            if (open != null && open != _openThen)
            {
                // What the server has against the work of one hull does not stand under that of another.
                _works.State.Refusals.Turned("bay:");
                // Without a pick the first hull of the list stands here, and the server can put another one first. The same work has the same name on each.
                if (_openThen != null) Turned();
            }
            _openThen = open ?? _openThen;
            var view = View;
            var row = TacSimFeedWords.Rows(view.Data).FirstOrDefault();
            // An answer about the first hull can come while another one stands here, and its time runs from then on.
            AgeOf(ListView.Data);
            Sheet = row == null ? null : TacSimBayTable.Of(row, new TacSimBayAsks
            {
                Ticks = _ticks, Tick = Tick, IsOut = _works.Acts.IsOut, Refused = _works.State.Refusals.Of, Passed = AgeOf(view.Data) * TacSimIcRate.Now, Wire = Wire,
                Ship = (_hud.Trade?.ShipHullId, _hud.Trade?.ShipHullName), Aboard = _hud.AboardOf, OpenGood = _hud.FindOnExchange,
            });
            _counts = Sheet?.UnderWay != null;

            _pen.Begin();
            float y = DrawHulls(hulls, size.x);
            // While the whole row of another hull is on its way, that of the list fills the head and nothing else.
            y = DrawHead(Sheet ?? (hulls.Find(one => one.Str("hull_id") == open) is { } thin ? TacSimBayTable.Of(thin, new TacSimBayAsks()) : null), y, size.x);
            _pen.End();
            // The server cut the list of the hulls, and that is told beside them: what stands under it is one of them.
            var shown = row == null ? view : new PortSectionView(view.State, row, view.Frame, view.Old, view.Trouble, view.FailedAsk);
            bool hasWork = Sheet != null && Sheet.Work.Count > 0;
            _left.Draw(shown, Sheet, y, size.y - y, saysNotices: !hasWork);
            if (Sheet == null)
            {
                _work.DrawAlone(shown, view.Data?["rows"].AsArray() != null, Other != null ? NotTold : NoHull, y, size);
                return;
            }
            var facility = row["facility"];
            string shop = facility.Str("workshop_name");
            var walk = Sheet.WantsTheWay ? _hud.WalkTo(facility.Str("room_entry", null), $"the {(string.IsNullOrEmpty(shop) ? "workshop" : shop)}") : null;
            _work.Draw(shown, Sheet, walk, WorkAt, y, size);
        }

        /// <summary>A pill for each hull, in the order of the server, and at the right end the way into a bay and out of it. Pills that have no room go under the others.</summary>
        private float DrawHulls(List<JsonNode> hulls, float width)
        {
            var place = PlaceActs();
            float right = width;
            foreach (var act in Enumerable.Reverse(place))
            {
                if (!_place.TryGetValue(act.Id, out var button)) _place.Add(act.Id, button = new TacSimKitButton(_root, PlaceName + act.Id, _font, _works.Acts, PlaceHigh, ownLine: false, listens: false) { Fills = true });
                float wide = button.WidthFor(act);
                button.Show(act, wide);
                button.Root.anchoredPosition = new Vector2(right - wide, 0f);
                right -= wide + PlaceGap;
                if (act.Id == StowInId) _menuAt = new Vector2(width, PlaceHigh + 4f);
            }
            foreach (var (id, button) in _place.Select(one => (one.Key, one.Value)))
                if (!place.Exists(act => act.Id == id)) button.Show(null);
            StandMenu(place.Exists(act => act.Id == StowInId));

            string on = _hull ?? hulls.FirstOrDefault()?.Str("hull_id");
            var choices = hulls.ConvertAll(hull => new TacSimKitChoice(hull.Str("hull_id"), TacSimBayDesk.Said(hull, "hull_name"), TacSimBayTable.IsRig(hull) ? "rig" : "ship"));
            float y = place.Count > 0 ? (PlaceHigh - TacSimKitPills.Height) / 2f : 0f, room = place.Count > 0 ? right - BesidePills + PlaceGap : width;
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
                    if (pills.LayOut(0f, y) <= room || count == 1) break;
                }
                from += count;
                y += TacSimKitPills.Height + PillGap;
            }
            for (int i = used; i < _pills.Count; i++) TacSimKitWords.Switch(_pills[i].Root, false);
            if (used == 0) return 0f;
            y = Mathf.Max(y - PillGap, place.Count > 0 ? PlaceHigh : 0f);
            // Each under the buttons that it is about, whole.
            void Say(string words, TacSimKitLine.Tone tone)
            {
                if (string.IsNullOrEmpty(words)) return;
                float wide = Mathf.Min(width, _pen.WidthOf(words) + 14f);
                y += LineGap + _pen.Line(words, tone, width - wide, y + LineGap, wide);
            }
            foreach (string why in Sheet?.PlaceWhy ?? new List<string>()) Say(why, TacSimKitLine.Tone.Reason);
            Say(Sheet?.PlaceRefused, TacSimKitLine.Tone.Refused);
            return y + UnderPills;
        }

        // ---- Into a bay, and out of it ----------------------------------------------------------------------------------

        private bool IsInMenu(TacSimAct act) => act.Id.StartsWith(TacSimBayTable.StowId, StringComparison.Ordinal);

        /// <summary>A button for each, and with more than two carriers one that opens the list of them.</summary>
        private List<TacSimAct> PlaceActs()
        {
            var all = Sheet?.Place ?? new List<TacSimAct>();
            var carriers = all.FindAll(IsInMenu);
            if (carriers.Count <= TacSimBayTable.MostStowButtons) return all;
            return all.Where(act => !IsInMenu(act)).Append(new TacSimAct { Id = StowInId, Label = "Stow in ...", Local = OpenMenu, IsOut = carriers.Exists(_works.Acts.IsOut) }).ToList();
        }

        private void OpenMenu()
        {
            if (Leaves()) return;
            WriteMenu();
            _menu.Open();
        }

        private void WriteMenu()
        {
            _menu.Write((Sheet?.Place ?? new List<TacSimAct>()).Where(IsInMenu).Select(act => new TacSimKitChoice(act.Id, act.Label.Substring("Stow in ".Length), whyOff: act.IsOn ? _works.Acts.WhyNot : act.Reason ?? _works.Acts.WhyNot ?? MayBeOld)).ToList(), null, "Stow the rig in");
            var size = _menu.LayOut(0f);
            var at = TacSimKitSheet.Within(new Vector2(_menuAt.x - size.x, _menuAt.y), size, new Rect(Vector2.zero, _size));
            _menu.Stand(at.x, at.y, size);
        }

        private void StandMenu(bool has)
        {
            if (!_menu.IsOpen) return;
            if (has) WriteMenu();
            else Leaves();
        }

        private void Stow(string id)
        {
            if (Sheet?.Place.Find(act => act.Id == id) is { } act) _works.Acts.Press(act);
        }

        // ---- The head ---------------------------------------------------------------------------------------------------

        private float DrawHead(TacSimBaySheet sheet, float y, float width)
        {
            void Say(string words, TacSimKitLine.Tone tone)
            {
                if (!string.IsNullOrEmpty(words)) y += _pen.Line(words, tone, 0f, y, width) + LineGap;
            }
            Say(ListView.Data is { } list ? TacSimFeedWords.CutLine(list) : null, TacSimKitLine.Tone.Quiet);
            if (sheet == null) return y;
            float its = _pen.WidthOf(sheet.Title, 20, TacSimFace.Title) + BesideTitle;
            bool beside = width - its >= LeastTells;
            _pen.Text(sheet.Title, 0f, y, width, 20, TacSimFace.Title, line: TitleLine);
            // Its letters stand on one line with those of the name.
            if (beside) y += Mathf.Max(TitleLine, 6f + _pen.Text(sheet.Tells, its, y + 6f, width - its, ink: TacSimPalette.TextSecondary)) + 2f;
            else y += TitleLine + _pen.Text(sheet.Tells, 0f, y + TitleLine, width, ink: TacSimPalette.TextSecondary) + 2f;
            y += _pen.Text(sheet.Stands, 0f, y, width, 12, ink: TacSimPalette.TextMuted, line: SmallLine);
            // That of a hull whose whole row is still out knows too little to warn.
            if (Sheet != null && sheet.Warnings.Count > 0)
            {
                y += LineGap;
                foreach (var (words, isBad) in sheet.Warnings) Say(words, isBad ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason);
                y -= LineGap;
            }
            return y + UnderHead;
        }
    }
}
