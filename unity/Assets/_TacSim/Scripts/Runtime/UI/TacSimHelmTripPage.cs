using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>What the pages of the helm share while the ship lies somewhere: the trip at the right, what it takes, and the row with `Depart`.</summary>
    internal abstract class TacSimHelmTripPage : ITacSimHelmPage
    {
        internal const string NextTrip = "Next trip";

        protected readonly TacSimHudController Hud;
        protected readonly RectTransform Root;
        private readonly RectTransform _figures;
        private readonly CanvasGroup _fade;
        private readonly TacSimPagePen _onFigures;
        private readonly TacSimNeedBars _needs;
        private ((string, TacSimHelmTrip.From)?, string, int, string) _drawnFor;
        private string _row;

        protected TacSimHelmTripPage(TacSimHudController hud, Font font, string name)
        {
            Hud = hud;
            Root = TacSimKitChoices.Root(hud.Helm.Into, name);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            Pen = new TacSimHelmPen(Root, font, hud.Helm.Acts);
            _figures = TacSimKitChoices.Root(Root, "HelmFigures");
            _fade = _figures.gameObject.AddComponent<CanvasGroup>();
            _onFigures = new TacSimPagePen(_figures, font);
            _needs = new TacSimNeedBars(_figures, font, _onFigures);
        }

        internal TacSimHelmPen Pen { get; }
        public string Words => Pen.Words;
        public bool Leaves() => false;

        public virtual void SetShown(bool on)
        {
            TacSimKitWords.Switch(Root, on);
            _row = null;
        }

        /// <summary>The trip can be picked in another window, or given up, without a word of any feed.</summary>
        public virtual void Follow()
        {
            if (!TripNow.Equals(_drawnFor)) Hud.Helm.Draw();
        }

        private ((string, TacSimHelmTrip.From)?, string, int, string) TripNow => (TacSimHelmTrip.VenueOf(Hud), Hud.Trade?.Passages.Arrive, Hud.Trade?.Passages.Throttle ?? 0, Hud.Trade?.PreferredVia);

        public float Draw(float width)
        {
            _drawnFor = TripNow;
            TacSimKitWords.Switch(_figures, false);
            Pen.Begin(width);
            Write(Hud.HelmTrip);
            return Pen.End();
        }

        protected abstract void Write(TacSimHelmTrip trip);

        /// <summary>The place at the left, and the trip at the right.</summary>
        protected void Head(string kicker, string title, TacSimHelmTrip trip)
        {
            if (trip == null) Pen.Head(kicker, title);
            else Pen.Head(kicker, title, NextTrip, trip.Name, trip.Passage.IcSecs is { } secs ? TacSimChartWords.Flight(secs) : null);
        }

        /// <summary>The two bars of the trip, or nothing without figures.</summary>
        protected void Needs(TacSimPassage passage)
        {
            if (passage.TankNeededT == null && passage.StoresNeededDays == null) return;
            TacSimKitWords.Switch(_figures, true);
            _fade.alpha = passage.IsOld ? TacSimKitRows.OldAlpha : 1f;
            _onFigures.Begin();
            float high = _needs.Show(passage, 0f, 0f, Pen.Room);
            _onFigures.End();
            TacSimKitChoices.Place(_figures, TacSimHelmPen.Pad, Pen.Take(high), Pen.Room, high);
            Pen.Pen.Says.AddRange(_onFigures.Says);
            Pen.Space();
        }

        /// <summary>What the filed plan has to say of a departure from here. A trip of the plan says it under its button.</summary>
        protected void SayPlan(TacSimHelmTrip trip)
        {
            if (trip?.Source != TacSimHelmTrip.From.Picked || Hud.SailingPlan.DepartsFor.Length == 0) return;
            Pen.Say(TacSimHelmDepart.PlanSays(Hud.SailingPlan).Plain, TacSimPalette.TextMuted);
        }

        /// <summary>Picks a trip as every window does. It sends nothing, and `Depart` comes in place of the button that was pressed.</summary>
        protected void PickTrip(string port)
        {
            Hud.PickTripTo(port);
            Hud.Helm.Draw();
        }

        /// <param name="first">The acts before `Depart`, each with its height and its least width, or null.</param>
        protected void Foot(TacSimHelmDepart depart, params (TacSimAct Act, float Height, float Least)[] first)
        {
            var row = first.Where(one => one.Act != null).ToList();
            if (depart?.Helps != null) row.Add((depart.Helps, TacSimKitButton.Normal, 0f));
            foreach (var (act, height, least) in row) Pen.Button(act, height: height, least: least);
            if (depart != null)
            {
                Pen.Button(depart.Depart, depart.Then);
                foreach (var (plain, tone) in depart.Why) Pen.Why(plain, tone);
                if (depart.Link is { } link) Pen.Link(link.Words, link.Open);
            }
            string ids = string.Join(" ", row.Select(one => one.Act.Id).Append(depart?.Depart.Id));
            // Another button can lie under the mouse now.
            if (_row != null && _row != ids) Hud.Helm.Acts.RowsMoved();
            _row = ids;
        }
    }
}
