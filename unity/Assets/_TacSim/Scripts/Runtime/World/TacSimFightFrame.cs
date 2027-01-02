using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using UnityEngine;

namespace TacSim.World
{
    /// <summary>Whose a contact is, as the server told it. The own side reads as a friend.</summary>
    internal enum TacSimFightSide { NotToldApart, Hostile, Friend, Neutral }

    /// <summary>`Unknown` for a word that this client does not know, and for none.</summary>
    internal enum TacSimFightPower { Unknown, Off, Starting, Online }

    /// <summary>
    /// One `arena.cockpit` frame, typed: the machine of the player and what it sees. Nothing in it has a default: what the server did not say is null,
    /// and never 0 or 100. It stands beside `ArenaCockpitState`, which the view and the older windows read.
    /// </summary>
    internal sealed class TacSimFightFrame
    {
        internal readonly long Match;
        /// <summary>The moment of the arena at which the frame was made. A read order sends the same one again.</summary>
        internal readonly long? TMs;
        internal readonly string Callsign = string.Empty, UnitType = string.Empty, Party = string.Empty, Mode = string.Empty, Posture = string.Empty;
        internal readonly TacSimFightPower Power;
        internal readonly bool IsWreck, IsImmobile, IsBlocked;
        internal readonly (int X, int Y)? Cell;
        /// <summary>East and north in the cells of the arena, in meters.</summary>
        internal readonly Vector2? At;
        internal readonly float? HeadingDeg;
        /// <summary>Negative when it drives back.</summary>
        internal readonly int? SpeedKph, MaxKph, ReverseKph;
        internal readonly int? SightM;
        /// <summary>How much of its reach a jammed receiver has left, in percent. Null for a clear one.</summary>
        internal readonly int? ReachPercent;
        /// <summary>Its own jammer: on, off, or null for a machine without one.</summary>
        internal readonly bool? JammerOn;
        /// <summary>False while fire is held.</summary>
        internal readonly bool? FireIsFree;
        /// <summary>Null for a machine that has no heat, and never an old one.</summary>
        internal readonly Warmth Heat;
        internal readonly string LockId;
        internal readonly int? LockRangeM;
        internal readonly IReadOnlyList<Contact> Contacts = Array.Empty<Contact>();
        /// <summary>The guns in the order of the feed. Empty when the machine has none left.</summary>
        internal readonly IReadOnlyList<Gun> Guns = Array.Empty<Gun>();
        internal readonly IReadOnlyList<Part> Parts = Array.Empty<Part>();
        internal readonly IReadOnlyList<Rule> Rules = Array.Empty<Rule>();
        internal readonly MindOf Mind;
        internal readonly Zone Objective;
        /// <summary>Where the machine drives to, or null. It is null again when the drive has ended, however it did.</summary>
        internal readonly (int X, int Y)? Goal;
        /// <summary>The own shots in the words of the server, or null.</summary>
        internal readonly string Score;
        internal readonly long? TimeLeftMs;
        /// <summary>The least chance that a rule may ask for, in percent.</summary>
        internal readonly int? FloorPercent;
        /// <summary>Whether the player leads the side, and so may give up the match. Null where nobody does.</summary>
        internal readonly bool? Leads;
        /// <summary>Whom the player may order now, or null for nobody.</summary>
        internal readonly Orders Command;
        /// <summary>The practice detachment as the server sent it, or null.</summary>
        internal readonly JsonNode Detachment;
        /// <summary>The simulator aboard a ship, or null.</summary>
        internal readonly Ship ShipSim;
        /// <summary>The site of an open field and its number, or null.</summary>
        internal readonly FieldOf Campaign;
        internal readonly IReadOnlyList<Notice> Notices = Array.Empty<Notice>();

        internal sealed class Warmth
        {
            internal int Now, Most;
            internal bool IsOver;
        }

        internal sealed class Gun
        {
            internal string Id = string.Empty;
            internal bool IsReady;
            internal long? ReadyInMs;
            internal int? Rounds, RoundsMax, HeatPerShot;
            /// <summary>The chance to hit the lock, as the server works it out.</summary>
            internal int? Percent;
            /// <summary>The lock stands in one of its bands.</summary>
            internal bool IsInReach;
            /// <summary>The end of its last band, in meters.</summary>
            internal int? ReachM;
        }

        internal sealed class Part
        {
            internal string Id = string.Empty, Condition = string.Empty;
            /// <summary>Null for a part that has nothing inside.</summary>
            internal int? Inside, InsideMax;
            internal IReadOnlyList<Plate> Plates = Array.Empty<Plate>();
            internal bool IsGone => Condition == "destroyed";
        }

        internal sealed class Plate
        {
            internal string Id = string.Empty;
            internal int Armor, Most;
        }

