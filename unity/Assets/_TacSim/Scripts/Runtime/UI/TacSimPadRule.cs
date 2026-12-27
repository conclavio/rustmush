using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    public enum TacSimPadStep
    {
        /// <summary>A rig is at work. There is nothing to press.</summary>
        Wait,
        FlyHome,
        Recover,
        Scan,
        Sound,
        Drive,
        Mine
    }

    /// <summary>What the mining quest asks for on a pad: one press, or a line while there is nothing to press.</summary>
    public readonly struct TacSimPadAct
    {
        public readonly TacSimPadStep Step;
        public readonly string Label;
        /// <summary>Empty while a rig is at work.</summary>
        public readonly string Command;
        /// <summary>What to know first, or nothing.</summary>
        public readonly string Line;

        public TacSimPadAct(TacSimPadStep step, string label, string command, string line = "")
        {
            Step = step;
            Label = label;
            Command = command;
            Line = line;
        }

        /// <summary>It is given at the helm. A rig takes its orders from anywhere aboard.</summary>
        public bool AtHelm => Step == TacSimPadStep.FlyHome;
        /// <summary>For one line of text.</summary>
        public string Words => Command.Length > 0 && Line.Length == 0 ? $"Next: {Label} ({Command})" : Line;
    }

    /// <summary>
    /// The way through the mining quest on a landing pad, the same in the three clients: the crew stays aboard, and the rig
    /// does the work. The tracker, the action bar, the palette, the helm, the vehicle bay and the ground view all ask here.
    /// </summary>
    public static class TacSimPadRule
    {
        public const string NoRigLine = "No rig aboard. Lease one in the Exchange Hall at Ceres.";
        /// <summary>A flight to a landing site without a rig. It warns and does not block.</summary>
        public const string NoRigForSite = "No rig in your bay. There is nothing to do at a landing site without one.";
        public const string LockTitle = "Outer lock sealed";
        public const string LockReason = "ON A PAD: LOCK SEALED";

        public static string LockLine(string portName, bool hasBay) =>
            $"You are on the pad at {portName}. The crew stays aboard.{(hasBay ? " Work the rig from the vehicle bay." : string.Empty)}";

        /// <param name="home">The order that takes her home.</param>
        /// <param name="site">What is read of the ore of the quest, or null while there is no map.</param>
        public static TacSimPadAct Next(QuestSurfaceMiningStatus quest, TacSimRigBoard rigs, TacSimSiteReadings site, string home, System.Func<long, string> timeTo)
        {
            if (rigs.NoneAboard && !quest.MineDone) return new TacSimPadAct(TacSimPadStep.FlyHome, "Fly Home for a Rig", home, NoRigLine);
            // She lifts for no errand while a rig is at work, in the bay too.
            var rig = rigs.Rigs.FirstOrDefault(one => one.Act.Length > 0) ?? (quest.MineDone ? rigs.ToRecover : WorkingRig(rigs, site));
            if (rig == null) return new TacSimPadAct(TacSimPadStep.FlyHome, "Fly Home", home);
            if (rig.Act.Length > 0)
            {
                string time = rig.DueIc.HasValue ? timeTo(rig.DueIc.Value) : string.Empty;
                return new TacSimPadAct(TacSimPadStep.Wait, string.Empty, string.Empty, $"Rig {rig.Slot} is {Doing(rig.Act)}{(time.Length > 0 ? $": {time}" : string.Empty)}.");
            }
            string tv = $"+tv/{rig.Slot}";
            if (quest.MineDone) return new TacSimPadAct(TacSimPadStep.Recover, "Recover Rig", $"{tv} recover go");
            var scan = new TacSimPadAct(TacSimPadStep.Scan, rig.InBay ? "Launch and Scan" : "Scan Site", $"{tv} scan go");
            var sound = new TacSimPadAct(TacSimPadStep.Sound, "Sound Pockets", $"{tv} sound go");
            if (!quest.ScanDone) return scan;
            // The map is of the ground around the rig that it was asked for.
            if (site == null || site.Slot != rig.Slot) return sound;
            // Once a rig has driven on, the ground there is unread until it reads it.
            bool droveOn = rig.LastAct == "drive";
            if (!quest.SoundDone)
            {
                if (site.Best is TacSimSiteReading best)
                    return best.IsHere ? sound : new TacSimPadAct(TacSimPadStep.Drive, $"Drive to {Ore(quest)}", $"{tv} drive {best.Target} go");
                return droveOn ? scan : new TacSimPadAct(TacSimPadStep.Drive, "Drive On and Scan", $"{tv} drive ne 300 go");
            }
            if (site.NearestPocket is TacSimSiteReading pocket)
                // From the bay a rig can drive out, but not drill.
                return pocket.IsHere && !rig.InBay
                    ? new TacSimPadAct(TacSimPadStep.Mine, $"Mine {Ore(quest)}", $"{tv} mine {quest.RecommendedFamily} 1 go")
                    : new TacSimPadAct(TacSimPadStep.Drive, $"Drive to {pocket.Target}", $"{tv} drive {pocket.Target} go");
            return droveOn ? sound : new TacSimPadAct(TacSimPadStep.Drive, "Drive On and Sound", $"{tv} drive ne 300 go");
        }

        /// <summary>The rig on the map if it can work, else the lowest one on the ground, else the lowest in the bay.</summary>
        private static TacSimRigBoard.Rig WorkingRig(TacSimRigBoard rigs, TacSimSiteReadings site)
        {
            var able = rigs.Rigs.Where(rig => rig.InBay || rig.State == "out").ToList();
            return able.FirstOrDefault(rig => site != null && rig.Slot == site.Slot)
                ?? able.FirstOrDefault(rig => !rig.InBay)
                ?? able.FirstOrDefault()
                ?? rigs.Rigs.FirstOrDefault();
        }

        private static string Ore(QuestSurfaceMiningStatus quest) =>
            quest.RecommendedFamily.Length == 0 ? "Ore" : char.ToUpperInvariant(quest.RecommendedFamily[0]) + quest.RecommendedFamily.Substring(1);

        private static string Doing(string act)
        {
            switch (act)
            {
                case "launch": return "driving down the ramp";
                case "recover": return "on its way into the bay";
                case "scan": return "scanning";
                case "sound": return "sounding";
                case "drive": return "driving";
                case "mine": return "drilling";
                case "dump":
                case "unload": return "unloading";
                default: return "at work";
            }
        }
    }
}
