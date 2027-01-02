using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The jobs that the player posted or took, in one list over the whole page (board 11-2). What the rows say is in <see cref="TacSimInHandRows"/>.</summary>
    internal sealed class TacSimInHandView : TacSimJobsPage
    {
        internal const string PageName = "JobsInHand", ListName = "WorkList";
        private const int StateColumn = 1;
        private const string Acts = "job:";

        private readonly TacSimKitList _list;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();

        internal TacSimInHandView(TacSimHudController hud, TacSimDeskTab tab, TacSimJobsState state, Font font) : base(hud, tab, state, font, PageName)
        {
            _list = ListOf(ListName, TacSimInHandRows.Columns);
            _list.Table.PartColumn = StateColumn;
            _list.Table.MakePart = into => new TacSimPocketsPart(into, font);
        }

        internal TacSimKitList List => _list;
        public override string Title => TacSimJobsSections.NameOf(TacSimJobsSection.InHand);
        public override string Line => State.CountOf(TacSimJobsSection.InHand) is { } many && many > 0 ? $"{Count(many)} {(many == 1 ? "job" : "jobs")}" : null;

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

        protected override void DrawPage(Vector2 size)
        {
            var view = State.Work;
            var jobs = TacSimFeedWords.Rows(view.Data);
            var look = LookOn(view);
            look.Wire = act => State.Wire(act, () => State.Work, TacSimJobsSection.InHand);
            Counts = TacSimInHandRows.Counts(jobs, look);
            var rows = view.Data?["rows"].AsArray() == null ? null : TacSimInHandRows.Of(jobs, look);
            bool unreadable = view.Data != null && IsUnreadable(view.Data);
            if (unreadable && jobs.Count > 0) rows.Add(new TacSimKitTableRow { Key = "left", Says = NotAllRead });
            _list.Place(0f, 0f, size.x, size.y);
            _list.Draw(view, rows, unreadable ? NotAllRead : TacSimInHandRows.None);
            _armed.Look(_list, size.y);
        }
    }
}
