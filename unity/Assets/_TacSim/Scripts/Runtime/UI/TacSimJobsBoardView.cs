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
    /// The job board of a port (board 11-1): whose board, the kinds of jobs with how many there are, and the jobs in the order of the server. What the rows say is in
    /// <see cref="TacSimJobRows"/>.
    /// </summary>
    internal sealed class TacSimJobsBoardView : TacSimJobsPage
    {
        internal const string PageName = "JobsBoard", ListName = "JobList", BoxName = "JobsPort", MenuName = "JobsPorts", PillsName = "JobsKind", OnlyMineName = "JobsOnlyMine";
        internal const string Here = "here", All = "all", OnlyMine = "Only what I can take", Away = "You are not at a market. Choose whose board to read.", NoMarket = "you are at no market", NoneToTake = "You can take none of these jobs now.";
        private const string BoardOf = "Board of", Acts = "job:", PickPort = "Pick a port";
        private const float BoxWide = 210f, BesideLabel = 12f, UnderBox = 6f, UnderPills = 10f, TickWords = 28f, SmallLine = 16f, LeastList = 120f;

        private readonly TacSimPagePen _pen;
        private readonly TacSimKitBox _box;
        private readonly TacSimKitMenu _menu;
        private readonly TacSimKitPills _pills;
        private readonly RectTransform _onlyMine;
        private readonly TacSimKitTick _tick;
        private readonly Text _tickWords;
        private readonly TacSimKitList _list;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        /// <summary>The ship or the rig that the player picked for each escort, by the job.</summary>
        private readonly Dictionary<string, string> _guards = new Dictionary<string, string>();
        private float _boxAt;
        private Vector2 _size;

        internal TacSimJobsBoardView(TacSimHudController hud, TacSimDeskTab tab, TacSimJobsState state, Font font) : base(hud, tab, state, font, PageName)
        {
            _pen = new TacSimPagePen(Root, font);
            _list = ListOf(ListName, TacSimJobRows.Columns);
            _list.Table.MoreColumns = new[] { TacSimJobRows.GuardColumns };
            _box = new TacSimKitBox(Root, BoxName, font, OpenPorts);
            _pills = new TacSimKitPills(Root, PillsName, font, id => Turn(State.Venue, id == All ? null : id));
            _menu = new TacSimKitMenu(tab.Host.Lists, MenuName, font, id => Turn(id == Here ? null : id, State.Kind));
            _menu.OnLeft += Redraw;
            var button = TacSimBarParts.Flat(Root, OnlyMineName, () =>
            {
                State.OnlyMine = !State.OnlyMine;
                RowsTurn();
            });
            _onlyMine = (RectTransform)button.transform;
            _tick = new TacSimKitTick(_onlyMine);
            TacSimPanelColumn.Stand(_tick.Root, 0f, (TacSimKitBox.Height - TacSimKitTick.Size) / 2f, TacSimKitTick.Size, TacSimKitTick.Size);
            _tickWords = TacSimBarParts.Word(_onlyMine, font, OnlyMine, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextSecondary);
        }

        internal TacSimKitList List => _list;
        internal TacSimKitBox Box => _box;
        internal TacSimKitMenu Menu => _menu;
        public override string Title => "Job board";

        // ---- What the player picks --------------------------------------------------------------------------------------

        /// <summary>Another board, or another kind of jobs. What was pressed once on the last one is dropped.</summary>
        internal void Turn(string venue, string kind)
        {
            State.Ask(venue, kind);
            Tab.Refusals.Turned(Acts);
            RowsTurn();
        }

        private void RowsTurn()
        {
            Tab.Acts.Disarm();
            Tab.Acts.RowsMoved();
            _list.ToTop();
            Redraw();
        }

        /// <summary>Another ship or rig for an escort is another act.</summary>
        internal void PickGuard(string job, string hull)
        {
            _guards[job] = hull;
            Tab.Refusals.Turned($"job:{job}:take");
            Tab.Acts.Disarm();
            Redraw();
        }

        private void OpenPorts()
        {
            if (!_menu.Leave()) _menu.Open(new Vector2(_boxAt, TacSimKitBox.Height + TacSimKitBox.UnderBox), new Rect(Vector2.zero, _size), null, Ports(), Picked);
            Redraw();
        }

        /// <summary>`Here`, and each port with a market by name.</summary>
        private List<TacSimKitChoice> Ports()
        {
            var ports = new List<TacSimKitChoice> { new TacSimKitChoice(Here, HereWords, whyOff: IsAway ? NoMarket : null) };
            ports.AddRange(TacSimReference.MarketPortIds.Select(id => new TacSimKitChoice(id, TacSimReference.PortName(id))).OrderBy(port => port.Words, StringComparer.OrdinalIgnoreCase));
            return ports;
        }

        // ---- Where the player stands ------------------------------------------------------------------------------------

        /// <summary>Each answer of the feed says at which market the player stands, whosever board it has.</summary>
        private JsonNode Place => State.Board.Frame ?? State.Work.Frame;
        private bool IsAway => Place is { } frame && TacSimTreasury.IsNullField(frame, "venue");
        /// <summary>The port that has the check in the list. Without a market and without a pick there is none.</summary>
        private string Picked => State.Venue ?? (IsAway ? null : Here);
        private string HereWords => !IsAway && Place is { } frame && TacSimTreasury.IsText(frame, "port_name") ? $"Here: {frame.Str("port_name")}" : "Here";

        /// <summary>The trip that the player picked and the departures that are left on the filed plan. The port of a quest is none of them.</summary>
        internal static HashSet<string> PlanPorts(TacSimHudController hud)
        {
            var ports = new HashSet<string>();
            if (TacSimHelmTrip.VenueOf(hud) is { } trip) ports.Add(trip.Venue);
            foreach (var step in hud.SailingPlan.Steps.Where(step => step.What.Str("kind") == "depart"))
                if (TacSimDeparting.Of(step.What) is { To: { Length: > 0 } to }) ports.Add(to);
            return ports;
        }

        // ---- As a page --------------------------------------------------------------------------------------------------

        public override void SetShown(bool on)
        {
            if (!on) Tab.Refusals.Turned(Acts);
            base.SetShown(on);
        }

        public override void Follow()
        {
            if (_menu.Root.gameObject.activeSelf) _menu.Follow();
        }

        public override bool Leaves() => _menu.Leave();

        public override void Reset()
        {
            base.Reset();
            _guards.Clear();
            _list.ToTop();
        }

        protected override void DrawPage(Vector2 size)
        {
            _size = size;
            var view = State.Board;
            bool has = view.Data != null, isAway = IsAway && State.Venue == null;
            // Before the first answer one list stands over the whole page. A board that the player picked keeps its box, so that they can pick another one.
            bool hasBox = has || State.Whole != null || State.Venue != null;
            _pen.Begin();
            float top = hasBox ? DrawBox(size.x, isAway) : 0f;
            TacSimKitWords.Switch(_box.Root, hasBox);
            var rows = has ? RowsOf(view) : null;
            bool hasPills = hasBox && !isAway && (State.Whole != null || has);
            TacSimKitWords.Switch(_pills.Root, hasPills);
            TacSimKitWords.Switch(_onlyMine, hasPills);
            if (hasPills) top = DrawPills(view.Data, rows, top, size.x);
            else if (!hasBox) _menu.Leave();
            _pen.End();

            float high = Mathf.Max(LeastList, size.y - top);
            _list.Place(0f, top, size.x, high);
            string empty = null;
            _list.Draw(Alone(view), has && view.Data["rows"].AsArray() != null ? TableOf(view, rows, isAway, out empty) : null, empty ?? string.Empty);
            _armed.Look(_list, high);
        }

        private float DrawBox(float width, bool isAway)
        {
            _pen.Label(BoardOf, 0f, 11f);
            _boxAt = Mathf.Ceil(_pen.WidthOf(BoardOf.ToUpperInvariant(), 11, TacSimFace.Label)) + BesideLabel;
            _box.Show(new TacSimKitBoxLook { Words = State.Venue != null ? TacSimReference.PortName(State.Venue) : isAway ? null : HereWords, Hint = PickPort, IsOpen = _menu.IsOpen });
            _box.LayOut(_boxAt, 0f, BoxWide);
            if (_menu.IsOpen) _menu.Write(Ports(), Picked);
            _tick.Show(State.OnlyMine ? TacSimTick.On : TacSimTick.Off);
            float wide = TickWords + Mathf.Ceil(_tickWords.preferredWidth);
            TacSimKitChoices.Place(_onlyMine, width - wide, 0f, wide, TacSimKitBox.Height);
            TacSimPanelColumn.Stand(_tickWords.rectTransform, TickWords, 0f, wide - TickWords, TacSimKitBox.Height);
            return TacSimKitBox.Height + UnderBox;
        }

        /// <summary>The kinds with how many there are. Of a board that was cut, or that cannot be read whole, only what the server counted has a number.</summary>
        private float DrawPills(JsonNode board, List<JsonNode> shown, float y, float width)
        {
            var whole = State.Whole;
            var all = TacSimFeedWords.Rows(whole);
            bool counts = whole != null && !whole.Bool("more_posted") && !whole.Bool("truncated") && !IsUnreadable(whole) && whole["rows"].AsArray() != null;
            string With(string words, int? many) => many is { } known ? $"{words} {Count(known)}" : words;
            var pills = new List<TacSimKitChoice> { new TacSimKitChoice(All, With("All", State.CountOf(TacSimJobsSection.Board))) };
            pills.AddRange(TacSimJobWords.AllKinds.Select(kind => new TacSimKitChoice(kind, With(TacSimJobWords.NameOf(kind), counts ? all.Count(row => row.Str("kind") == kind) : (int?)null))));
            _pills.Show(pills, State.Kind ?? All);
            _pills.LayOut(0f, y);
            if (board != null && shown != null)
            {
                string says = board["total"].IsNumber && !IsUnreadable(board) ? $"{Count(shown.Count)} of {TacSimTradeWords.Count(board.Long("total"))} shown" : $"{Count(shown.Count)} shown";
                _pen.Text(says, 0f, y + 6f, 0f, 12, ink: TacSimPalette.TextMuted, line: SmallLine, rightEnd: width);
            }
            return y + TacSimKitPills.Height + UnderPills;
        }

        /// <summary>The rows of the picked kind, and of those what stays with the tick. They are in the order of the server.</summary>
        private List<JsonNode> RowsOf(PortSectionView view) => TacSimFeedWords.Rows(view.Data).FindAll(row => (State.Kind == null || row.Str("kind") == State.Kind) && TacSimJobRows.Stays(row, State.OnlyMine));

        private List<TacSimKitTableRow> TableOf(PortSectionView view, List<JsonNode> shown, bool isAway, out string empty)
        {
            var all = TacSimFeedWords.Rows(view.Data);
            bool hidden = State.OnlyMine && all.Exists(row => State.Kind == null || row.Str("kind") == State.Kind), unreadable = IsUnreadable(view.Data);
            empty = isAway ? Away : hidden ? NoneToTake : unreadable ? NotAllRead : TacSimJobRows.NoneOf(State.Kind);
            var look = LookOn(view);
            (look.GuardOf, look.PickGuard, look.PlanPorts) = (job => _guards.TryGetValue(job, out string hull) ? hull : null, PickGuard, PlanPorts(Hud));
            look.Write = who =>
            {
                Hud.CloseTradeTerminal();
                Hud.PrefillChatInput($"page {who}=");
            };
            look.Wire = act => State.Wire(act, () => State.Board, TacSimJobsSection.InHand);
            Counts = shown.Exists(row => row["term"].Str("kind") == "by");
            var rows = TacSimJobRows.Board(shown, all, look);
            if (unreadable && rows.Count > 0) rows.Add(new TacSimKitTableRow { Key = "left", Says = NotAllRead });
            return rows;
        }
    }
}
