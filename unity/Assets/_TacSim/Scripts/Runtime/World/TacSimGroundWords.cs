using System;
using System.Globalization;
using System.Linq;

namespace TacSim.World
{
    /// <summary>The words of the ground that more than one part of the screen says. Plain text. What nobody has said is `unknown` or nothing, and never 0.</summary>
    internal static class TacSimGroundWords
    {
        internal const string Unknown = "unknown", InTheBay = "in the bay", ClockStands = "The game clock stands.";
        /// <summary>A charge at which the rig should come in.</summary>
        internal const int LowCharge = 25;
        private const long Day = 86_400L;

        // ---- Rigs -------------------------------------------------------------------------------------------

        /// <summary>One short text, and whether a sign stands before it.</summary>
        internal readonly struct Said
        {
            internal readonly string Words;
            internal readonly bool HasSign;
            internal Said(string words, bool hasSign = false) => (Words, HasSign) = (words, hasSign);
        }

        /// <summary>
        /// A rig of the player as both feeds have it. The map has most of it. A `tv.status` comes first when something begins or ends, and then what the rig
        /// board has of that counts.
        /// </summary>
        internal readonly struct RigNow
        {
            /// <summary>The row of the map, or null before one.</summary>
            internal readonly TacSimSiteView.Rig Row;
            private readonly TacSimRigBoard.Rig _board;
            internal readonly int Slot;
            internal readonly bool IsTrial;
            /// <summary>A field is open on the site. The server sends no rig home by itself meanwhile.</summary>
            internal readonly bool IsInField;
            /// <summary>`bay`, `ground` or `away` of `port.operations`, or empty.</summary>
            private readonly string _place;

            internal RigNow(int slot, TacSimSiteView site, TacSimRigBoard board, string place = "")
            {
                Slot = slot;
                Row = site?.RigOf(slot);
                _board = board?.Rigs.FirstOrDefault(rig => rig.Slot == slot);
                _place = place ?? string.Empty;
                IsTrial = site?.IsTrial == true;
                IsInField = board?.Field != null;
            }

            internal bool IsKnown => Row != null || _board != null;
            internal string State => _board?.State ?? string.Empty;
            internal bool IsOut => _board?.IsOnSite == true || _board == null && Row != null && (Row.Cell != null || TacSimRigBoard.IsOnRamp(Row.Doing?.Kind, isOutHere: false));
            internal bool IsAway => !IsOut && (_place == "away" || State is "out" or "held" or "parked");
            internal bool IsInBay => !IsOut && !IsAway && (State == "bay" || _place == "bay");
            internal bool IsStuck => IsOut && State is "held" or "parked";
            internal TacSimRigDoing Doing => _board != null ? _board.Doing : Row?.Doing;
            /// <summary>It drills, and not one core alone.</summary>
            internal bool IsRun => Doing?.IsRun == true && !IsCore;
            internal bool IsCore => Doing?.IsRun == true && (IsTrial || Doing.IsCore || Row?.Run?.IsCore == true);
            internal TacSimSiteView.Run Run => Doing?.IsRun == true ? Row?.Run : null;
            internal TacSimSiteView.Plan Plan => Row?.Plan;
            internal bool WorksPlan => _board?.WorksPlan ?? (Plan != null && !Plan.HasEnded);
            internal bool UnloadsNext => Row?.Queued != null && (_board == null || _board.UnloadsNext);
            internal TacSimCoreAsk Ask => _board != null ? _board.Ask : Row?.Ask;
            /// <summary>There is something to answer. After somebody else has drilled there the server still sends the question, and takes no answer.</summary>
            internal bool IsAsked => Ask is { } ask && (ask.Yes.Length > 0 || ask.Full != null);
            internal TacSimCoreFind Find => _board != null ? _board.Find : Row?.Find;
            internal TacSimCoreTold CoreIn(TacSimSiteView site) => _board?.Core ?? site?.CoreOf(Row, Ask);
            internal long? HomeIc => Doing != null || WorksPlan || IsInField ? null : _board?.HomeIc ?? Row?.HomeIc;
        }

        /// <summary>The words of an act, as `Mining metal ore, cycle 1 of 4` or `Coring`.</summary>
        internal static string Act(RigNow rig) => rig.Doing == null ? string.Empty : rig.IsCore ? "Coring" : rig.Doing.Words;

        /// <summary>What a chip says of its rig under the name.</summary>
        internal static Said Chip(RigNow rig)
        {
            var row = rig.Row;
            if (rig.IsAway) return new Said("away");
            if (rig.IsInBay) return new Said(row?.HopperKg > 0 ? $"{InTheBay}, {Hopper(row)}" : InTheBay);
            if (!rig.IsOut) return new Said($"place {Unknown}", true);
            if (rig.IsAsked && rig.Ask.Addr.Length > 0) return new Said($"asks: hole {rig.Ask.Addr}", true);
            if (rig.IsStuck) return new Said(rig.State, true);
            if (rig.Doing == null && row?.HopperRoomT == 0) return new Said("full, waits", true);
            if (rig.Doing == null && rig.UnloadsNext) return new Said("unloads next");
            if (rig.Doing != null) return new Said($"out, {ShortAct(rig)}");
            return new Said(rig.WorksPlan ? rig.Plan != null ? $"on plan {rig.Plan.No}" : "on a plan" : "out");
        }

