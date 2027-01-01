using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using Time = TacSim.Time;

namespace TacSim.UI
{
    /// <summary>The panel of the helm on a landing pad: what each rig does or where it rests, the next step of the quest, and `Depart`.</summary>
    internal sealed class TacSimHelmPad : TacSimHelmTripPage
    {
        private readonly List<TacSimKitWork> _works = new List<TacSimKitWork>();
        private readonly Font _font;
        /// <summary>How far each act was when it was last drawn. Within one act the line never goes back.</summary>
        private readonly Dictionary<int, (string Kind, long Started, float Done)> _done = new Dictionary<int, (string, long, float)>();
        private int _changes = -1;
        private float _nextAt;

        internal TacSimHelmPad(TacSimHudController hud, Font font) : base(hud, font, "HelmPad") => _font = font;

        private TacSimRigBoard Rigs => Hud.Trade.Rigs;

        public override void Follow()
        {
            base.Follow();
            // What a rig does counts down by the clock of the game, and the map tells anew where it stands.
            if (Rigs.Changes != _changes || Time.unscaledTime >= _nextAt && Rigs.Rigs.Any(rig => rig.AtWork)) Hud.Helm.Draw();
        }

        protected override void Write(TacSimHelmTrip trip)
        {
            var trade = Hud.Trade;
            (_changes, _nextAt) = (Rigs.Changes, Time.unscaledTime + 1f);
            string port = trade.ShipPortName;
            Head("On the pad", port.Length == 0 ? "Settled on the pad" : $"Settled on the pad at {port}", trip);

            var busy = Rigs.Rigs.Where(rig => rig.AtWork).ToList();
            for (int i = 0; i < Mathf.Max(busy.Count, _works.Count); i++)
            {
                if (i == _works.Count) _works.Add(new TacSimKitWork(Root, _font));
                if (i < busy.Count) Show(_works[i], busy[i]);
                else _works[i].Show(null, null, null, 0f);
            }
            if (busy.Count == 0) Pen.Say(TacSimPadRule.LockLine(port, Hud.ShipHasBay() && !Rigs.NoneAboard), TacSimPalette.TextMuted);
            Pen.Space(4f);
            foreach (var rig in Rigs.Rigs.Where(rig => !rig.AtWork)) Pen.Say(RestWords(rig));
            if (Rigs.NoneAboard) Pen.Say(TacSimPadRule.NoRigLine);
            if (trip != null)
            {
                Pen.Space(4f);
                Pen.Say(TacSimTripActs.Joined(NeedWords(trip.Passage), TacSimTripActs.Duty(trip.Passage)), TacSimPalette.TextMuted);
                SayPlan(trip);
            }

            var (does, home) = (default(TacSimPadAct), (string)null);
            bool hasStep = Hud.QuestJournal != null && Hud.QuestJournal.TryGetPadStep(out does, out home);
            bool isHome = hasStep && does.Step == TacSimPadStep.FlyHome, isOnTheWayHome = isHome && trip?.Venue == home;
            var step = hasStep && does.Step != TacSimPadStep.Wait && !isOnTheWayHome ? StepOf(does, home) : null;
            // The step of the quest has its own one. A rig that is at work says so in its row, and the next one that stands idle can come in meanwhile.
            var away = Rigs.IdleOutside;
            var recover = away == null || hasStep && (does.Step == TacSimPadStep.Recover || trip == null && does.Step != TacSimPadStep.Wait) ? null : TacSimTripActs.RigOf(Hud, "helm", away.Slot);
            // Of two rigs each has an act of its own, so that the second one is not taken for sent with the first.
            if (recover != null) (recover.Id, recover.GoesOnce) = (RecoverId(away.Slot), true);
            var depart = TacSimHelmDepart.Of(Hud, trip, isOnTheWayHome);
            // The view of the ground sends nothing. It is open to who only wants to look, and the order that opens it again may be far off.
            var look = Rigs.AnyOnSite && trade.SiteOfShip.Length > 0 ? new TacSimAct { Id = ShowRigId, Label = "Show the rig", Local = () => Hud.SendCommand(TacSimGround.ShowRig) } : null;
            // Nothing is sold on a pad, and the rig has its button here.
            Foot(depart.WithoutHelp(), (step, TacSimKitButton.Primary, TacSimHelmPen.StepWidth), (recover, TacSimKitButton.Normal, 0f), (look, TacSimKitButton.Normal, 0f));
        }

