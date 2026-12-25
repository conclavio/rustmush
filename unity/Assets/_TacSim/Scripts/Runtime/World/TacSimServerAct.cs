using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;

namespace TacSim.World
{
    /// <summary>
    /// The acts that spend or end something, by the server's list (`crates/mush-proto/src/acts.rs`, ruling Q-53-7), which
    /// `reference.json` carries. The twin of `web/src/lib/tacsim/acts.ts`: all three clients are held to the lines of
    /// `web/src/lib/fixtures/act_lines.json`.
    /// </summary>
    public sealed class TacSimServerAct
    {
        private static readonly Lazy<List<TacSimServerAct>> Rows = new Lazy<List<TacSimServerAct>>(() => TacSimReference.At("acts").AsArray()
            .Select(row => new TacSimServerAct
            {
                Command = row.Str("command"),
                Words = row.Str("words"),
                Ends = row.Str("ends"),
                Says = row.Str("says"),
            }).ToList());

        private static readonly Regex Slot = new Regex(@"/\d+(?=/|$)", RegexOptions.CultureInvariant);
        /// <summary>A purchase can still say `max=` and `to=` after the `go`.</summary>
        private static readonly Regex Go = new Regex(@"[\s=]go(?:[\s=]+(?:max|to)[\s=]+[^\s=]+)*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public string Command { get; private set; }
        /// <summary>The words that come first after the command, or empty when any will do.</summary>
        public string Words { get; private set; }
        /// <summary>What a line ends with that does the act: without it the server only states the terms.</summary>
        public string Ends { get; private set; }
        /// <summary>What the act does, for a first press that knows no more of it.</summary>
        public string Says { get; private set; }

        public static IReadOnlyList<TacSimServerAct> All => Rows.Value;

        /// <summary>The act that <paramref name="line"/> does, or null when one press sends it.</summary>
        public static TacSimServerAct Of(string line)
        {
            var words = (line ?? string.Empty).ToLowerInvariant().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return null;
            // `+tv/2 scrap go`: the slot is no part of the command.
            string command = Slot.Replace(words[0], string.Empty);
            return Rows.Value.Find(act => act.Command == command && act.Begins(words) && act.EndsIn(line.TrimEnd()));
        }

        private bool Begins(string[] words)
        {
            var wants = Words.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return words.Length > wants.Length && wants.SequenceEqual(words.Skip(1).Take(wants.Length))
                || wants.Length == 0;
        }

        private bool EndsIn(string line) => Ends == "go" ? Go.IsMatch(line) : line.EndsWith(Ends, StringComparison.Ordinal);
    }
}
