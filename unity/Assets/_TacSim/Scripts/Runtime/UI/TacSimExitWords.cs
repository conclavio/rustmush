using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// An exit of a room as the log names it: where it leads, and which way. The server sends the name with the letters that a
    /// player may type, as `Dockmaster &lt;D&gt;`, and the way stands among its other names.
    /// </summary>
    internal static class TacSimExitWords
    {
        private static readonly Regex Letters = new Regex(@"\s*<([^<>]{1,6})>\s*$", RegexOptions.Compiled);

        /// <summary>The first of these that the exit has. Aboard, `forward` says more than the `out` beside it.</summary>
        private static readonly string[] Ways =
        {
            "north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest", "forward", "aft", "up", "down", "in", "out",
        };

        private static readonly Dictionary<string, string> Short = new Dictionary<string, string>
        {
            ["n"] = "north", ["ne"] = "northeast", ["e"] = "east", ["se"] = "southeast", ["s"] = "south", ["sw"] = "southwest", ["w"] = "west", ["nw"] = "northwest",
            ["u"] = "up", ["d"] = "down",
        };

        private static readonly Dictionary<string, string> Kinds = new Dictionary<string, string>
        {
            ["stair"] = "stair", ["stairs"] = "stair", ["ladder"] = "ladder", ["lift"] = "lift", ["hatch"] = "hatch",
        };

        /// <summary>The name without its letters, and the way, or nothing when the exit does not say one or its name does already.</summary>
        internal static (string name, string way) Of(MushExitRef exit)
        {
            string whole = (exit?.Name ?? string.Empty).Trim();
            var letters = Letters.Match(whole);
            string name = letters.Success && letters.Index > 0 ? whole.Substring(0, letters.Index) : whole;
            string typed = letters.Success ? letters.Groups[1].Value.ToLowerInvariant() : string.Empty;
            var others = (exit?.Aliases ?? new List<string>()).Select(alias => (alias ?? string.Empty).Trim().ToLowerInvariant()).ToList();
            var inName = new HashSet<string>(name.ToLowerInvariant().Split(' '));

            // The letters of a name are no way: `E` is Engineering, and `IN` the inner hatch.
            var ways = others.Where(alias => alias != typed || alias.Length > 2).Select(alias => Short.TryGetValue(alias, out string full) ? full : alias).ToList();
            string way = Ways.FirstOrDefault(ways.Contains) ?? string.Empty;
            string kind = others.Where(Kinds.ContainsKey).Select(alias => Kinds[alias]).FirstOrDefault() ?? string.Empty;
            if (inName.Contains(way)) way = string.Empty;
            if (inName.Contains(kind) || way.Length > 0 && way != "up" && way != "down") kind = string.Empty;
            return (name, $"{kind} {way}".Trim());
        }

        /// <summary>The name and the way in one, for a line that only tells of the exit.</summary>
        internal static string Plain(MushExitRef exit)
        {
            var (name, way) = Of(exit);
            return way.Length == 0 ? name : $"{name} {way}";
        }

        /// <summary>What `goto` takes for this exit. The first of its other names is the shortest one that its builder gave it.</summary>
        internal static string Typed(MushExitRef exit) =>
            (exit?.Aliases ?? new List<string>()).FirstOrDefault(alias => !string.IsNullOrWhiteSpace(alias)) ?? Of(exit).name;

        /// <summary>Whether the other name, from the pack of the client, is that of this exit.</summary>
        internal static bool IsNamed(MushExitRef exit, string label) =>
            !string.IsNullOrWhiteSpace(label) && string.Equals(Of(exit).name, Of(new MushExitRef { Name = label }).name, StringComparison.OrdinalIgnoreCase);
    }
}
