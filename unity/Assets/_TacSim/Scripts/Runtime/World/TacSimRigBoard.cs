using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;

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
        internal bool IsCore => _isCore;
        /// <summary>Somebody else set it going. The server then says when it is due, and does not tell this player when it ends.</summary>
        internal readonly bool IsOfAnother;

        private TacSimRigDoing(JsonNode doing, JsonNode run, bool isOfAnother)
        {
            IsOfAnother = isOfAnother;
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
            // An older server says only when the act ends, and says it in two places. A newer one says no more of the act of
            // somebody else.
            bool says = rig.ContainsKey("doing");
            var doing = rig["doing"].IsObject ? rig["doing"] : rig["act"].IsObject ? rig["act"] : says ? rig["doing"] : rig["run"];
            return doing.IsObject ? new TacSimRigDoing(doing, rig["run"], says && !rig["doing"].IsObject) : null;
        }

        /// <summary>A run of drilling, beside which the server takes a scan or a sounding.</summary>
        public bool IsRun => Kind == "mine";

        /// <summary>The ore that a run drills, as `carbon ore`. Empty where nobody has read the pocket.</summary>
        public string RunOre => IsRun && !_isCore ? _ore : string.Empty;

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
            if (DueIc == null || nowIc == null || TacSimIcRate.IsStopped) return string.Empty;
            long secs = (long)Math.Ceiling((DueIc.Value - nowIc.Value) / TacSimIcRate.Now);
            return secs <= 0 ? Finishing : ClockText(secs);
        }

        /// <summary>`1:10` or `1 h 05 m`.</summary>
        internal static string ClockText(long secs) => secs < 3600 ? $"{secs / 60}:{secs % 60:00}" : $"{secs / 3600} h {secs % 3600 / 60:00} m";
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
            /// <summary>What it does now, or null. Nobody says that the act of somebody else has ended, so that one counts until it is due.</summary>
            public TacSimRigDoing Doing => Told != null && Told.IsOfAnother && Clock.Now >= Told.DueIc ? null : Told;
            internal TacSimRigDoing Told;
            internal TacSimGameClock Clock;
            /// <summary>It works a plan of this player, and takes no other order from them, between two steps too.</summary>
            public bool WorksPlan;
            /// <summary>It unloads into the hold as soon as it can. Only the map says it.</summary>
            public bool UnloadsNext;
            /// <summary>What it did last, once that has ended.</summary>
            public string LastAct = string.Empty;
            /// <summary>What is in its hopper, or null while nobody has said. Only the map says it.</summary>
            public IReadOnlyList<TacSimHopperRow> Contents;
            /// <summary>What all of that brings, in credits.</summary>
            public long HopperWorth;
            /// <summary>Null when it asks nothing.</summary>
            public TacSimCoreAsk Ask;
            public TacSimCoreFind Find;
            /// <summary>Its charge in percent and the field where it stands, or null while nobody has said. The map says both, and a `tv.status` only the field.</summary>
            internal int? ChargePct;
            internal (int X, int Y)? Cell;
            /// <summary>What is in its hopper and what goes in, or null while nobody has said. Only the map says it.</summary>
            internal (long Kg, long CapacityKg)? Hopper;
            /// <summary>The site where the newest `tv.status` has it out, as `ahuna_port`, or null: in the bay, or nobody has said.</summary>
            internal string OutAt;
            /// <summary>What the map of the site of the ship says of it, while that is the newest word. It counts before <see cref="OutAt"/>.</summary>
            internal bool? OnMap;
            /// <summary>It is out on the site where the ship stands: on the ground there, or on the ramp. Of a rig that the ship left behind it is false.</summary>
            internal bool IsOnSite => OnMap ?? IsOutHere;
            internal bool IsOutHere => OutAt != null && OutAt == Board?.SiteHere;
            internal TacSimRigBoard Board;
            /// <summary>What its last core told, or null, and when it comes home by itself, by the clock of the game, or null. Both come with each frame of it.</summary>
            internal TacSimCoreTold Core;
            internal long? HomeIc;
            /// <summary>The ship that it is of, or empty when nobody has said.</summary>
            internal string Hull = string.Empty;

            public bool InBay => State == "bay";
            /// <summary>She does not lift while one of her rigs is at work, and that is also one with ore to unload or with a plan to finish.</summary>
            public bool AtWork => Doing != null || UnloadsNext || WorksPlan;

            /// <summary>For a button that is off meanwhile.</summary>
            public string OnButton => Doing?.OnButton(Clock.Now) ?? "Working a plan";
            /// <summary>What it is at, for one line of text.</summary>
            public string Line => Doing?.Line(Slot, Clock.Now) ?? $"Rig {Slot} {(WorksPlan ? "works a plan" : "unloads next")}";
        }

        private readonly SortedDictionary<int, Rig> _rigs = new SortedDictionary<int, Rig>();
        /// <summary>
        /// The newest `tv.status` of each rig, on whichever ship. A player with two ships hears of the rigs of both, and each has
        /// a rig 1. At a login they can come before the room.
        /// </summary>
        private readonly Dictionary<(string Hull, int Slot), JsonNode> _told = new Dictionary<(string, int), JsonNode>();
        /// <summary>The ship where the player is, or empty ashore.</summary>
        private string _hull = string.Empty;

        /// <summary>A find or a mineral of the best kind came up while the player was there to hear of it. Says which.</summary>
        public event Action<string> OnTreasure;
        private readonly HashSet<string> _findsHeard = new HashSet<string>();
        /// <summary>The rigs of which this session has read what they found, and how much of the best minerals each had.</summary>
        private readonly HashSet<(string Hull, int Slot)> _heardOf = new HashSet<(string, int)>();
        private readonly Dictionary<(string Hull, int Slot), IReadOnlyList<TacSimHopperRow>> _hadAboard = new Dictionary<(string, int), IReadOnlyList<TacSimHopperRow>>();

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
        public Rig ToRecover => First(Rigs);
        /// <summary>The same of those that are not at work.</summary>
        internal Rig IdleOutside => First(Rigs.Where(rig => !rig.AtWork));
        /// <summary>One of the player's rigs is on the ground of this site, also one that no room and no status has named.</summary>
        internal bool AnyOnSite => _rigs.Values.Any(rig => rig.IsOnSite) || _onSiteByMap.Any(slot => !_rigs.ContainsKey(slot));
        private readonly HashSet<int> _onSiteByMap = new HashSet<int>();
        /// <summary>The site where the ship stands on a pad, as `ahuna_port`. Nothing in flight, at a port, and while nobody has said.</summary>
        internal Func<string> SiteOfShip;
        private string SiteHere => SiteOfShip?.Invoke() is { Length: > 0 } site ? site : null;
        private static Rig First(IEnumerable<Rig> rigs) => rigs.FirstOrDefault(rig => rig.State == "out") ?? rigs.FirstOrDefault(rig => !rig.InBay);

        /// <summary>
        /// The rigs of a room frame, or null when the frame does not say, and the ship of that room, or nothing ashore. A crew
        /// member who works a rig hears of it all the same, so one that is at work stays while they are aboard its ship.
        /// </summary>
        public void ReadRoom(IReadOnlyList<(int Slot, string State)> rigs, string hull = "")
        {
            bool isOtherShip = hull != _hull;
            _hull = hull;
            Changes++;
            if (isOtherShip && hull.Length > 0)
            {
                foreach (var rig in _rigs.Values.Where(rig => !IsHere(rig.Hull)).ToList()) _rigs.Remove(rig.Slot);
                foreach (var ((of, _), rig) in _told)
                    if (IsHere(of)) Show(rig, of);
            }
            IsKnown = rigs != null;
            bool Stays(Rig rig) => rigs == null ? rig.Doing != null && hull.Length > 0 && rig.Hull == hull : rigs.Any(one => one.Slot == rig.Slot) && IsHere(rig.Hull);
            foreach (var rig in _rigs.Values.Where(rig => !Stays(rig)).ToList()) _rigs.Remove(rig.Slot);
            if (rigs == null) return;
            // The room does not say what a rig does, so what is known of that stays.
            foreach (var (slot, state) in rigs)
            {
                var rig = Of(slot);
                rig.State = state;
                // A rig that is out can be on another site, where the ship left it.
                if (rig.InBay) (rig.OutAt, rig.OnMap) = (null, false);
            }
        }

        /// <summary>The `rig` of a `tv.status` frame.</summary>
        public void ReadStatus(JsonNode rig)
        {
            string hull = rig["hull"].IsNumber ? $"#{rig.Long("hull")}" : string.Empty;
            if (rig.Str("state", string.Empty).Length == 0) return;
            _told[(hull, rig.Int("slot", 0))] = rig;
            if (IsHere(hull)) Show(rig, hull);
        }

        /// <summary>Whether a `tv.status` is of a rig of the ship where the player is.</summary>
        internal bool IsOfThisShip(JsonNode rig) => IsHere(rig["hull"].IsNumber ? $"#{rig.Long("hull")}" : string.Empty);

        private void Show(JsonNode rig, string hull)
        {
            IsKnown = true;
            var of = Of(rig.Int("slot", 0));
            of.State = rig.Str("state");
            bool isOut = of.State is "out" or "held" or "parked";
            of.OutAt = isOut && rig.Str("site", string.Empty) is { Length: > 0 } site ? site : null;
            // Without the site of either, the map has the last word.
            if (!isOut) of.OnMap = false;
            else if (of.OutAt != null && SiteHere != null) of.OnMap = null;
            of.Hull = hull;
            of.UnloadsNext = false;
            var pose = rig["pose"];
            of.Cell = pose["x_cm"].IsNumber && pose["y_cm"].IsNumber ? ((int)Math.Floor(pose.Long("x_cm") / CellCm), (int)Math.Floor(pose.Long("y_cm") / CellCm)) : ((int, int)?)null;
            ReadDoing(of, rig);
        }

        /// <summary>The session has ended, and the next one can be of another character.</summary>
        public void Clear()
        {
            _told.Clear();
            _findsHeard.Clear();
            _heardOf.Clear();
            _hadAboard.Clear();
            ReadRoom(null);
            Clock.Clear();
        }

        /// <summary>
        /// The `site` of a `site.map` frame that the server sent at <paramref name="sentMs"/>: what each rig does now, and the
        /// time. It does not say where a rig is that is not known.
        /// </summary>
        public void ReadMap(JsonNode site, long sentMs)
        {
            TacSimIcRate.Read(site["clock"]["rate"]);
            if (site["clock"]["now_ic"].IsNumber) Clock.Read(site["clock"].Double("now_ic", 0), sentMs);
            _onSiteByMap.Clear();
            foreach (var row in site["rigs"].AsArray() ?? new List<JsonNode>())
            {
                _rigs.TryGetValue(row.Int("slot", 0), out var rig);
                bool isHere = row["cell"].IsArray || IsOnRamp(TacSimRigDoing.Read(row)?.Kind, rig?.IsOutHere == true);
                if (isHere) _onSiteByMap.Add(row.Int("slot", 0));
                if (rig == null) continue;
                rig.OnMap = isHere;
                rig.UnloadsNext = row.Str("queued", string.Empty).Length > 0;
                rig.ChargePct = row["charge_pct"].IsNumber ? Math.Min(100, Math.Max(0, row.Int("charge_pct"))) : (int?)null;
                var cell = row["cell"].AsArray();
                rig.Cell = cell?.Count >= 2 ? (cell[0].AsInt(0), cell[1].AsInt(0)) : ((int, int)?)null;
                rig.Hopper = row["hopper_kg"].IsNumber && row["hopper_capacity_kg"].IsNumber ? (Math.Max(0L, row.Long("hopper_kg")), row.Long("hopper_capacity_kg")) : ((long, long)?)null;
                ReadDoing(rig, row, isMap: true);
            }
        }

        /// <summary>
        /// Whether a rig without a cell is on its way down the ramp or up it. The map has no cell for it until it is half down, in a scan that begins in the
        /// bay too. Only a launch and a recover need the ship, so of another act the status has to say that it is on this site.
        /// </summary>
        internal static bool IsOnRamp(string act, bool isOutHere) => act is "launch" or "recover" || act != null && act != "unload" && isOutHere;

        /// <summary>A field of the map is so wide, in centimeters.</summary>
        private const double CellCm = 1_000.0;

        /// <summary>The ship has left the site. What the map of it said of the rigs is over, and in the bay their charge changes.</summary>
        internal void ForgetSite()
        {
            foreach (var rig in _rigs.Values) (rig.ChargePct, rig.Cell, rig.Hopper, rig.OnMap) = (null, null, null, null);
            _onSiteByMap.Clear();
            Changes++;
        }

        private void ReadDoing(Rig of, JsonNode rig, bool isMap = false)
        {
            var doing = TacSimRigDoing.Read(rig);
            if (of.Told != null && doing?.Kind != of.Told.Kind) of.LastAct = of.Told.Kind;
            of.Told = doing;
            // One that parks still holds the rig, until it has come home and unloaded.
            of.WorksPlan = rig["plan"].Str("state") is "live" or "parking";
            ReadLode(of, rig, isMap);
            Changes++;
            if (doing?.StartedIc != null) Clock.AtLeast(doing.StartedIc.Value);
        }

        /// <summary>
        /// What the drill asks and what came up. What a rig had when the player came in is shown, and is no news.
        /// </summary>
        private void ReadLode(Rig of, JsonNode rig, bool isMap)
        {
            var key = (_hull, of.Slot);
            of.Ask = TacSimCoreAsk.Read(rig["ask"]);
            of.Find = TacSimCoreFind.Read(rig["find"]);
            of.Core = TacSimCoreTold.Read(rig["core"]);
            of.HomeIc = rig["home_ic"].IsNumber ? rig.Long("home_ic") : (long?)null;
            bool isNew = of.Find != null && _findsHeard.Add(of.Find.Id);
            if (!_heardOf.Add(key) && isNew) OnTreasure?.Invoke(of.Find.Title);
            // A `tv.status` does not say what is in the hopper, and what is known of that stays.
            if (!isMap) return;
            of.Contents = TacSimHopperRow.Read(rig["contents"]);
            of.HopperWorth = rig.Long("hopper_worth_cr", 0);
            if (of.Contents == null) return;
            if (_hadAboard.TryGetValue(key, out var had) && of.Find == null)
                foreach (var row in of.Contents.Where(row => row.IsPrize && row.Quantity > had.Where(was => was.Good == row.Good).Sum(was => was.Quantity)))
                    OnTreasure?.Invoke(row.Words.ToUpperInvariant());
            _hadAboard[key] = of.Contents;
        }

        private bool IsHere(string hull) => hull.Length == 0 || _hull.Length == 0 || hull == _hull;

        private Rig Of(int slot)
        {
            if (!_rigs.TryGetValue(slot, out var rig)) _rigs[slot] = rig = new Rig { Slot = slot, Clock = Clock, Board = this };
            return rig;
        }

        private static readonly Regex Order = new Regex(@"^\+tv/(\d+)[ /](\w+)(.*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>The field that is open at the site of the ship: the server's own words for it, and short ones for a button.</summary>
        public (string Line, string OnButton)? Field { get; private set; }

        /// <summary>
        /// Reads `open_fields` of `port.operations`, or null where the ship is at no site. True when that is news.
        /// </summary>
        public bool ReadField(JsonNode openFields, JsonNode frame)
        {
            string here = frame?.Str("aboard_docked_port_name", string.Empty) ?? string.Empty;
            var row = here.Length > 0 ? openFields?["rows"].AsArray()?.Find(one => one.Str("port_name") == here) : null;
            string name = $"Field {row?.Int("ordinal", 0)}";
            var field = row == null ? ((string, string)?)null : ($"{name} is being fought on {here}. Surface work there waits until it settles.", $"{name} is open");
            if (field == Field) return false;
            Field = field;
            Changes++;
            return true;
        }

        /// <summary>
        /// The field that is open here, when the server refuses this order because of it, or null. The rule is that of the calls
        /// of `field_gate` in `port/tv.rs`. A rig that has left the field still comes home. So do `release` and `load`: the server takes both from a pair
        /// in the field at the ramp, or from one that has left it, and nobody tells this client which pair that is. They go out, and its answer stands.
        /// </summary>
        public (string Line, string OnButton)? FieldRefuses(string order)
        {
            var words = Order.Match(order ?? string.Empty);
            if (Field == null || !words.Success) return null;
            string rest = words.Groups[3].Value.Trim();
            return words.Groups[2].Value.ToLowerInvariant() switch
            {
                "launch" or "scan" or "sound" or "dump" or "drive" or "unload" or "tow" or "pickup" or "scrap" => Field,
                "mine" => rest == "stop" ? null : Field,
                _ => null,
            };
        }

        /// <summary>
        /// The rig that this order is for, when the server refuses it because of what the rig does now, or null. The rule is that
        /// of `busy_refusal`, `run_refusal` and `plan_holds` in `surface/act/commands.rs`: a rig does one act at a time, and one
        /// that drills also scans, sounds and looks at a way. One that works a plan does none of that, and its run is not stopped
        /// by hand: the plan is cleared first.
        /// </summary>
        public Rig Refuses(string order)
        {
            var words = Order.Match(order ?? string.Empty);
            if (!words.Success || !int.TryParse(words.Groups[1].Value, out int slot) || !_rigs.TryGetValue(slot, out var rig) || (rig.Doing == null && !rig.WorksPlan)) return null;
            string rest = words.Groups[3].Value.Trim();
            bool drills = rig.Doing != null && rig.Doing.IsRun && !rig.WorksPlan;
            bool goes = rest == "go" || rest.EndsWith(" go", StringComparison.Ordinal);
            return words.Groups[2].Value.ToLowerInvariant() switch
            {
                "launch" => true,
                // Between two steps of a plan the server takes it from a rig that has left a field, and does not say which one has.
                "recover" => rig.Doing != null,
                "dump" => true,
                "unload" => true,
                "mine" => rest != "stop" || rig.WorksPlan,
                "scan" => !drills,
                "sound" => !drills,
                "drive" => goes || !drills,
                // These say what they would do at any time, and no plan is in their way.
                "tow" => goes && rig.Doing != null,
                "pickup" => goes && rig.Doing != null,
                "scrap" => goes && rig.Doing != null,
                _ => false,
            } ? rig : null;
        }
    }

    /// <summary>What was read of one ore at the site: the nearest place for a drive, seen from the rig.</summary>
    public readonly struct TacSimSiteReading
    {
        public readonly string Target;
        public readonly int Metres;

        private readonly bool? _isHere;

        /// <param name="isHere">Whether the rig stands on it, where the cells say so. Without them the distance does.</param>
        public TacSimSiteReading(string target, int metres, bool? isHere = null)
        {
            Target = target;
            Metres = metres;
            _isHere = isHere;
        }

        /// <summary>A pocket is named with a number, as `C117`. A scan alone reads fields.</summary>
        public static bool IsPocket(string target) => target.Length > 0 && char.IsDigit(target[target.Length - 1]);

        /// <summary>How near the middle of a field or of a pocket a rig stands on it.</summary>
        private const int FieldMetres = 40;
        public const int PocketMetres = 10;
        public bool IsHere => _isHere ?? Metres <= (IsPocket(Target) ? PocketMetres : FieldMetres);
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
