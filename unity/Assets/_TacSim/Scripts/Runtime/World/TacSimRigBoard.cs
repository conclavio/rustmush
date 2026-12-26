using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.World
{
    /// <summary>
    /// What a rig does now, and from when to when by the clock of the game: `doing` of a `tv.status` and of the map of a site.
    /// The words are the same in the three clients.
    /// </summary>
    public sealed class TacSimRigDoing
    {
        public readonly string Kind;
        /// <summary>Null of a server that does not say it.</summary>
        public readonly long? StartedIc;
        public readonly long? DueIc;
        /// <summary>The cycle of a mining run, and how many it has.</summary>
        public readonly int Cycle;
        public readonly int Cycles;
        private readonly string _ore;
        /// <summary>A core from a pocket that nobody has read.</summary>
        private readonly bool _isCore;

        private TacSimRigDoing(JsonNode doing, JsonNode run)
        {
            Kind = doing.Str("kind", "mine");
            StartedIc = doing["started_ic"].IsNumber ? doing.Long("started_ic") : (long?)null;
            DueIc = doing["due_ic"].IsNumber ? doing.Long("due_ic") : (long?)null;
            Cycle = doing.Int("k", 0);
            Cycles = doing.Int("cycles", 0);
            _ore = doing.Str("ore", string.Empty);
            _isCore = run.Bool("blind", false);
        }

        /// <summary>Reads the `rig` of a `tv.status` or a row of `site.rigs`. Null when the rig does nothing.</summary>
        public static TacSimRigDoing Read(JsonNode rig)
        {
            // An older server says only when the act ends, and says it in two places.
            var doing = rig.ContainsKey("doing") ? rig["doing"] : rig["act"].IsObject ? rig["act"] : rig["run"];
            return doing.IsObject ? new TacSimRigDoing(doing, rig["run"]) : null;
        }

        /// <summary>A run of drilling, beside which the server takes a scan or a sounding.</summary>
        public bool IsRun => Kind == "mine";

        /// <summary>For the bar, as `Mining carbon ore, cycle 2 of 4`.</summary>
        public string Words => !IsRun || _isCore ? Short : $"{Short}{(_ore.Length > 0 ? $" {_ore}" : string.Empty)}{(Cycles > 1 ? $", cycle {Cycle} of {Cycles}" : string.Empty)}";

        private string Short => Kind switch
        {
            "launch" => "Going down the ramp",
            "drive" => "Driving",
            "scan" => "Scanning",
            "sound" => "Sounding",
            "mine" => _isCore ? "Coring" : "Mining",
            "recover" => "Coming back to the bay",
            "unload" => "Unloading into the hold",
            "dump" => "Emptying the hopper",
            _ => Kind,
        };

        /// <summary>For a button that is off meanwhile, as `Mining, 1:10`.</summary>
        public string OnButton(double? nowIc) => With(Short, Left(nowIc));

        /// <summary>For one line of text, as `Rig 1: Driving, 1:40 left`.</summary>
        public string Line(int slot, double? nowIc) => With($"Rig {slot}: {Words}", TimeLeft(nowIc));

        private static string With(string words, string time) => time.Length > 0 ? $"{words}, {time}" : words;

        /// <summary>`1:10 left`, or `finishing` until the server says what is next, or nothing while no clock is known.</summary>
        public string TimeLeft(double? nowIc)
        {
            string left = Left(nowIc);
            return left.Length == 0 || left == Finishing ? left : $"{left} left";
        }

        private const string Finishing = "finishing";

        /// <summary>In real time.</summary>
        private string Left(double? nowIc)
        {
            if (DueIc == null || nowIc == null) return string.Empty;
            long secs = (long)Math.Ceiling((DueIc.Value - nowIc.Value) / TacSimVoidOffer.IcRate);
            return secs <= 0 ? Finishing : secs < 3600 ? $"{secs / 60}:{secs % 60:00}" : $"{secs / 3600} h {secs % 3600 / 60:00} m";
        }
    }

    /// <summary>
    /// What this client knows of the rigs of the ship where the player is aboard. A room frame says where each one is, to
    /// whoever commands her, and replaces what was known. A `tv.status` says where one of them is and what it does, to whoever
    /// gave it its order, each time that this changes. The map of a site says what each does.
    /// </summary>
    public sealed class TacSimRigBoard
    {
        public sealed class Rig
        {
            public int Slot;
            /// <summary>`bay`, `out`, `held` or `parked`.</summary>
            public string State = string.Empty;
            /// <summary>What it does now, or null.</summary>
            public TacSimRigDoing Doing;
            /// <summary>It unloads into the hold as soon as it can. Only the map says it.</summary>
            public bool UnloadsNext;
            /// <summary>What it did last, once that has ended.</summary>
            public string LastAct = string.Empty;
            /// <summary>The ship that it is of, or empty when nobody has said.</summary>
            internal string Hull = string.Empty;

            public bool InBay => State == "bay";
            /// <summary>She does not lift while one of her rigs is at work, and that is also one with ore to unload.</summary>
            public bool AtWork => Doing != null || UnloadsNext;
        }

        private readonly SortedDictionary<int, Rig> _rigs = new SortedDictionary<int, Rig>();
        /// <summary>The ship where the player is, or empty ashore.</summary>
        private string _hull = string.Empty;

        /// <summary>Counts what was read, so that a window sees that there is something new.</summary>
        public int Changes { get; private set; }
        /// <summary>By which a rig works.</summary>
        public TacSimGameClock Clock { get; } = new TacSimGameClock();
        /// <summary>Whether anybody has said. While nobody has, a client says nothing about rigs.</summary>
        public bool IsKnown { get; private set; }
        /// <summary>By slot.</summary>
        public IEnumerable<Rig> Rigs => _rigs.Values;
        public bool NoneAboard => IsKnown && _rigs.Count == 0;
        /// <summary>The one to bring home: the lowest that can drive, else the lowest that is held or parked. Null while each is in the bay.</summary>
        public Rig ToRecover => Rigs.FirstOrDefault(rig => rig.State == "out") ?? Rigs.FirstOrDefault(rig => !rig.InBay);

        /// <summary>
        /// The rigs of a room frame, or null when the frame does not say, and the ship of that room, or nothing ashore. A crew
        /// member who works a rig hears of it all the same, so one that is at work stays while they are aboard its ship.
        /// </summary>
        public void ReadRoom(IReadOnlyList<(int Slot, string State)> rigs, string hull = "")
        {
            _hull = hull;
            Changes++;
            IsKnown = rigs != null;
            bool Stays(Rig rig) => rigs == null ? rig.Doing != null && hull.Length > 0 && rig.Hull == hull : rigs.Any(one => one.Slot == rig.Slot) && IsHere(rig.Hull);
            foreach (var rig in _rigs.Values.Where(rig => !Stays(rig)).ToList()) _rigs.Remove(rig.Slot);
            if (rigs == null) return;
            // The room does not say what a rig does, so what is known of that stays.
            foreach (var (slot, state) in rigs) Of(slot).State = state;
        }

        /// <summary>The `rig` of a `tv.status` frame. A player with two ships hears of the rigs of both, and each has a rig 1.</summary>
        public void ReadStatus(JsonNode rig)
        {
            string state = rig.Str("state", string.Empty);
            string hull = rig["hull"].IsNumber ? $"#{rig.Long("hull")}" : string.Empty;
            if (state.Length == 0 || !IsHere(hull)) return;
            IsKnown = true;
            var of = Of(rig.Int("slot", 0));
            of.State = state;
            of.Hull = hull;
            of.UnloadsNext = false;
            ReadDoing(of, rig);
        }

        /// <summary>The `site` of a `site.map` frame: what each rig does now, and the time. It does not say where a rig is that is not known.</summary>
        public void ReadMap(JsonNode site)
        {
            if (site["clock"]["now_ic"].IsNumber) Clock.Read(site["clock"].Double("now_ic", 0));
            foreach (var row in site["rigs"].AsArray() ?? new List<JsonNode>())
            {
                if (!_rigs.TryGetValue(row.Int("slot", 0), out var rig)) continue;
                rig.UnloadsNext = row.Str("queued", string.Empty).Length > 0;
                ReadDoing(rig, row);
            }
        }

        private void ReadDoing(Rig of, JsonNode rig)
        {
            var doing = TacSimRigDoing.Read(rig);
            if (of.Doing != null && doing?.Kind != of.Doing.Kind) of.LastAct = of.Doing.Kind;
            of.Doing = doing;
            Changes++;
            if (doing?.StartedIc != null) Clock.AtLeast(doing.StartedIc.Value);
        }

        private bool IsHere(string hull) => hull.Length == 0 || _hull.Length == 0 || hull == _hull;

        private Rig Of(int slot)
        {
            if (!_rigs.TryGetValue(slot, out var rig)) _rigs[slot] = rig = new Rig { Slot = slot };
            return rig;
        }

        private static readonly Regex Order = new Regex(@"^\+tv/(\d+)[ /](\w+)(.*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// The rig that this order is for, when the server refuses it because of what the rig does now, or null. The rule is that
        /// of `busy_refusal` and `run_refusal` in `surface/act/commands.rs`: a rig does one act at a time, and one that drills
        /// also scans, sounds and looks at a way.
        /// </summary>
        public Rig Refuses(string order)
        {
            var words = Order.Match(order ?? string.Empty);
            if (!words.Success || !int.TryParse(words.Groups[1].Value, out int slot) || !_rigs.TryGetValue(slot, out var rig) || rig.Doing == null) return null;
            string rest = words.Groups[3].Value.Trim();
            bool goes = rest == "go" || rest.EndsWith(" go", StringComparison.Ordinal);
            return words.Groups[2].Value.ToLowerInvariant() switch
            {
                "launch" => true,
                "recover" => true,
                "dump" => true,
                "unload" => true,
                "mine" => rest != "stop",
                "scan" => !rig.Doing.IsRun,
                "sound" => !rig.Doing.IsRun,
                "drive" => goes || !rig.Doing.IsRun,
                // These say what they would do at any time.
                "tow" => goes,
                "pickup" => goes,
                "scrap" => goes,
                _ => false,
            } ? rig : null;
        }
    }

    /// <summary>What was read of one ore at the site: the nearest place for a drive, seen from the rig.</summary>
    public readonly struct TacSimSiteReading
    {
        public readonly string Target;
        public readonly int Metres;

        public TacSimSiteReading(string target, int metres)
        {
            Target = target;
            Metres = metres;
        }

        /// <summary>A pocket is named with a number, as `C117`. A scan alone reads fields.</summary>
        public static bool IsPocket(string target) => target.Length > 0 && char.IsDigit(target[target.Length - 1]);

        /// <summary>How near the middle of a field or of a pocket a rig stands on it.</summary>
        private const int FieldMetres = 40;
        public const int PocketMetres = 10;
        public bool IsHere => Metres <= (IsPocket(Target) ? PocketMetres : FieldMetres);
    }

    /// <summary>What the map of a site says of one ore, seen from the rig of a slot.</summary>
    public sealed class TacSimSiteReadings
    {
        public readonly int Slot;
        /// <summary>The best grade, and the nearest of those.</summary>
        public readonly TacSimSiteReading? Best;
        public readonly TacSimSiteReading? NearestPocket;

        public TacSimSiteReadings(int slot, TacSimSiteReading? best, TacSimSiteReading? nearestPocket)
        {
            Slot = slot;
            Best = best;
            NearestPocket = nearestPocket;
        }
    }
}
