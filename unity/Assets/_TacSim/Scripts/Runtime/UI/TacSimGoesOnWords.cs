using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// What stands on the line over the slots of a rig, the lowest row first. Plain data, out of <see cref="TacSimGround"/>. Each reason for an act that is
    /// off stands here once: no connection, no map, an open field, what the rig does now, or what the drill itself has against it.
    /// </summary>
    internal static class TacSimGoesOnWords
    {
        internal const string NoConnection = "No connection";

        /// <summary>A row, and the act that its time and its bar go by, or null.</summary>
        internal readonly struct Entry
        {
            internal readonly TacSimGoesOnRow Row;
            internal readonly TacSimRigDoing Doing;
            internal Entry(TacSimGoesOnRow row, TacSimRigDoing doing = null) => (Row, Doing) = (row, doing);
        }

        internal static IReadOnlyList<Entry> Of(TacSimGround ground, string noConnection)
        {
            var rows = new List<Entry>();
            var board = ground.Board;
            var picked = ground.RigNow(ground.Slot);
            bool isStill = ground.IsStill, saysClock = TacSimIcRate.IsStopped;
            void Trouble(string words, string sentence) => rows.Add(new Entry(new TacSimGoesOnRow { Words = words, Sentence = sentence, IsRed = true }));
            void Work(TacSimGroundWords.RigNow rig, string sentence)
            {
                if (saysClock) sentence = string.IsNullOrEmpty(sentence) ? TacSimGroundWords.ClockStands : $"{TacSimGroundWords.ClockStands} {sentence}";
                saysClock = false;
                rows.Add(new Entry(new TacSimGoesOnRow { Words = $"Rig {rig.Slot}: {Act(rig)}", Time = rig.Doing?.TimeLeft(ground.Now), Done01 = Done(rig.Doing, ground.Now), Sentence = sentence, IsOld = isStill }, rig.Doing));
            }

            if (isStill) Trouble(NoConnection, noConnection ?? ground.Acts.WhyNot);
            else if (RefusalOf(ground) is { } refused) Trouble($"Rig {ground.RefusedRig}: order refused", refused);
            if (ground.Site == null)
            {
                if (!isStill) rows.Add(new Entry(new TacSimGoesOnRow { Words = "The ground", Sentence = ground.WhyBlind }));
                return rows;
            }
            if (board?.Field is { } field) Trouble(field.OnButton, field.Line);
            if (AtWork(picked)) Work(picked, isStill ? null : TacSimGroundWords.Holds(picked));
            else if (!isStill && WhyOff(ground, picked) is { } why) rows.Add(new Entry(new TacSimGoesOnRow { Words = $"Rig {ground.Slot}", Sentence = why }));
            foreach (var rig in (board?.Rigs ?? Enumerable.Empty<TacSimRigBoard.Rig>()).Where(rig => rig.Slot != ground.Slot).Select(rig => ground.RigNow(rig.Slot)).Where(AtWork)) Work(rig, null);
            return rows;
        }

        private static bool AtWork(TacSimGroundWords.RigNow rig) => rig.Doing != null || rig.WorksPlan;

        /// <summary>The refusal of the next core stands on the card of the drill, and that of a plan in its form, beside the button that was pressed.</summary>
        private static string RefusalOf(TacSimGround ground) => ground.RefusedId is not { } id || id == TacSimGround.DeeperId || id == TacSimGround.FilePlanId && ground.Plans ? null : ground.Refusals.Of(id);

        /// <summary>Why a slot is off that nothing holds: the ramp is up, or the drill has nothing to do here. Words that stand elsewhere on the screen are not said again.</summary>
        private static string WhyOff(TacSimGround ground, TacSimGroundWords.RigNow rig)
        {
            string line = ground.Board?.Field?.Line;
            // The card of the drill says its own.
            foreach (var act in new[] { ground.Scan, ground.HasDrillCard ? null : ground.Deeper ?? ground.Mine, rig.IsInBay ? ground.Launch : ground.Home })
                if (act?.Reason is { Length: > 0 } why && why != line) return why;
            return null;
        }

        /// <summary>`Mining metal ore at J45, cycle 1 of 4`, `Coring K65`, `Driving`, and `on plan 1` between two steps.</summary>
        internal static string Act(TacSimGroundWords.RigNow rig)
        {
            var doing = rig.Doing;
            if (doing == null) return rig.Plan != null ? $"on plan {rig.Plan.No}" : "on a plan";
            string at = rig.Run?.Addr ?? string.Empty;
            if (rig.IsCore) return at.Length > 0 ? $"Coring {at}" : "Coring";
            if (!rig.IsRun || at.Length == 0) return TacSimGroundWords.Act(rig);
            return $"Mining{(doing.RunOre.Length > 0 ? $" {doing.RunOre}" : string.Empty)} at {at}{(doing.Cycles > 1 ? $", cycle {doing.Cycle} of {doing.Cycles}" : string.Empty)}";
        }

        /// <summary>How much of an act is done, or null while nobody can say.</summary>
        internal static float? Done(TacSimRigDoing doing, double? nowIc) =>
            doing?.StartedIc is { } from && doing.DueIc is { } to && to > from && nowIc is { } now && !TacSimIcRate.IsStopped ? Mathf.Clamp01((float)((now - from) / (to - from))) : (float?)null;
    }

    /// <summary>The line of what goes on, in the foot of the ground.</summary>
    internal sealed class TacSimGoesOnView : ITacSimGroundCard
    {
        private readonly TacSimHudController _hud;
        private readonly TacSimGround _ground;
        private readonly TacSimGoesOnLine _line;
        private readonly RectTransform _root;
        private IReadOnlyList<TacSimGoesOnWords.Entry> _rows = new List<TacSimGoesOnWords.Entry>();

        internal TacSimGoesOnView(TacSimHudController hud, TacSimGround ground, Font font)
        {
            (_hud, _ground) = (hud, ground);
            _root = TacSimKitChoices.Root(ground.Into(TacSimGroundPlace.GoesOn), "GroundGoesOn");
            _line = new TacSimGoesOnLine(_root, font, ground.Acts);
            SetShown(false);
        }

        public bool Grows => false;

        public float High(float width)
        {
            _rows = TacSimGoesOnWords.Of(_ground, _hud.WhyTheGroundStands);
            return _line.Show(_rows.Select(one => one.Row).ToList());
        }

        public float Least(float width) => _line.Height;
        public void Draw(Rect at) => TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);

        /// <summary>The bar goes on between two draws, and a second that is over is written at once.</summary>
        public void Follow()
        {
            if (_ground.IsStill) return;
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Doing is not { } doing) continue;
                _line.Move(i, TacSimGoesOnWords.Done(doing, _ground.Now));
                if (doing.TimeLeft(_ground.Now) != _rows[i].Row.Time) _ground.Touch();
            }
        }

        public bool Leaves() => false;
        public void Reset() => _rows = new List<TacSimGoesOnWords.Entry>();
        public string Words => _line.Words;
    }
}