        internal const string ShowRigId = "helm:show_rig";

        internal static string RecoverId(int slot) => $"helm:rig:{slot}";

        private TacSimAct StepOf(TacSimPadAct does, string home)
        {
            var act = new TacSimAct { Id = $"helm:{does.Step}", Label = does.Said, Kind = TacSimKitKind.Quest, IsOfQuest = true };
            // It only picks the trip. `Depart` is an act of its own.
            if (does.Step == TacSimPadStep.FlyHome) act.Local = () => PickTrip(home);
            else
            {
                string busy = Hud.RigProgress == null ? null : Hud.RigProgress.WhyNot(does.Command);
                (act.Command, act.Reason, act.GoesOnce) = (string.IsNullOrEmpty(busy) ? does.Command : null, string.IsNullOrEmpty(busy) ? null : busy, true);
            }
            return act;
        }

        private void Show(TacSimKitWork row, TacSimRigBoard.Rig rig)
        {
            var doing = rig.Doing;
            // An older server says only when the act ends, and a plan between two steps has no time.
            string words = doing != null ? $"Rig {rig.Slot}: {doing.Words}" : rig.Line, time = doing?.TimeLeft(Rigs.Clock.Now);
            float? done = null;
            if (doing?.StartedIc is { } from && doing.DueIc is { } due && Rigs.Clock.Now is { } now)
            {
                float its = due > from ? Mathf.Clamp01((float)((now - from) / (due - from))) : 1f;
                if (_done.TryGetValue(rig.Slot, out var was) && was.Kind == doing.Kind && was.Started == from) its = Mathf.Max(its, was.Done);
                _done[rig.Slot] = (doing.Kind, from, its);
                done = its;
            }
            TacSimKitChoices.Place(row.Root, TacSimHelmPen.Pad, Pen.Take(TacSimKitWork.Height), Pen.Room, TacSimKitWork.Height);
            row.Show(words, time, done, Pen.Room);
            Pen.Pen.Says.Add(row.Says);
            Pen.Space(4f);
        }

        /// <summary>`Rig 1: out at (146, 178), charge 95%, hopper empty.` What nobody has told is left out, and a charge that is missing alone is `unknown`.</summary>
        internal static string RestWords(TacSimRigBoard.Rig rig)
        {
            var parts = new List<string>(3);
            if (rig.State.Length > 0) parts.Add(rig.InBay ? "in the bay" : rig.Cell is { } at ? $"{rig.State} at ({at.X}, {at.Y})" : rig.State);
            if (rig.ChargePct is { } charge) parts.Add($"charge {charge}%");
            else if (rig.Hopper != null) parts.Add("charge unknown");
            if (rig.Hopper is { } hopper) parts.Add(hopper.Kg == 0L ? "hopper empty" : $"hopper {TacSimTradeWords.Thousands(hopper.Kg)} of {TacSimTradeWords.Thousands(hopper.CapacityKg)} t");
            return parts.Count == 0 ? null : $"Rig {rig.Slot}: {string.Join(", ", parts)}.";
        }

        /// <summary>`Fuel 71 t, needs 1 t. Provisions 118 crew-days, needs 1.`, or null while nobody has said what the trip takes.</summary>
        internal static string NeedWords(TacSimPassage passage)
        {
            string fuel = passage.TankNeededT is { } tonnes ? $"Fuel {TacSimNeedBars.Count(passage.TankT)} t, needs {TacSimNeedBars.Count(tonnes)} t." : null;
            string stores = passage.StoresNeededDays is { } days ? $"Provisions {(passage.StoresDays is { } has ? TacSimChartWords.CrewDays(has) : "? crew-days")}, needs {TacSimNeedBars.Count(days)}." : null;
            return TacSimTripActs.Joined(fuel, stores);
        }
    }
}