        private static string ShortAct(RigNow rig) => rig.Doing.Kind switch
        {
            "mine" => rig.IsCore ? "coring" : "mining", "recover" => "coming home", "launch" => "on the ramp", "unload" => "unloading", "dump" => "emptying the hopper",
            "drive" => "driving", "scan" => "scanning", "sound" => "sounding", var other => other,
        };

        /// <summary>The charge beside its bar.</summary>
        internal static Said Charge(int? pct) => pct == null ? new Said($"charge {Unknown}") : pct <= LowCharge ? new Said($"{pct}% low", true) : new Said($"{pct}%");

        // ---- Tonnes -----------------------------------------------------------------------------------------

        /// <summary>`8 of 12 t`, `0.4 of 12 t` under a tonne, or `unknown`.</summary>
        internal static string Hopper(TacSimSiteView.Rig row) => row?.HopperKg is { } kg && row.CapacityKg is { } most ? $"{Tonnes(kg)} of {Tonnes(most)} t" : Unknown;

        /// <summary>Whole tonnes, and one place under a tonne: a load of 400 kg is not nothing.</summary>
        internal static string Tonnes(long kg) => kg <= 0L ? "0" : kg < 1_000L ? Math.Max(0.1, Math.Floor(kg / 100.0) / 10.0).ToString("0.0", CultureInfo.InvariantCulture) : (kg / 1_000L).ToString(CultureInfo.InvariantCulture);

        // ---- Time -------------------------------------------------------------------------------------------

        /// <summary>`27 h 58 min`, `45 min`, and in seconds under a minute and a half, for so many seconds of the game.</summary>
        internal static string Real(double icSecs)
        {
            double secs = icSecs / TacSimIcRate.Now;
            if (secs < 90.0) return $"{Math.Max(1L, (long)Math.Round(secs, MidpointRounding.AwayFromZero))} s";
            long minutes = Math.Max(1L, (long)Math.Floor(secs / 60.0));
            return minutes < 60L ? $"{minutes} min" : minutes % 60L == 0L ? $"{minutes / 60L} h" : $"{minutes / 60L} h {minutes % 60L:00} min";
        }

        /// <summary>`28 game days`, `1 game day`, `12 game hours`, `10 game minutes`.</summary>
        internal static string Game(double icSecs)
        {
            var (unit, secs) = icSecs >= Day - 1_800.0 ? ("day", Day) : icSecs >= 3_570.0 ? ("hour", 3_600L) : ("minute", 60L);
            long count = Math.Max(1L, (long)Math.Round(icSecs / secs, MidpointRounding.AwayFromZero));
            return $"{count} game {unit}{(count == 1L ? string.Empty : "s")}";
        }

        /// <summary>`1 h (1 game day)`.</summary>
        internal static string Span(double icSecs) => $"{Real(icSecs)} ({Game(icSecs)})";

        /// <summary>`18:20 (01:20 UTC) tomorrow`, of a second of the game, or null while nobody knows the time or the clock stands.</summary>
        internal static string Hour(long? ic, double? nowIc, long nowUtc)
        {
            if (ic == null || nowIc == null || TacSimIcRate.IsStopped) return null;
            long there = nowUtc + (long)Math.Floor((ic.Value - nowIc.Value) / TacSimIcRate.Now);
            return $"{TacSimOwnTime.Clock(there)} {TacSimOwnTime.Day(there, nowUtc)}";
        }

        /// <summary>How long a rig waits at most without an order, by the server's own rule, where it does not say the hour.</summary>
        internal const long IdleIcSecs = Day;

        // ---- Sentences --------------------------------------------------------------------------------------

        /// <summary>`The Salt Moth's hold`, or `The hold` of a ship whose name nobody told.</summary>
        internal static string HoldOf(string ship) => string.IsNullOrEmpty(ship) ? "The hold" : $"The {ship}'s hold";
        internal static string HoldHasNoRoom(string ship) => $"{HoldOf(ship)} has no unreserved room for another cycle.";
        /// <summary>While the ship is cleared to leave, the ramp is up.</summary>
        internal static string Cleared(string ship, string port) =>
            $"{(string.IsNullOrEmpty(ship) ? "The ship" : $"The {ship}")} is cleared{(string.IsNullOrEmpty(port) ? string.Empty : $" for {port}")}; nothing leaves the bay.";

        internal const string RunHolds = "Mine, Drive, Dump the hopper and Bring the rig in wait while the run works. Stop the run ends it after this cycle, and the cycle keeps its ore.";
        internal const string CoreHolds = "Drive, Core and Bring the rig in wait until the core is up. Scan and Sound stay on.";
        internal const string PlanHolds = "The plan gives the orders. Clear the plan first: then Stop the run, Mine, Drive and Bring the rig in come back.";
        internal const string ActHolds = "The rig takes its next order when this is done.";

        /// <summary>What an act of the rig keeps waiting, once, for the line of what goes on. Null when nothing waits.</summary>
        internal static string Holds(RigNow rig) => rig.WorksPlan ? PlanHolds : rig.Doing == null ? null : rig.IsCore ? CoreHolds : rig.IsRun ? RunHolds : ActHolds;

        /// <summary>`metal ore` of `metals`, as the server says it in a run.</summary>
        internal static string Ore(string family) => family switch { "metals" => "metal ore", "volatiles" => "ice ore", "carbon" => "carbon ore", "strategic" => "strategic ore", _ => family ?? string.Empty };

        internal static string Capital(string words) => string.IsNullOrEmpty(words) ? string.Empty : char.ToUpperInvariant(words[0]) + words.Substring(1);
    }
}
