using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// A page of `docs/help` as text for the window. The pages are Markdown whose lines end at a fixed width. Here a
    /// paragraph is one line, which the window breaks at its own width, and the marks are bold and colored words.
    /// </summary>
    internal static class TacSimHelpText
    {
        private static readonly Regex Heading = new Regex(@"^#{1,6} +(.*)$", RegexOptions.Compiled);
        private static readonly Regex Item = new Regex(@"^\s*(?:[-*]|(\d+\.)) +(.*)$", RegexOptions.Compiled);
        private static readonly Regex Rule = new Regex(@"^\|[\s:|-]+\|?$", RegexOptions.Compiled);
        private static readonly Regex Code = new Regex("`([^`]+)`", RegexOptions.Compiled);
        private static readonly Regex Strong = new Regex(@"\*\*(.+?)\*\*", RegexOptions.Compiled);
        private static readonly Regex Slanted = new Regex(@"(?<![\w*])\*(?! )([^*]+)\*(?!\w)", RegexOptions.Compiled);

        /// <summary>The page, cut before each heading of the second level.</summary>
        public static IEnumerable<string> Sections(string page)
        {
            foreach (string section in (page ?? string.Empty).Replace("\r", string.Empty).Replace("\n## ", "\0## ").Split('\0'))
                yield return Section(section.Trim());
        }

        private static string Section(string markdown)
        {
            var lines = new List<string>();
            bool goesOn = false, fenced = false;
            foreach (string raw in MushProtocol.EscapeUnityRichText(markdown).Split('\n'))
            {
                string line = raw.TrimEnd();
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    fenced = !fenced;
                    goesOn = false;
                }
                else if (fenced)
                {
                    lines.Add($"<color=#A5E3FF>    {line}</color>");
                }
                else if (line.Length == 0)
                {
                    lines.Add(string.Empty);
                    goesOn = false;
                }
                else if (Heading.Match(line) is { Success: true } heading)
                {
                    lines.Add($"<color=#6BE8FF><b>{heading.Groups[1].Value}</b></color>");
                    goesOn = false;
                }
                else if (line[0] == '|')
                {
                    if (!Rule.IsMatch(line)) lines.Add("• " + string.Join(" — ", line.Trim('|').Split('|')).Replace("  ", " ").Trim());
                    goesOn = false;
                }
                else if (Item.Match(line) is { Success: true } item)
                {
                    lines.Add($"{(item.Groups[1].Success ? item.Groups[1].Value : "•")} {item.Groups[2].Value}");
                    goesOn = true;
                }
                else if (goesOn)
                {
                    lines[lines.Count - 1] += " " + line.TrimStart();
                }
                else
                {
                    lines.Add(line.TrimStart());
                    goesOn = true;
                }
            }
            string text = string.Join("\n", lines);
            text = Code.Replace(text, "<color=#A5E3FF>$1</color>");
            text = Strong.Replace(text, "<b>$1</b>");
            return Slanted.Replace(text, "<i>$1</i>");
        }
    }
}
