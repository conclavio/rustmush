using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    /// <summary>
    /// Wave A (P1): Sanitizes raw HMAC offer tokens out of graphical NPC dialogue &amp; 3D speech bubbles
    /// after 1-click offer chips have already extracted the wire command.
    /// </summary>
    public static class TacSimUiCommandSanitizer
    {
        private static readonly Regex RxPassageTokenLine = new Regex(
            @"^\s*\+passage/accept\s+#\d+=\d+\.\d+\.[0-9a-fA-F]{12,64}\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxPassageShortHint = new Regex(
            @"\(Or simply type:\s*\+passage/accept\s+#\d+\)\s*",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxQuestTokenLine = new Regex(
            @"^\s*\+quest/(?:accept|decline)\s+#\d+=\d+\.[0-9a-fA-F]{12,64}\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxInlinePassageToken = new Regex(
            @"\+passage/accept\s+#\d+=\d+\.\d+\.[0-9a-fA-F]{12,64}",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxInlineQuestToken = new Regex(
            @"\+quest/(?:accept|decline)\s+#\d+=\d+\.[0-9a-fA-F]{12,64}",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// Replaces raw signed HMAC offer command lines in NPC dialogue or system notices with
        /// concise in-world prose. Returns true if the text was modified.
        /// </summary>
        public static bool TrySanitizeChatProse(string rawText, out string sanitized)
        {
            if (string.IsNullOrEmpty(rawText))
            {
                sanitized = rawText ?? string.Empty;
                return false;
            }

            bool hasRawToken =
                RxInlinePassageToken.IsMatch(rawText) ||
                RxPassageShortHint.IsMatch(rawText) ||
                RxInlineQuestToken.IsMatch(rawText);

            if (!hasRawToken)
            {
                sanitized = rawText;
                return false;
            }

            string[] rawLines = rawText.Replace("\r\n", "\n").Split('\n');
            var kept = new List<string>(rawLines.Length);
            bool sawPassage = false;
            bool sawQuest = false;

            for (int i = 0; i < rawLines.Length; i++)
            {
                string line = rawLines[i];
                if (RxPassageTokenLine.IsMatch(line))
                {
                    sawPassage = true;
                    continue;
                }
                if (RxQuestTokenLine.IsMatch(line))
                {
                    sawQuest = true;
                    continue;
                }

                string cleaned = line;
                if (RxPassageShortHint.IsMatch(cleaned))
                {
                    sawPassage = true;
                    cleaned = RxPassageShortHint.Replace(cleaned, string.Empty);
                }
                if (RxInlinePassageToken.IsMatch(cleaned))
                {
                    sawPassage = true;
                    cleaned = RxInlinePassageToken.Replace(cleaned, "the Accept Passage button");
                }
                if (RxInlineQuestToken.IsMatch(cleaned))
                {
                    sawQuest = true;
                    cleaned = RxInlineQuestToken.Replace(cleaned, "the Quest button");
                }

                // Clean dangling "If those exact terms suit you, confirm:" trailing colon when token line was stripped.
                cleaned = Regex.Replace(
                    cleaned,
                    @"If those exact terms suit you,\s*confirm:\s*$",
                    "Use the Accept Passage button below to confirm.",
                    RegexOptions.IgnoreCase);

                if (!string.IsNullOrWhiteSpace(cleaned))
                    kept.Add(cleaned.Trim());
            }

            if (kept.Count == 0)
            {
                if (sawPassage)
                    kept.Add("Use the Accept Passage button below to confirm.");
                else if (sawQuest)
                    kept.Add("Use the Quest buttons below to respond.");
            }

            sanitized = string.Join(" ", kept);
            return !string.Equals(sanitized, rawText, StringComparison.Ordinal);
        }

        public static string SanitizeChatProse(string rawText)
        {
            return TrySanitizeChatProse(rawText, out string cleaned) ? cleaned : (rawText ?? string.Empty);
        }
    }
}