        internal sealed class Contact
        {
            /// <summary>It stays the same when `X3` becomes `BA`.</summary>
            internal string Id = string.Empty;
            internal string Name = string.Empty, UnitType = string.Empty;
            internal TacSimFightSide Side;
            /// <summary>Null while nobody can place it. It is on the list all the same.</summary>
            internal (int X, int Y)? Cell;
            internal int? RangeM, BearingDeg;
            /// <summary>`close`, `effective`, `far` or `beyond`.</summary>
            internal string Band = string.Empty;
            /// <summary>The side of it that is turned to the player: `front`, `left`, `right` or `rear`.</summary>
            internal string Aspect = string.Empty;
            internal bool? Moves;
            /// <summary>`intact`, `damaged`, `crippled`, `wreck`, or null without a reading.</summary>
            internal string Health;
            internal long? AgeMs;
            internal Reading Read;
            internal bool IsWreck;
            internal Vector2? At => Cell is { } cell ? new Vector2((cell.X + 0.5f) * MetersOfCell, (cell.Y + 0.5f) * MetersOfCell) : (Vector2?)null;
        }

        /// <summary>What a scan has read of a hull.</summary>
        internal sealed class Reading
        {
            /// <summary>Each part with its letter: `g`, `y`, `r` or `d`.</summary>
            internal IReadOnlyList<(string Part, char Letter)> Parts = Array.Empty<(string, char)>();
            internal IReadOnlyList<string> Fatal = Array.Empty<string>();
            internal long? AgeMs;
        }

        internal sealed class Rule
        {
            internal int Slot;
            /// <summary>The sentence of the server, whole.</summary>
            internal string Text = string.Empty;
            /// <summary>`fire`, `hold` or `lock`.</summary>
            internal string Does = string.Empty;
            internal string Gun = string.Empty;
            /// <summary>What a fire rule shoots at: `lock` is whatever is locked, and `best_hostile` is a lock that reads hostile.</summary>
            internal string Aim = string.Empty;
            internal bool Fires => Does == "fire";
            internal bool Holds => Does == "hold";
            internal bool Locks => Does == "lock";
        }

        internal sealed class MindOf
        {
            /// <summary>Null for a mind that is no doctrine of the house.</summary>
            internal string Name;
            internal IReadOnlyList<string> Profiles = Array.Empty<string>();
            internal int Active;
            /// <summary>`0`, `I`, `II` or `III`.</summary>
            internal string Class = string.Empty, Core = string.Empty;
            internal bool IsOff;
            /// <summary>The moment of the arena from which a switch is taken again, or null.</summary>
            internal long? NextSwitchAtMs;
            /// <summary>Only the mind that is built into the machine flies it.</summary>
            internal bool IsBuiltIn => IsOff || Class == "0";
            internal string Profile => Active >= 0 && Active < Profiles.Count ? Profiles[Active] : null;
        }

        /// <summary>The square that has to be held.</summary>
        internal sealed class Zone
        {
            internal (int X, int Y) Cell;
            internal string Letter = string.Empty;
            /// <summary>So many cells to each side of the middle one.</summary>
            internal int Radius;
            /// <summary>Null of a server that does not say it.</summary>
            internal int? HoldS;
            internal float Side => (2 * Radius + 1) * MetersOfCell;
        }

        internal sealed class Orders
        {
            internal IReadOnlyList<Squad> Squads = Array.Empty<Squad>();
            /// <summary>The one machine that flies beside the player, where the player does not lead.</summary>
            internal string Wingman;
        }

        internal sealed class Squad
        {
            internal string Id = string.Empty;
            internal IReadOnlyList<string> Units = Array.Empty<string>();
        }

        internal sealed class Ship
        {
            internal string Hull = string.Empty, Drill, Destination;
            internal int? TargetS;
            internal long? ArrivesInS;
            internal bool IsDocked;
            /// <summary>Whether another person sits in a pod there. Null of a server that does not say it.</summary>
            internal bool? Others;
        }

        internal sealed class FieldOf
        {
            internal string Site = string.Empty;
            internal int? No;
        }

        internal readonly struct Notice
        {
            internal readonly string Kind, Text;
            internal Notice(string kind, string text) => (Kind, Text) = (kind, text);
        }

        internal const float MetersOfCell = 10f;

        internal bool IsField => Campaign != null;
        internal Contact Lock => LockId == null ? null : Contacts.FirstOrDefault(one => one.Id == LockId);
        /// <summary>The gun that a bare `FIRE` fires, by the rule of the server: the cannon, else the first one that is there.</summary>
        internal Gun MainGun => Guns.FirstOrDefault(gun => gun.Id == "cannon") ?? Guns.FirstOrDefault();

