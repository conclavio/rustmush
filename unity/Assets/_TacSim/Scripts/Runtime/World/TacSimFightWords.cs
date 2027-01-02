using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TacSim.World
{
    /// <summary>Every sentence of the client in a fight. What the server says stands whole and is not formed here.</summary>
    internal static class TacSimFightWords
    {
        internal const string QuitsToMind = "Your unit goes to its mind; BOARD takes it back.", QuitsField = "Your unit goes to its mind until you are back.", QuitsOthers = "The match goes on without you.", QuitsAndEnds = "The match ends.", QuitsPod = "You cannot come back into this match.";
        internal const string AskingForMap = "Asking for the map.", CannotMove = "The machine cannot move.", NoTarget = "No target.", AllLost = "All guns are lost.", NoGuns = "This machine has no guns.",
            PowerOff = "Power is off.", PowerStarting = "Power is coming up.", PowerOffLong = "Power is off. A thermal sight finds a cold machine only from close by.", NoSensors = "A wreck has no sensors.",
            NotToldApart = "Not told apart yet. Keep it in sight.", NoReading = "No reading yet. Drive closer.", NotReadable = "The squad cannot be read, so no order can be given.", BuiltInMind = "This machine flies its built-in mind.",
            NeedsTarget = "needs a target", NobodyToOrder = "You have no squad to order.", NotInField = "A unit leaves a field up the ramp of its carrier.", OwnWreck = "Your machine is a wreck.", LogSays = "in the log", NoOrder = "No order to answer.",
            NoJammer = "This machine has no jammer.", FliesNow = "It flies by this one now.", NotOnMap = "Nobody can place it on the map.",
            NoGunNow = "No gun can fire now.", NotSeated = "Nobody sits at the controls.", OnlyLeader = "Only the leader of the detachment gives orders.", ThatIsYourAnswer = "That is your answer.", NoPlace = "Pick a place.", NoUnit = "Pick a unit.";

        // ---- Names -------------------------------------------------------------------------------------------

        private static string Spaced(string id) => (id ?? string.Empty).Replace('_', ' ').Trim();
        private static string Capital(string words) => words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words.Substring(1);

        /// <summary>`machine gun`, for the middle of a sentence. One that this client does not know stands with its own name.</summary>
        internal static string GunInside(string id) => Spaced(id);
        internal static string Gun(string id) => Capital(GunInside(id));

        /// <summary>A part, a plate or a word of the feed in words: `left track`.</summary>
        internal static string Inside(string id) => Spaced(id);

        private const string UnitPrefix = "tacsim.unit.";

        /// <summary>A machine by the name that the server has for it: `Mk1 biped`. One that is not there stands with its own name.</summary>
        internal static string Machine(string unitType)
        {
            string id = unitType ?? string.Empty;
            if (id.StartsWith(UnitPrefix, StringComparison.Ordinal)) id = id.Substring(UnitPrefix.Length);
            return id.Length == 0 ? null : TacSimReference.At("units")[id].Str("label") is { Length: > 0 } label ? label : Capital(Spaced(id));
        }

        /// <summary>`red team` in the simulator and `party D` in a field.</summary>
        internal static string SideOf(TacSimFightFrame frame) => frame.Party.Length == 0 ? null : frame.IsField ? $"party {frame.Party}" : frame.Party switch { "R" => "red team", "B" => "blue team", _ => $"party {frame.Party}" };
        internal static string Side(string party) => party switch { "R" => "red", "B" => "blue", _ => $"party {party}" };

        /// <summary>`Hold 6 v 6`, or `Hold · 6 v 6`. Without a running match in the newest answer nobody knows the size, and a range has no two sides. Null for a mode that nobody named.</summary>
        internal static string Played(TacSimFightFrame frame, (int Red, int Blue)? size, string between)
        {
            string mode = Capital(Inside(frame.Mode));
            return mode.Length == 0 ? null : size is { } sides && frame.Mode != "range" ? $"{mode}{between}{sides.Red} v {sides.Blue}" : mode;
        }

        internal static string Square((int X, int Y) cell) => string.Format(CultureInfo.InvariantCulture, "({0}, {1})", cell.X, cell.Y);

        /// <summary>`The Crossroads (B)`, or the square where no place has this cell.</summary>
        internal static string PlaceOf(TacSimFightMapData ground, (int X, int Y) cell, string letter = null)
        {
            var place = letter?.Length > 0 ? ground?.Places.FirstOrDefault(one => one.Letter == letter) : ground?.On(cell);
            return place != null ? $"{place.Name} ({place.Letter})" : letter?.Length > 0 ? letter : Square(cell);
        }

        // ---- Figures -----------------------------------------------------------------------------------------

        /// <summary>`5.1 s`, rounded up, so that it never reads 0 while something still waits.</summary>
        internal static string Seconds(long ms) => string.Format(CultureInfo.InvariantCulture, "{0:0.0} s", Math.Ceiling(ms / 100.0) / 10.0);
        /// <summary>`10:54`, and with hours `1:02:30`.</summary>
        internal static string Clock(long seconds) => seconds >= 3_600 ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", seconds / 3_600, seconds / 60 % 60, seconds % 60) : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", seconds / 60, seconds % 60);
        internal static string Count(int n, string one) => $"{n} {one}{(n == 1 ? string.Empty : "s")}";

        internal const long OldAfterMs = 2_000L, OldestMs = 3_000L;

        /// <summary>`440 m`, and from a kilometer on `1.1 km`, on the map and in the view.</summary>
        internal static string Distance(float meters) => meters >= 1_000f ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} km", meters / 1_000f) : $"{(int)Math.Round(meters)} m";

        /// <summary>`seen just now`, and from 2 s on `seen 2 s ago`, by the age that the newest frame tells. It stops at 3 s: the server takes an older one out of the list, and not the client.</summary>
        internal static string Seen(long ageMs) => ageMs < OldAfterMs ? "seen just now" : $"seen {Math.Min(ageMs, OldestMs) / 1_000L} s ago";
        internal static string Read(long ageMs) => ageMs < 1_000L ? "read just now" : ageMs < 60_000L ? $"read {ageMs / 1_000L} s ago" : $"read {ageMs / 60_000L} min ago";

        // ---- Guns --------------------------------------------------------------------------------------------

        internal static string Word(TacSimGunNow gun) => gun.Word switch
        {
            TacSimGunWord.Lost => "lost",
            TacSimGunWord.Empty => "empty",
            TacSimGunWord.OutOfReach => "out of reach",
            TacSimGunWord.TooHot => "too hot",
            TacSimGunWord.Loads => Seconds(gun.LeftMs),
            _ => "ready",
        };

        /// <summary>What holds a gun back as a sentence, or null for one that is ready.</summary>
        internal static string WhyNot(TacSimGunNow gun, TacSimFightFrame frame) => gun.Word switch
        {
            TacSimGunWord.Lost => $"The {GunInside(gun.Id)} is lost.",
            TacSimGunWord.Empty => $"The {GunInside(gun.Id)} is empty.",
            TacSimGunWord.OutOfReach => $"{frame.Lock?.Name} is out of the {GunInside(gun.Id)}'s reach.",
            TacSimGunWord.TooHot => $"Too hot for the {GunInside(gun.Id)}: {frame.Heat.Now} of {frame.Heat.Most}.",
            TacSimGunWord.Loads => $"{Gun(gun.Id)} ready in {Seconds(gun.LeftMs)}",
            _ => null,
        };

        /// <summary>What a contact is, for acts that no shot is part of.</summary>
        internal static string Is(TacSimFightFrame.Contact one) => $"{one.Name} is {(one.IsWreck ? "a wreck" : one.Side == TacSimFightSide.Friend ? "a friend" : one.Side == TacSimFightSide.Neutral ? "neutral" : TacSimContacts.WordOf(one.Side))}.";
        internal static string IsFriend(string name) => $"{name} is friendly. Nothing was fired.";
        internal static string IsWreck(string name) => $"{name} is a wreck. Nothing was fired.";
        internal static string IsNeutral(string name) => $"{name} is neutral. Nothing was fired: press again to fire on them.";
        internal static string RuleWouldFire(string name) => $"Your rule would fire at {name}. Press again to lock.";

        // ---- What ends something -----------------------------------------------------------------------------

        internal static string LeavesCenter(string callsign) => $"Press again to leave: the mind of {callsign} flies on, and you cannot come back into this match.";
        internal const string LeavesAndEnds = "Press again to leave: the match ends.", LeavesOthers = "Press again to leave: the match goes on without you.", NotScored = " The run is not scored.";
        internal static string Leaves(string callsign) => $"Press again to leave {callsign}. You cannot come back into this match.";
        internal static string GivesUp(string side) => $"Press again to send: {side} gives up the match, and the other side wins.";
        internal const string EndsForAll = "Press again to send: ends the match for all pilots, with no winner.";

        // ---- The strip ---------------------------------------------------------------------------------------

        /// <summary>What was ordered last from here, or how fast it goes while nobody here has ordered anything.</summary>
        internal static string Drives(TacSimFightFrame frame, TacSimFightMapData ground, int? setKph)
        {
            if (frame == null) return null;
            if (frame.Goal is { } goal) return $"drives to {PlaceOf(ground, goal)}";
            if (setKph is { } set) return set < 0 ? $"back {-set} kph" : set == 0 ? "stop" : $"set {set} kph";
            return frame.SpeedKph is { } now ? now < 0 ? $"at {-now} kph back" : $"at {now} kph" : null;
        }

        /// <summary>The same from the longest to the shortest, for a strip that has not always room for the name of a place.</summary>
        internal static IEnumerable<string> DrivesIn(TacSimFightFrame frame, TacSimFightMapData ground, int? setKph)
        {
            yield return Drives(frame, ground, setKph) ?? string.Empty;
            if (frame?.Goal is not { } goal) yield break;
            string to = ground?.On(goal)?.Letter ?? Square(goal);
            yield return $"drives to {to}";
            yield return $"to {to}";
        }

        internal static string NeedsSlots(int needs, int free) => $"needs {needs} free slot{(needs == 1 ? string.Empty : "s")}, {free} {(free == 1 ? "is" : "are")} free";
        internal static string NextSwitch(long ms) => $"next switch in {Math.Max(1L, (ms + 999L) / 1_000L)} s";

        /// <summary>An order of the detachment feed: `ADVANCE 120,88` with its place, and any other words whole in small letters.</summary>
        internal static (string Words, (int X, int Y)? Cell) OrderOf(string said, TacSimFightMapData ground)
        {
            var words = (said ?? string.Empty).Trim().Split(' ');
            if (words.Length == 2 && words[0] == "ADVANCE" && words[1].Split(',') is { Length: 2 } at && int.TryParse(at[0], NumberStyles.None, CultureInfo.InvariantCulture, out int x) && int.TryParse(at[1], NumberStyles.None, CultureInfo.InvariantCulture, out int y))
                return ($"advance to {PlaceOf(ground, (x, y))}", (x, y));
            // A name of a unit keeps its letters.
            bool isKnown = words.Length <= 2 && new[] { "HOLD", "ENGAGE", "SCREEN", "SUPPORT", "WITHDRAW" }.Contains(words[0]);
            return (isKnown ? string.Join(" ", words.Select((word, i) => i == 0 ? word.ToLowerInvariant() : word)) : (said ?? string.Empty).Trim().ToLowerInvariant(), null);
        }

        internal static string Names(IEnumerable<string> ids) => string.Join(", ", ids.Select(Inside));
    }
}
