using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// The six slots of a rig: which act each has now, and the one thing to know under its name. Plain data, out of <see cref="TacSimGround"/>. Why one is
    /// off stands on the line over them (<see cref="TacSimGoesOnWords"/>) and not here.
    /// </summary>
    internal static class TacSimRigSlots
    {
        /// <summary>Their widths, with five gaps of 6 in 720. Each name and each second line that a slot ever has stands whole in it.</summary>
        internal static readonly float[] Shares = { 80f, 112f, 156f, 90f, 102f, 150f };
        internal const int Drill = 2;
        internal const string AsMany = "as many as fit", OneCycle = "one cycle", ThePlanMines = "the plan mines", TheChart = "the chart", Empty = "empty", TheDrive = "the drive";

        internal static IReadOnlyList<TacSimSlot> Of(TacSimGround ground)
        {
            var rig = ground.RigNow(ground.Slot);
            var acts = new[]
            {
                (ground.Scan, After(rig, "scan_s"), null), (ground.Sound, After(rig, "sound_s"), ground.SoundQuietly), (ground.Deeper ?? ground.Mine, UnderTheDrill(ground, rig), (TacSimAct)null),
                (ground.Claims, TheChart, null), (ground.Unload, UnderUnload(ground, rig), null), (rig.IsInBay ? ground.Launch : ground.Home, UnderTheRamp(ground, rig), null),
            };
            var slots = new List<TacSimSlot>(acts.Length);
            foreach (var (act, second, beside) in acts) slots.Add(new TacSimSlot { Act = act, Second = second, Beside = beside, Share = Shares[slots.Count] });
            return slots;
        }

        /// <summary>`25 s` and `1:03`, for so many seconds of the game. Nothing while nobody knows, and while the clock of the game stands.</summary>
        internal static string Takes(double icSecs)
        {
            if (icSecs <= 0.0 || TacSimIcRate.IsStopped) return string.Empty;
            long secs = Math.Max(1L, (long)Math.Round(icSecs / TacSimIcRate.Now, MidpointRounding.AwayFromZero));
            return secs < 60L ? $"{secs} s" : TacSimRigDoing.ClockText(secs);
        }

        private static string TimeLeft(TacSimGround ground, TacSimGroundWords.RigNow rig) => rig.Doing?.TimeLeft(ground.Now) ?? string.Empty;

        /// <summary>What the mast takes. From the bay the way down the ramp comes first.</summary>
        private static string After(TacSimGroundWords.RigNow rig, string what)
        {
            int takes = TacSimReference.Int("tools", "mast", what);
            return Takes(takes <= 0 ? 0 : takes + (rig.IsInBay ? TacSimReference.Constant("launch_ic_secs") : 0));
        }

        private static string UnderTheDrill(TacSimGround ground, TacSimGroundWords.RigNow rig)
        {
            if (rig.WorksPlan) return ThePlanMines;
            if (rig.Doing?.IsRun == true) return TimeLeft(ground, rig);
            if (rig.Ask != null) return ground.Risk ?? string.Empty;
            // The time of a core is that of the trial site. Elsewhere a core is one cycle of that ground, and nobody tells how long that is there.
            if (ground.IsCore) return rig.IsTrial ? Takes(TacSimReference.Constant("core_ic_secs")) : OneCycle;
            return ground.LittleRoomT is { } room ? $"{room} t of room" : AsMany;
        }

        private static string UnderUnload(TacSimGround ground, TacSimGroundWords.RigNow rig)
        {
            if (rig.Doing?.Kind == "unload") return TimeLeft(ground, rig);
            if (!rig.IsInBay) return TacSimGroundWords.InTheBay;
            string takes = Takes(TacSimReference.Constant("unload_ic_secs"));
            return rig.Row?.HopperKg is not { } kg ? takes : kg == 0L ? Empty : takes.Length == 0 ? $"{TacSimGroundWords.Tonnes(kg)} t" : $"{TacSimGroundWords.Tonnes(kg)} t · {takes}";
        }

        /// <summary>Nobody tells where the ramp is, so a rig that is out has the drive before it, and how long that is nobody knows.</summary>
        private static string UnderTheRamp(TacSimGround ground, TacSimGroundWords.RigNow rig)
        {
            if (rig.Doing?.Kind == "recover") return TimeLeft(ground, rig);
            string ramp = Takes(TacSimReference.Constant(rig.IsInBay || rig.Doing?.Kind == "launch" ? "launch_ic_secs" : "recover_ic_secs"));
            return rig.IsInBay || rig.Doing?.Kind == "launch" ? ramp : ramp.Length == 0 ? TheDrive : $"{TheDrive} and {ramp}";
        }
    }
}
