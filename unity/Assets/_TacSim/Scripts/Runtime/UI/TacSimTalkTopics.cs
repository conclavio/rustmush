using System;
using System.Collections.Generic;

namespace TacSim.UI
{
    /// <summary>
    /// What one can ask a person of the ports at the press of a button. It goes by the whole name: two people share a part of one, and have
    /// nothing else in common. The web has the same questions in `tradePlans.ts`.
    /// </summary>
    internal static class TacSimTalkTopics
    {
        internal const string Rosalind = "Rosalind Qureshi-Mbeki", Ilse = "Ilse Oduya-Brandt";

        private static readonly (string Label, string Asks)[] Others =
        {
            ("Ask about First Captain hulls", "how do I charter a Co-op Dray?"),
            ("Ask about Stickney & Kirkwood lane", "how is the lane to Stickney looking?"),
        };

        private static readonly Dictionary<string, (string Label, string Asks)[]> Known = new Dictionary<string, (string Label, string Asks)[]>(StringComparer.OrdinalIgnoreCase)
        {
            [Ilse] = new[]
            {
                ("How do I enroll a Dray?", "how do I enroll for a Co-op Dray?"),
                ("Explain the lay & buyout", "how do the lay and buyout work?"),
                ("Check my statement", "can you check where my Co-op statement stands?"),
            },
            [Rosalind] = new[]
            {
                ("Ask about volatiles & fuel", "what are Occator's volatiles and reaction mass lines looking like?"),
                ("Ask about survey work", "what survey commissions is Occator running?"),
            },
            ["Margit Søndergaard-Achebe"] = new[]
            {
                ("Ask about concentrate & alloy", "how are the concentrate ask and Freeport Works alloy bid looking?"),
                ("Which claims consign here?", "which Belt claims consigned the concentrate on the board?"),
            },
            ["Dov Akintola"] = new[]
            {
                ("Ask about provisions cases", "how many cases of provisions do I need for Stickney?"),
                ("Ask about bunkering schedule", "how do I put reaction mass on my loading schedule?"),
            },
            ["Ines Zabala-Quinn"] = new[]
            {
                ("What do you pay for a sound part?", "what do you pay for a sound part?"),
                ("Which rounds fit my rig?", "which rounds fit my rig?"),
            },
            ["Nkem Halvorsen"] = new[]
            {
                ("Ask about Clearing & +credit", "how does Ceres Clearing handle pilot accounts?"),
                ("What is dry money?", "what do people mean by dry money versus wet money?"),
            },
            ["Corin Mbatha"] = new[]
            {
                ("Ask about hull valuation", "how does Tycho Mutual value a Dray on the board?"),
                ("Ask about Re-float Program", "how does the Re-float Program work?"),
            },
            ["Yusra \"Ma\" Petrossian"] = new[]
            {
                ("Ask about bunks & crew calls", "any bunks open or runs on the job board tonight?"),
                ("Who's in port?", "who got back to port last?"),
            },
        };

        /// <summary>The label of each, and what is said to the person, without their name before it.</summary>
        internal static IReadOnlyList<(string Label, string Asks)> Of(string name) =>
            name != null && Known.TryGetValue(name.Trim(), out var topics) ? topics : Others;

        /// <summary>`Ask Ma something`: the nickname, or else the first name. A title before it is no name.</summary>
        internal static string Hint(string name)
        {
            string said = (name ?? string.Empty).Trim();
            int from = said.IndexOf('"'), to = from < 0 ? -1 : said.IndexOf('"', from + 1);
            if (to > from + 1) return $"Ask {said.Substring(from + 1, to - from - 1).Trim()} something";
            var words = said.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return words.Length == 0 ? "Ask something" : $"Ask {words[Math.Max(0, words.Length - 2)]} something";
        }
    }
}
