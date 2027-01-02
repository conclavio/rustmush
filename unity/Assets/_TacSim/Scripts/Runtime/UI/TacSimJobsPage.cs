using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>What the rows of the tab Jobs &amp; crew need beside an answer: how old it is, what the player picked, and how an act is sent.</summary>
    internal sealed class TacSimJobsLook
    {
        internal JsonNode Frame = JsonNode.Null;
        /// <summary>How many real seconds ago the answer came.</summary>
        internal double Passed;
        /// <summary>What the server said at once against an act, by its id.</summary>
        internal Func<string, string> RefusalOf = _ => null;
        /// <summary>Gives an act the section that says when it is done, and switches it off over an old answer.</summary>
        internal Func<TacSimAct, TacSimAct> Wire = act => act;
        /// <summary>The ship or the rig that the player picked for the escort with this number, by its id, or null.</summary>
        internal Func<string, string> GuardOf = _ => null;
        internal Action<string, string> PickGuard = (_, __) => { };
        /// <summary>Begins a page to somebody in the line of the log.</summary>
        internal Action<string> Write = _ => { };
        /// <summary>The ports that the player means to go to: the trip that is picked, and the departures that are left on the filed plan.</summary>
        internal ICollection<string> PlanPorts = Array.Empty<string>();

        /// <summary>The act as it is sent, with what the server said against it under the row.</summary>
        internal void Put(TacSimKitTableRow row, params TacSimAct[] acts)
        {
            row.Acts = acts.Where(act => act != null).Select(Wire).ToArray();
            string refused = row.Acts.Select(act => RefusalOf(act.Id)).FirstOrDefault(words => words != null);
            if (refused != null) (row.Under, row.IsRefused) = (refused, true);
        }
    }

    /// <summary>What every page of the tab Jobs &amp; crew has: its place, its name and when it is seen. It asks for nothing itself (<see cref="TacSimJobsState"/>).</summary>
    internal abstract class TacSimJobsPage : ITacSimDeskPage
    {
        protected readonly TacSimHudController Hud;
        protected readonly TacSimDeskTab Tab;
        protected readonly TacSimJobsState State;
        protected readonly Font Font;
        protected readonly RectTransform Root;
        private bool _isDrawing;
        private float _ticksAt;

        protected TacSimJobsPage(TacSimHudController hud, TacSimDeskTab tab, TacSimJobsState state, Font font, string name)
        {
            (Hud, Tab, State, Font) = (hud, tab, state, font);
            Root = TacSimKitChoices.Root(tab.Host.Into, name);
            TacSimKitWords.Switch(Root, false);
            tab.OnFollow += Tick;
        }

        public abstract string Title { get; }
        public virtual string Line => null;
        public string Words => TacSimPlanView.WordsOn(Root);
        protected bool IsShown { get; private set; }
        /// <summary>A time on it runs, so it is drawn once a second.</summary>
        protected bool Counts { get; set; }

        public void Draw(Vector2 size)
        {
            TacSimKitChoices.Place(Root, 0f, 0f, size.x, size.y);
            _isDrawing = true;
            try
            {
                DrawPage(size);
            }
            finally
            {
                _isDrawing = false;
            }
        }

        protected abstract void DrawPage(Vector2 size);

        /// <summary>The player changed something here.</summary>
        protected void Redraw()
        {
            if (IsShown && !_isDrawing) Tab.Draw();
        }

        public virtual void SetShown(bool on)
        {
            IsShown = on;
            if (!on) Leaves();
            TacSimKitWords.Switch(Root, on);
        }

        public virtual void Follow()
        {
        }

        private void Tick()
        {
            if (!IsShown || !Counts || Time.unscaledTime < _ticksAt) return;
            _ticksAt = Time.unscaledTime + 1f;
            Redraw();
        }

        public virtual bool Leaves() => false;

        public void Ask()
        {
        }

        public virtual void Reset() => Leaves();

        protected TacSimKitList ListOf(string name, IReadOnlyList<TacSimKitColumn> columns) => new TacSimKitList(TacSimBarParts.Box(Root, name), Font, Tab.Acts, () => State.AskAgain(), columns, TacSimKitTable.Low);

        protected TacSimJobsLook LookOn(PortSectionView view) => new TacSimJobsLook { Frame = view.Frame ?? JsonNode.Null, Passed = State.PassedOf(view), RefusalOf = Tab.Refusals.Of };

        /// <summary>The same answer for a list whose page says itself how much of it is shown.</summary>
        protected static PortSectionView Alone(PortSectionView view) => view.State != PortSectionState.Data ? view
            : new PortSectionView(PortSectionState.Data, JsonNode.NewObject(), view.Frame, view.Old, view.Trouble, view.FailedAsk);

        internal const string NotAllRead = "A record cannot be read, so there can be more.";
        internal static bool IsUnreadable(JsonNode list) => IsTrue(list, "record_unreadable");
        internal static string Count(int many) => many.ToString(CultureInfo.InvariantCulture);
    }
}
