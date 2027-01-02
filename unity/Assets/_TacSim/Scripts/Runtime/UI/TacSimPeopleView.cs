using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The people for hire in the room and the player's own crew, in one list over the whole page (board 11-3). What the rows say is in <see cref="TacSimCrewRows"/>.</summary>
    internal sealed class TacSimCrewView : TacSimJobsPage
    {
        internal const string PageName = "JobsCrew", ListName = "CrewList";
        private const string Acts = "crew:", CrewKind = "crew";

        private readonly TacSimKitList _list;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();

        internal TacSimCrewView(TacSimHudController hud, TacSimDeskTab tab, TacSimJobsState state, Font font) : base(hud, tab, state, font, PageName)
        {
            _list = ListOf(ListName, TacSimCrewRows.Columns);
            _list.Table.MoreColumns = new[] { TacSimCrewRows.UnderColumns };
        }

        internal TacSimKitList List => _list;
        public override string Title => TacSimJobsSections.NameOf(TacSimJobsSection.Crew);
        public override string Line => TacSimCrewRows.Line;

        public override void SetShown(bool on)
        {
            if (!on) Tab.Refusals.Turned(Acts);
            base.SetShown(on);
        }

        public override void Reset()
        {
            base.Reset();
            _list.ToTop();
        }

        /// <summary>The players who offer to work at the port where this player stands, as far as its board was read. They stand there and not here, since no command hires them.</summary>
        private (int Many, bool IsAll)? Offered()
        {
            if (!(State.Whole is { } board) || !(Hud.Trade?.ActiveVenue is { Length: > 0 } here) || TacSimTradeAndShipState.ResolveCanonicalVenuePortId(board.Str("venue", string.Empty)) != TacSimTradeAndShipState.ResolveCanonicalVenuePortId(here)) return null;
            return (TacSimFeedWords.Rows(board).FindAll(row => row.Str("kind") == CrewKind && row.Str("side") == "offered").Count, !board.Bool("more_posted") && !board.Bool("truncated") && !IsUnreadable(board));
        }

        protected override void DrawPage(Vector2 size)
        {
            // One question has both lists, so they come and fail together.
            var view = State.ForHire;
            var look = LookOn(view);
            look.Wire = act => State.Wire(act, () => State.Crew, TacSimJobsSection.Crew);
            _list.Place(0f, 0f, size.x, size.y);
            _list.Draw(Alone(view), view.Data == null ? null : TacSimCrewRows.Of(view.Data, State.Crew.Data, look, Offered(), () => Hud.OpenJobs(TacSimJobsSection.Board, CrewKind), () => Hud.OpenMoney(TacSimMoneySection.Debts)), string.Empty);
            _armed.Look(_list, size.y);
        }
    }

    /// <summary>The passages that the player agreed on, and at the foot a tick for those that are over. What the rows say is in <see cref="TacSimPassengerRows"/>.</summary>
    internal sealed class TacSimPassengersView : TacSimJobsPage
    {
        internal const string PageName = "JobsPassengers", ListName = "PassengerList", FinishedName = "JobsFinished", ShowFinished = "Show finished passages";
        private const string Acts = "fare:";
        private const float Gap = 8f, TickWords = 28f;

        private readonly TacSimKitList _list;
        private readonly TacSimPagePen _pen;
        private readonly RectTransform _finished;
        private readonly TacSimKitTick _tick;
        private readonly Text _tickWords;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();

        internal TacSimPassengersView(TacSimHudController hud, TacSimDeskTab tab, TacSimJobsState state, Font font) : base(hud, tab, state, font, PageName)
        {
            _pen = new TacSimPagePen(Root, font);
            _list = ListOf(ListName, TacSimPassengerRows.Columns);
            var button = TacSimBarParts.Flat(Root, FinishedName, () =>
            {
                State.ShowsFinished = !State.ShowsFinished;
                Tab.Acts.Disarm();
                Tab.Acts.RowsMoved();
                _list.ToTop();
                Redraw();
            });
            _finished = (RectTransform)button.transform;
            _tick = new TacSimKitTick(_finished);
            TacSimPanelColumn.Stand(_tick.Root, 0f, (TacSimKitBox.Height - TacSimKitTick.Size) / 2f, TacSimKitTick.Size, TacSimKitTick.Size);
            _tickWords = TacSimBarParts.Word(_finished, font, ShowFinished, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextSecondary);
        }

        internal TacSimKitList List => _list;
        public override string Title => TacSimJobsSections.NameOf(TacSimJobsSection.Passengers);

        public override void SetShown(bool on)
        {
            if (!on) Tab.Refusals.Turned(Acts);
            base.SetShown(on);
        }

        public override void Reset()
        {
            base.Reset();
            _list.ToTop();
        }

        /// <summary>The list with the finished ones once it has come, and until then the one without them.</summary>
        private PortSectionView Shown => State.ShowsFinished && State.Finished.Data != null ? State.Finished : State.Passengers;

        protected override void DrawPage(Vector2 size)
        {
            var view = Shown;
            var passages = TacSimFeedWords.Rows(view.Data);
            var look = LookOn(view);
            look.Wire = act => State.Wire(act, () => Shown, TacSimJobsSection.Passengers);
            Counts = TacSimPassengerRows.Counts(passages, look);
            bool has = view.Data != null, unreadable = has && IsUnreadable(view.Data);
            var rows = view.Data?["rows"].AsArray() == null ? null : TacSimPassengerRows.Of(passages, look);
            if (unreadable && passages.Count > 0) rows.Add(new TacSimKitTableRow { Key = "left", Says = NotAllRead });
            float high = has ? size.y - TacSimKitBox.Height - Gap : size.y;
            _list.Place(0f, 0f, size.x, high);
            _list.Draw(view, rows, unreadable ? NotAllRead : TacSimPassengerRows.None);
            _armed.Look(_list, high);

            _pen.Begin();
            TacSimKitWords.Switch(_finished, has);
            if (has)
            {
                _tick.Show(State.ShowsFinished ? TacSimTick.On : TacSimTick.Off);
                float wide = TickWords + Mathf.Ceil(_tickWords.preferredWidth);
                TacSimKitChoices.Place(_finished, 0f, high + Gap, wide, TacSimKitBox.Height);
                TacSimPanelColumn.Stand(_tickWords.rectTransform, TickWords, 0f, wide - TickWords, TacSimKitBox.Height);
                // They are another question, which can still be out or have failed.
                if (State.ShowsFinished && State.Finished.Data == null) _pen.Text(State.Finished.Notice, wide + 16f, high + Gap + 10f, size.x - wide - 16f, 12, ink: TacSimPalette.TextMuted, line: 16f);
            }
            _pen.End();
        }
    }
}
