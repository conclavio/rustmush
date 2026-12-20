using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    /// <summary>
    /// Wave A (P1): Classifies read-only UI hydration queries (so background tab fetches
    /// do not spam raw CLI echo &amp; ASCII dumps into the player's Comms chat log) and
    /// sanitizes raw HMAC offer tokens out of graphical NPC dialogue &amp; 3D speech bubbles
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
        /// True strictly for read-only UI hydration commands (never for state-mutating commands
        /// like `+works/buy`, `+debts/pay`, `+market/buy`, `+ship/undock`, or player chat).
        /// </summary>
        public static bool IsBackgroundUiQuery(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return false;
            string trimmed = command.Trim();
            int sp = trimmed.IndexOf(' ');
            string verb = (sp > 0 ? trimmed.Substring(0, sp) : trimmed).ToLowerInvariant();
            string rest = sp > 0 ? trimmed.Substring(sp + 1).Trim() : string.Empty;

            switch (verb)
            {
                case "+market/jobs":
                case "+market/history":
                case "+market/depth":
                case "+market/mine":
                case "+market/orders":
                case "+market/list":
                case "+works":
                case "+yard":
                case "+core":
                case "+bay":
                case "+debts":
                case "+ship/orders":
                case "+ship/hold":
                case "+credit":
                case "+salvage":
                case "+salvage/forsale":
                case "+salvage/inspect":
                case "+salvage/jobs":
                case "+sortie/crew":
                case "+sortie/contract":
                case "+coop/statement":
                case "+locker":
                case "@facility/list":
                case "+factions":
                case "+faction":
                case "+standing":
                case "+clocks":
                case "+territory":
                case "+operation":
                case "+chronicle":
                case "+chronicle/archive":
                case "+hull/box":
                case "+notes":
                case "+stations":
                case "+relay/outbox":
                case "+relay/purchases":
                case "+relay/receipts":
                case "+record":
                case "+enduser":
                case "+enduser/show":
                case "+jobs":
                case "+job":
                case "+travel/status":
                case "+seat/list":
                case "+crewcall/list":
                case "+timestop/who":
                case "+recap":
                case "+recap/archive":
                case "+intel":
                case "+npc/relationship":
                case "+npc/lore":
                case "+muster":
                case "+build/status":
                case "+build/show":
                case "@account/list":
                case "@account/show":
                case "@econ/approvals":
                case "@econ/history":
                case "@hold/list":
                case "@hold/show":
                case "@obligation/list":
                case "@obligation/show":
                case "@contract/list":
                case "@contract/show":
                case "@asset/list":
                case "@asset/show":
                case "@vault/list":
                case "@vault/show":
                case "@unitgrant/list":
                case "@unitgrant/check":
                case "@facility/show":
                case "@wo/list":
                case "@wo/show":
                case "@wo/quote":
                case "@deposit/list":
                case "@deposit/show":
                case "@claim/show":
                case "@license/show":
                case "@license":
                case "@salvage/status":
                case "@inv/show":
                case "@inv/reservations":
                case "+ship/captives":
                case "@corridor/show":
                case "@corridor/rules":
                case "@corridor/domain":
                case "+minds":
                case "+minds/next":
                case "+minds/holdings":
                case "+sortie/plans":
                case "+sortie/invitations":
                case "+sortie/plan":
                case "+sortie/active":
                case "+sortie/preflight":
                case "+sortie/operation":
                case "+sortie/history":
                case "+sortie/command-grants":
                case "@station/show":
                case "@journey":
                case "@journey/show":
                case "@journey/plan":
                case "@mind/list":
                case "@mind/info":
                case "@mind/check":
                case "@mind/doctrine":
                case "@mind/proves":
                case "@mind/proving":
                case "@mind/report":
                case "@recovery/status":
                case "+contacts":
                case "+contact":
                case "@prop/envelopes":
                case "@formation/list":
                case "@formation/show":
                case "@op/list":
                case "@op/show":
                case "@op/brief":
                case "@op/full":
                    return true;
                case "+haul":
                case "+escort":
                case "+survey":
                case "+passage":
                case "+party":
                case "+law":
                case "+home":
                case "+guest":
                case "+focus":
                case "+relay":
                case "+travel":
                case "+stakeout":
                case "+orders":
                case "+scene":
                case "+relaypair":
                case "+relayfleet":
                case "+field":
                case "+tv":
                case "+build":
                case "+ship/mind":
                case "+ship/posture":
                case "+tv/permissions":
                case "+tv/1/permissions":
                case "+tv/2/permissions":
                case "+tv/3/permissions":
                case "+tv/4/permissions":
                    return string.IsNullOrEmpty(rest);
                case "+tv/1":
                case "+tv/2":
                case "+tv/3":
                case "+tv/4":
                    return string.Equals(rest, "posture", StringComparison.OrdinalIgnoreCase);
                case "@tacsim/time":
                    return string.Equals(rest, "show", StringComparison.OrdinalIgnoreCase);
                case "@tacsim/pack":
                    return string.Equals(rest, "list", StringComparison.OrdinalIgnoreCase) ||
                           rest.StartsWith("show ", StringComparison.OrdinalIgnoreCase);
                default:
                    return false;
            }
        }

        /// <summary>
        /// Server system lines that carry urgent errors, warnings, combat/voyage events,
        /// or transaction confirmations should never be hidden from Comms.
        /// </summary>
        public static bool ShouldAlwaysShowInComms(string plainLine)
        {
            if (string.IsNullOrWhiteSpace(plainLine)) return false;
            return plainLine.IndexOf("refused", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   plainLine.IndexOf("cannot ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   plainLine.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   plainLine.IndexOf("doing that too fast", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   plainLine.IndexOf("too many commands queued", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   plainLine.IndexOf("too many actions are committing", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   plainLine.IndexOf("still committing", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   plainLine.IndexOf("clearance granted", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   plainLine.IndexOf("berth clamps", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   plainLine.IndexOf("docked at", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   plainLine.IndexOf("settled on the pad", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   plainLine.IndexOf("fired", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   plainLine.IndexOf("launched torpedo", StringComparison.OrdinalIgnoreCase) >= 0;
        }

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