        /// <summary>Null of a frame that says that nobody sits at the controls.</summary>
        internal static TacSimFightFrame Read(JsonNode d) => d == null || !d.IsObject || !d["match"].IsNumber || d["seated"].Kind == JsonKind.Bool && !d.Bool("seated") ? null : new TacSimFightFrame(d, null);

        /// <summary>
        /// The same frame, with the simulator of the ship that the frame before had. A server of before leaves it out of the frames that answer an order,
        /// and a match does not leave a ship.
        /// </summary>
        internal TacSimFightFrame After(TacSimFightFrame before) => ShipSim != null || before?.ShipSim == null || before.Match != Match || Campaign != null ? this : new TacSimFightFrame(_from, before.ShipSim);

        private readonly JsonNode _from;

        private TacSimFightFrame(JsonNode d, Ship ship)
        {
            _from = d;
            Match = d.Long("match");
            TMs = Num(d["t_ms"]);
            (Callsign, UnitType, Party) = (Word(d, "callsign"), Word(d, "unit_type"), Word(d, "party"));
            (Mode, Posture) = (Word(d, "mode"), Word(d, "posture"));
            Power = Word(d, "power") switch { "online" => TacSimFightPower.Online, "starting" => TacSimFightPower.Starting, "off" => TacSimFightPower.Off, _ => TacSimFightPower.Unknown };
            (IsWreck, IsImmobile, IsBlocked) = (d.Bool("wreck"), d.Bool("immobile"), d.Bool("blocked"));
            Cell = CellOf(d["cell"]);
            At = Num(d["x_cm"]) is { } x && Num(d["y_cm"]) is { } y ? new Vector2(x / 100f, y / 100f) : (Vector2?)null;
            HeadingDeg = Num(d["heading_mdeg"]) / 1_000f ?? Int(d["heading_deg"]);
            (SpeedKph, MaxKph, ReverseKph) = (Int(d["speed_kph"]), Int(d["max_speed_kph"]), Int(d["reverse_kph"]));
            SightM = Int(d["sight_m"]);
            ReachPercent = Int(d["receiver"]["reach_percent"]);
            JammerOn = Word(d, "ecm") switch { "on" => true, "off" => false, _ => (bool?)null };
            FireIsFree = d["weapons_free"].Kind == JsonKind.Bool ? d.Bool("weapons_free") : (bool?)null;
            if (Int(d["heat"]["heat"]) is { } warm && Int(d["heat"]["max"]) is { } most) Heat = new Warmth { Now = warm, Most = most, IsOver = d["heat"].Bool("overheated") };
            LockId = d.Str("lock");
            LockRangeM = Int(d["lock_range_m"]);
            Contacts = Rows(d["contacts"]).Select(row => ContactOf(row, d["scan_tables"])).ToList();
            Guns = Rows(d["weapons"]).Select(GunOf).ToList();
            Parts = Rows(d["sections"]).Select(PartOf).ToList();
            Rules = Rows(d["rules"]).Select(RuleOf).ToList();
            Mind = MindFrom(d["mind"]);
            if (CellOf(d["objective"]["cell"]) is { } square)
                Objective = new Zone { Cell = square, Letter = Word(d["objective"], "letter"), Radius = Int(d["objective"]["radius_cells"]) ?? 0, HoldS = Int(d["objective"]["hold_s"]) };
            Goal = d["motor"]["outcome"].IsNull ? CellOf(d["motor"]["goal"]) : null;
            Score = d["score"].Str("text");
            TimeLeftMs = Num(d["time_left_ms"]);
            FloorPercent = Int(d["odds_floor_permille"]) is { } floor ? (floor + 9) / 10 : (int?)null;
            Leads = d["leads"].Kind == JsonKind.Bool ? d.Bool("leads") : (bool?)null;
            if (d["command"].IsObject)
                Command = new Orders
                {
                    Wingman = d["command"].Str("wingman"),
                    Squads = Rows(d["command"]["squads"]).Select(row => new Squad { Id = Word(row, "id"), Units = Texts(row["units"]) }).ToList(),
                };
            Detachment = d["detachment"].IsNull ? null : d["detachment"];
            ShipSim = d["ship_sim"].IsObject ? ShipOf(d["ship_sim"]) : ship;
            if (d["campaign"].IsObject) Campaign = new FieldOf { Site = Word(d["campaign"], "site"), No = Int(d["campaign"]["field"]) };
            Notices = Rows(d["notices"]).Select(row => new Notice(Word(row, "kind"), Word(row, "text"))).ToList();
        }

        // ---- Reading -----------------------------------------------------------------------------------------

