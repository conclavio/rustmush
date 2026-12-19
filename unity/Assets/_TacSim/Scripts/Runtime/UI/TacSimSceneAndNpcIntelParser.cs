using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    public sealed class SceneParticipantEntry
    {
        public string Name = string.Empty;
        public bool IsCurrentTurn;
    }

    public sealed class InformantIntelEntry
    {
        public string Ago = string.Empty;
        public string Subject = string.Empty;
        public string Kind = string.Empty;
        public string Room = string.Empty;
        public string Detail = string.Empty;
        public string Provenance = string.Empty;
        public string FactionPool = string.Empty;
    }

    public sealed class NpcRelationshipSnapshot
    {
        public bool HasData;
        public string TargetNpc = string.Empty;
        public string Familiarity = string.Empty;
        public string Trust = string.Empty;
        public string Disposition = string.Empty;
        public string FactionName = string.Empty;
        public string FactionStandingBand = string.Empty;
        public string Notice = string.Empty;
    }

    public sealed class SceneAndNpcIntelSnapshot
    {
        // RP Scene (+scene / +timestop/who)
        public bool HasSceneCheck;
        public bool InScene;
        public string SceneId = string.Empty;
        public string SceneTitle = string.Empty;
        public string SceneStatus = string.Empty;
        public int SceneRound;
        public string TurnLine = string.Empty;
        public string NudgeLine = string.Empty;
        public readonly List<SceneParticipantEntry> Participants = new List<SceneParticipantEntry>();
        public readonly List<string> ConsentLines = new List<string>();

        // Recap (+recap / +recap/archive)
        public string RecapHeader = string.Empty;
        public int? RecapArchivePage;
        public bool RecapHasOlderArchive;
        public string RecapNotice = string.Empty;
        public readonly List<string> RecapLines = new List<string>();

        // Informant Intel Log (+intel)
        public bool HasIntelData;
        public string IntelHeader = string.Empty;
        public string IntelNotice = string.Empty;
        public readonly List<InformantIntelEntry> IntelRecords = new List<InformantIntelEntry>();

        // Private NPC Relationship & Lore (+npc/relationship, +npc/lore)
        public readonly NpcRelationshipSnapshot Relationship = new NpcRelationshipSnapshot();
        public string LoreTargetNpc = string.Empty;
        public string LoreTopic = string.Empty;
        public string LoreNotice = string.Empty;
        public readonly List<string> LoreLines = new List<string>();
    }

    /// <summary>
    /// Wave T pure parser, stateful line folder, and safe command builder for:
    /// - RP Turn-Based Scenes &amp; Recap Archive (+scene, +timestop/*, +recap, +recap/archive)
    /// - Informant Intel Log (+intel, +intel &lt;subject&gt;, +intel/clear)
    /// - Private NPC Relationships &amp; Authored Lore (+npc/relationship, +npc/lore)
    /// </summary>
    public sealed class TacSimSceneAndNpcIntelState
    {
        private enum StreamMode
        {
            None = 0,
            SceneParticipants = 1,
            SceneConsent = 2,
            RecapLines = 3,
            IntelList = 4,
            NpcRelationship = 5,
            NpcLore = 6
        }

        private static readonly Regex SceneHeaderRx = new Regex(
            @"^(.+?)\s+\(scene\s+#(\d+)\)\s+[—-]+\s+(.+)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex RoundTurnRx = new Regex(
            @"^Round\s+(\d+)\s+[—-]+\s+(.+)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex RecapHeaderRx = new Regex(
            @"^Recap of\s+(.+?)\s+\(scene\s+#(\d+)\)(?:\s+[—-]+\s+as you witnessed it:|:\s*(.+))$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        // Review B-43: server emits `Recap of {title} (scene #{id}), archive page {page} — as you witnessed it:` (`mush-scenes/src/commands.rs:1418`).
        private static readonly Regex RecapArchiveHeaderRx = new Regex(
            @"^(?:Recap of\s+.+?\s+\(scene\s+#\d+\),\s*archive\s+page\s+(\d+)\s+[—-]+\s+as you witnessed it:|(?:Archive recap|Recap archive)\b.*page\s+(\d+))",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex IntelHeaderRx = new Regex(
            @"^(?:Your intel log|Intel about\s+.+?)\s+[—-]+\s+\d+\s+records?,\s+newest first:$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex IntelRowRx = new Regex(
            @"^(\S+)\s+ago\s+(.+?)\s+\[([^\]]+)\](?:\s+in\s+([^:]+))?:\s*(.+?)\s{2,}\(([^)]+)\)(?:\s{2,}\[to\s+([^\]]+)\])?$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex RelFamiliarityRx = new Regex(
            @"^Familiarity:\s*([^.]+)\.?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RelTrustRx = new Regex(
            @"^Trust:\s*([^.]+)\.?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RelDispositionRx = new Regex(
            @"^Disposition:\s*([^.]+)\.?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RelStandingRx = new Regex(
            @"^Public standing with\s+(.+?):\s*([^.]+)\.",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex LoreEntryRx = new Regex(
            @"^([^:]{1,128}):\s+(.+)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public SceneAndNpcIntelSnapshot Snapshot { get; } = new SceneAndNpcIntelSnapshot();
        private StreamMode _stream = StreamMode.None;
        private bool _awaitingLoreReply;

        public void Reset()
        {
            Snapshot.HasSceneCheck = false;
            Snapshot.InScene = false;
            Snapshot.SceneId = string.Empty;
            Snapshot.SceneTitle = string.Empty;
            Snapshot.SceneStatus = string.Empty;
            Snapshot.SceneRound = 0;
            Snapshot.TurnLine = string.Empty;
            Snapshot.NudgeLine = string.Empty;
            Snapshot.Participants.Clear();
            Snapshot.ConsentLines.Clear();

            Snapshot.RecapHeader = string.Empty;
            Snapshot.RecapArchivePage = null;
            Snapshot.RecapHasOlderArchive = false;
            Snapshot.RecapNotice = string.Empty;
            Snapshot.RecapLines.Clear();

            Snapshot.HasIntelData = false;
            Snapshot.IntelHeader = string.Empty;
            Snapshot.IntelNotice = string.Empty;
            Snapshot.IntelRecords.Clear();

            Snapshot.Relationship.HasData = false;
            Snapshot.Relationship.TargetNpc = string.Empty;
            Snapshot.Relationship.Familiarity = string.Empty;
            Snapshot.Relationship.Trust = string.Empty;
            Snapshot.Relationship.Disposition = string.Empty;
            Snapshot.Relationship.FactionName = string.Empty;
            Snapshot.Relationship.FactionStandingBand = string.Empty;
            Snapshot.Relationship.Notice = string.Empty;

            Snapshot.LoreTargetNpc = string.Empty;
            Snapshot.LoreTopic = string.Empty;
            Snapshot.LoreNotice = string.Empty;
            Snapshot.LoreLines.Clear();

            _stream = StreamMode.None;
            _awaitingLoreReply = false;
        }

        public void PrepareRecapQuery(int? archivePage = null)
        {
            Snapshot.RecapArchivePage = archivePage;
            Snapshot.RecapLines.Clear();
            Snapshot.RecapNotice = string.Empty;
            _stream = StreamMode.RecapLines;
        }

        public void PrepareRelationshipQuery(string npcName)
        {
            Snapshot.Relationship.TargetNpc = SanitizeToken(npcName, 64);
            Snapshot.Relationship.Notice = string.Empty;
        }

        public void PrepareLoreQuery(string npcName, string topic)
        {
            Snapshot.LoreTargetNpc = SanitizeToken(npcName, 64);
            Snapshot.LoreTopic = SanitizeToken(topic, 128);
            Snapshot.LoreNotice = string.Empty;
            Snapshot.LoreLines.Clear();
            _awaitingLoreReply = true;
            _stream = StreamMode.NpcLore;
        }

        public static string BuildTimestopCommand(string action = null)
        {
            if (string.IsNullOrWhiteSpace(action)) return "+timestop";
            switch (action.Trim().ToLowerInvariant())
            {
                case "who": return "+timestop/who";
                case "next": return "+timestop/next";
                case "pause": return "+timestop/pause";
                case "resume": return "+timestop/resume";
                case "rewind": return "+timestop/rewind";
                case "leave": return "+timestop/leave";
                case "end": return "+timestop/end";
                default: return null;
            }
        }

        public static string BuildRecapCommand(int? archivePage = null)
        {
            if (!archivePage.HasValue) return "+recap";
            int p = archivePage.Value < 0 ? 0 : archivePage.Value;
            return "+recap/archive " + p;
        }

        public static string BuildIntelQueryCommand(string subjectFilter = null)
        {
            string clean = SanitizeToken(subjectFilter, 64);
            return string.IsNullOrEmpty(clean) ? "+intel" : "+intel " + clean;
        }

        public static string BuildIntelClearCommand() => "+intel/clear";

        public static string BuildNpcRelationshipCommand(string npcName)
        {
            string clean = SanitizeToken(npcName, 64).Replace("=", string.Empty).Trim();
            return string.IsNullOrEmpty(clean) ? null : "+npc/relationship " + clean;
        }

        public static string BuildNpcLoreCommand(string npcName, string topic)
        {
            string cleanNpc = SanitizeToken(npcName, 64).Replace("=", string.Empty).Trim();
            string cleanTopic = SanitizeToken(topic, 128);
            if (string.IsNullOrEmpty(cleanNpc) || string.IsNullOrEmpty(cleanTopic)) return null;
            return "+npc/lore " + cleanNpc + "=" + cleanTopic;
        }

        public bool IsInPlayerAuthoredStream =>
            _stream == StreamMode.RecapLines || _stream == StreamMode.IntelList;

        public bool IngestOutput(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            bool changed = false;
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (IngestLine(lines[i])) changed = true;
            }
            return changed;
        }

        private bool IngestLine(string rawLine)
        {
            if (string.IsNullOrWhiteSpace(rawLine)) return false;
            bool indented = rawLine.StartsWith("  ", StringComparison.Ordinal);
            string trimmed = rawLine.Trim();

            // ---- Narrative Recap (+recap / +recap/archive) — check archive BEFORE RecapHeaderRx ----
            Match rah = RecapArchiveHeaderRx.Match(trimmed);
            if (rah.Success)
            {
                string pageStr = rah.Groups[1].Success ? rah.Groups[1].Value : rah.Groups[2].Value;
                Snapshot.RecapHeader = trimmed;
                Snapshot.RecapArchivePage = int.TryParse(pageStr, out int p) ? p : 0;
                Snapshot.RecapLines.Clear();
                Snapshot.RecapNotice = string.Empty;
                _stream = StreamMode.RecapLines;
                return true;
            }

            Match rh = RecapHeaderRx.Match(trimmed);
            if (rh.Success)
            {
                Snapshot.RecapHeader = trimmed;
                Snapshot.RecapLines.Clear();
                Snapshot.RecapHasOlderArchive = false;
                if (rh.Groups[3].Success)
                {
                    Snapshot.RecapNotice = rh.Groups[3].Value.Trim();
                    if (Snapshot.RecapNotice.IndexOf("+recap/archive", StringComparison.OrdinalIgnoreCase) >= 0)
                        Snapshot.RecapHasOlderArchive = true;
                    _stream = StreamMode.None;
                }
                else
                {
                    Snapshot.RecapNotice = string.Empty;
                    _stream = StreamMode.RecapLines;
                }
                return true;
            }

            if ((trimmed.StartsWith("Nothing of scene #", StringComparison.OrdinalIgnoreCase) &&
                 trimmed.IndexOf("is archived yet", StringComparison.OrdinalIgnoreCase) >= 0) ||
                string.Equals(trimmed, "No such archive page.", StringComparison.OrdinalIgnoreCase))
            {
                Snapshot.RecapNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            // ---- RP Scene (+scene / +timestop/who) ----
            if (trimmed == "You are not in a scene.")
            {
                Snapshot.HasSceneCheck = true;
                Snapshot.InScene = false;
                Snapshot.SceneTitle = string.Empty;
                Snapshot.SceneStatus = "idle";
                Snapshot.SceneRound = 0;
                Snapshot.TurnLine = string.Empty;
                Snapshot.Participants.Clear();
                Snapshot.ConsentLines.Clear();
                Snapshot.RecapNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            Match sh = SceneHeaderRx.Match(trimmed);
            if (sh.Success)
            {
                Snapshot.HasSceneCheck = true;
                Snapshot.InScene = true;
                Snapshot.SceneTitle = sh.Groups[1].Value.Trim();
                Snapshot.SceneId = sh.Groups[2].Value.Trim();
                Snapshot.SceneStatus = sh.Groups[3].Value.Trim();
                Snapshot.Participants.Clear();
                Snapshot.ConsentLines.Clear();
                Snapshot.NudgeLine = string.Empty;
                _stream = StreamMode.None;
                return true;
            }

            Match rt = RoundTurnRx.Match(trimmed);
            if (rt.Success && Snapshot.InScene)
            {
                Snapshot.SceneRound = int.TryParse(rt.Groups[1].Value, out int r) ? r : 0;
                Snapshot.TurnLine = trimmed;
                return true;
            }

            if (trimmed == "Participants (turn order):")
            {
                Snapshot.Participants.Clear();
                _stream = StreamMode.SceneParticipants;
                return true;
            }

            if (trimmed == "Consent:")
            {
                Snapshot.ConsentLines.Clear();
                _stream = StreamMode.SceneConsent;
                return true;
            }

            if (trimmed.StartsWith("Nudge:", StringComparison.Ordinal))
            {
                Snapshot.NudgeLine = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (indented && _stream == StreamMode.SceneParticipants)
            {
                if (trimmed.StartsWith("(paused by", StringComparison.OrdinalIgnoreCase))
                {
                    Snapshot.NudgeLine = trimmed;
                    return true;
                }
                bool isTurn = trimmed.EndsWith("<=", StringComparison.Ordinal);
                string name = isTurn ? trimmed.Substring(0, trimmed.Length - 2).Trim() : trimmed;
                if (!string.IsNullOrEmpty(name))
                {
                    Snapshot.Participants.Add(new SceneParticipantEntry { Name = name, IsCurrentTurn = isTurn });
                    return true;
                }
            }

            if (indented && _stream == StreamMode.SceneConsent)
            {
                Snapshot.ConsentLines.Add(trimmed);
                return true;
            }

            if (indented && _stream == StreamMode.RecapLines)
            {
                if (trimmed.IndexOf("+recap/archive", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Snapshot.RecapHasOlderArchive = true;
                    Snapshot.RecapNotice = trimmed;
                    return true;
                }
                Snapshot.RecapLines.Add(trimmed);
                return true;
            }

            // ---- Informant Intel Log (+intel) ----
            if (trimmed.StartsWith("You have no intel on file.", StringComparison.Ordinal) ||
                trimmed.StartsWith("No intel on file about ", StringComparison.Ordinal))
            {
                Snapshot.HasIntelData = true;
                Snapshot.IntelHeader = string.Empty;
                Snapshot.IntelRecords.Clear();
                Snapshot.IntelNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (trimmed.StartsWith("Cleared ", StringComparison.Ordinal) &&
                trimmed.IndexOf("personal intel", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Snapshot.IntelNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (IntelHeaderRx.IsMatch(trimmed))
            {
                Snapshot.HasIntelData = true;
                Snapshot.IntelHeader = trimmed;
                Snapshot.IntelNotice = string.Empty;
                Snapshot.IntelRecords.Clear();
                _stream = StreamMode.IntelList;
                return true;
            }

            if (indented && _stream == StreamMode.IntelList)
            {
                Match im = IntelRowRx.Match(trimmed);
                if (im.Success)
                {
                    Snapshot.IntelRecords.Add(new InformantIntelEntry
                    {
                        Ago = im.Groups[1].Value.Trim(),
                        Subject = im.Groups[2].Value.Trim(),
                        Kind = im.Groups[3].Value.Trim(),
                        Room = im.Groups[4].Success ? im.Groups[4].Value.Trim() : string.Empty,
                        Detail = im.Groups[5].Value.Trim(),
                        Provenance = im.Groups[6].Value.Trim(),
                        FactionPool = im.Groups[7].Success ? im.Groups[7].Value.Trim() : string.Empty
                    });
                    return true;
                }
            }

            // ---- Private NPC Relationship (+npc/relationship) ----
            if (trimmed == "Your relationship with this NPC:")
            {
                Snapshot.Relationship.HasData = true;
                Snapshot.Relationship.Familiarity = string.Empty;
                Snapshot.Relationship.Trust = string.Empty;
                Snapshot.Relationship.Disposition = string.Empty;
                Snapshot.Relationship.FactionName = string.Empty;
                Snapshot.Relationship.FactionStandingBand = string.Empty;
                Snapshot.Relationship.Notice = string.Empty;
                _stream = StreamMode.NpcRelationship;
                return true;
            }

            if (trimmed == "No relationship is available here.")
            {
                Snapshot.Relationship.HasData = false;
                Snapshot.Relationship.Notice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (_stream == StreamMode.NpcRelationship)
            {
                Match fm = RelFamiliarityRx.Match(trimmed);
                if (fm.Success) { Snapshot.Relationship.Familiarity = fm.Groups[1].Value.Trim(); return true; }
                Match tm = RelTrustRx.Match(trimmed);
                if (tm.Success) { Snapshot.Relationship.Trust = tm.Groups[1].Value.Trim(); return true; }
                Match dm = RelDispositionRx.Match(trimmed);
                if (dm.Success) { Snapshot.Relationship.Disposition = dm.Groups[1].Value.Trim(); return true; }
                Match sm = RelStandingRx.Match(trimmed);
                if (sm.Success)
                {
                    Snapshot.Relationship.FactionName = sm.Groups[1].Value.Trim();
                    Snapshot.Relationship.FactionStandingBand = sm.Groups[2].Value.Trim();
                    return true;
                }
                if (trimmed.StartsWith("Personal feelings and public reputation", StringComparison.Ordinal))
                {
                    Snapshot.Relationship.Notice = trimmed;
                    _stream = StreamMode.None;
                    return true;
                }
            }

            // ---- Private NPC Lore (+npc/lore) ----
            if (trimmed == "No lore is available on that topic.")
            {
                Snapshot.LoreLines.Clear();
                Snapshot.LoreNotice = trimmed;
                _awaitingLoreReply = false;
                _stream = StreamMode.None;
                return true;
            }

            if (_awaitingLoreReply && _stream == StreamMode.NpcLore)
            {
                Match lm = LoreEntryRx.Match(trimmed);
                if (lm.Success)
                {
                    Snapshot.LoreLines.Add(trimmed);
                    Snapshot.LoreNotice = string.Empty;
                    return true;
                }
                _awaitingLoreReply = false;
                _stream = StreamMode.None;
            }

            if (!indented)
            {
                _stream = StreamMode.None;
                _awaitingLoreReply = false;
            }
            return false;
        }

        private static string SanitizeToken(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string cleaned = raw.Replace("\r", " ").Replace("\n", " ").Trim();
            if (cleaned.Length > maxLen) cleaned = cleaned.Substring(0, maxLen).Trim();
            return cleaned;
        }
    }
}