        private static long? Num(JsonNode node) => node.IsNumber ? node.AsLong() : (long?)null;
        private static int? Int(JsonNode node) => node.IsNumber ? node.AsInt() : (int?)null;
        private static string Word(JsonNode node, string key) => node.Str(key, string.Empty);
        private static IEnumerable<JsonNode> Rows(JsonNode node) => (node.AsArray() ?? new List<JsonNode>()).Where(row => row.IsObject);
        private static IReadOnlyList<string> Texts(JsonNode node) => (node.AsArray() ?? new List<JsonNode>()).Select(one => one.AsString()).Where(one => !string.IsNullOrEmpty(one)).ToList();
        private static (int X, int Y)? CellOf(JsonNode node) => node.AsArray() is { Count: >= 2 } cell && cell[0].IsNumber && cell[1].IsNumber ? (cell[0].AsInt(), cell[1].AsInt()) : ((int, int)?)null;

        private static Gun GunOf(JsonNode row) => new Gun
        {
            Id = Word(row, "id"), IsReady = row.Bool("ready"), ReadyInMs = Num(row["ready_in_ms"]), Rounds = Int(row["rounds"]), RoundsMax = Int(row["rounds_max"]), HeatPerShot = Int(row["heat_per_shot"]),
            Percent = Int(row["percent"]), IsInReach = row["range_band"].IsObject, ReachM = row["bands_cm"].AsArray() is { Count: > 0 } bands && Num(bands[bands.Count - 1]) is { } end ? (int)(end / 100L) : (int?)null,
        };

        private static Part PartOf(JsonNode row) => new Part
        {
            Id = Word(row, "id"), Condition = Word(row, "condition"), Inside = Int(row["internals"]), InsideMax = Int(row["internals_max"]),
            Plates = Rows(row["facets"]).Where(one => one["armor"].IsNumber && one["armor_max"].IsNumber).Select(one => new Plate { Id = Word(one, "id"), Armor = one.Int("armor"), Most = one.Int("armor_max") }).ToList(),
        };

        private static Contact ContactOf(JsonNode row, JsonNode tables) => new Contact
        {
            Id = Word(row, "id") is { Length: > 0 } id ? id : Word(row, "designator"), Name = Word(row, "designator"), UnitType = Word(row, "unit_type"),
            Side = Word(row, "relation") switch { "hostile" => TacSimFightSide.Hostile, "own" or "friend" => TacSimFightSide.Friend, "neutral" => TacSimFightSide.Neutral, _ => TacSimFightSide.NotToldApart },
            Cell = CellOf(row["cell"]), RangeM = Int(row["range_m"]), BearingDeg = Int(row["bearing_deg"]), Band = Word(row, "band"), Aspect = Word(row, "aspect"),
            Moves = row["moving"].Kind == JsonKind.Bool ? row.Bool("moving") : (bool?)null, Health = row.Str("health"), AgeMs = Num(row["age_ms"]),
            IsWreck = row.Bool("reads_dead") || row.Str("health") == "wreck", Read = ReadingOf(row, tables),
        };

        private static Reading ReadingOf(JsonNode row, JsonNode tables)
        {
            var found = row["condition"];
            string letters = found.Str("bands");
            var names = Int(found["table"]) is { } at && at >= 0 && at < tables.Count ? Texts(tables[at]) : Array.Empty<string>();
            if (string.IsNullOrEmpty(letters) || names.Count == 0) return null;
            return new Reading { Parts = names.Zip(letters, (name, letter) => (name, letter)).ToList(), Fatal = Texts(row["fatal"]), AgeMs = Num(found["age_ms"]) };
        }

        private static Rule RuleOf(JsonNode row)
        {
            var (rule, terms) = (row["rule"], row["rule"]["condition"]);
            string does = Word(rule, "action");
            return new Rule
            {
                Slot = row.Int("slot"), Text = Word(row, "text"), Does = does.StartsWith("hold", StringComparison.Ordinal) ? "hold" : does,
                Gun = Word(terms, "weapon") is { Length: > 0 } gun ? gun : Word(rule, "weapon"), Aim = Word(terms["target"], "target"),
            };
        }

        private static MindOf MindFrom(JsonNode mind) => !mind.IsObject ? null : new MindOf
        {
            Name = mind.Str("name"), Profiles = Texts(mind["profiles"]), Active = mind.Int("active"), Class = Word(mind, "class"), Core = Word(mind, "core"), IsOff = mind.Bool("off"), NextSwitchAtMs = Num(mind["next_switch_ms"]),
        };

        private static Ship ShipOf(JsonNode ship) => new Ship
        {
            Hull = Word(ship, "hull_name"), Drill = ship.Str("drill_title"), TargetS = Int(ship["target_s"]), Destination = ship.Str("voyage_dest"), ArrivesInS = Num(ship["voyage_eta_s"]),
            IsDocked = ship.Bool("docked"), Others = ship["others"].Kind == JsonKind.Bool ? ship.Bool("others") : (bool?)null,
        };
    }
}
