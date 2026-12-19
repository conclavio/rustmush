using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    public sealed class WorldFactionEntry
    {
        public string Name = string.Empty;
        public int KnownMembers;
        public bool IsMember;
        public string MemberTitle = string.Empty;
        public bool IsHiddenStaff;
        public bool HasStanding;
        public string StandingBand = string.Empty;
        public int StandingScore;
    }

    public sealed class StandingCauseReceipt
    {
        public int Delta;
        public string Reason = string.Empty;
        public string Cause = string.Empty;
        public bool Voided;
    }

    public sealed class WorldClockEntry
    {
        public string Title = string.Empty;
        public int Filled;
        public int Segments;
        public string Faction = string.Empty;
        public bool Completed;

        public float Ratio => Segments > 0 ? Math.Max(0f, Math.Min(1f, (float)Filled / Segments)) : 0f;
    }

    public sealed class TerritoryHoldingEntry
    {
        public string Holder = string.Empty;
        public string Kind = string.Empty;
        public string SinceDate = string.Empty;
        public readonly List<string> ContestedBy = new List<string>();
    }

    public sealed class TerritoryRegionEntry
    {
        public string Name = string.Empty;
        public bool IsUnclaimed;
        public string MapFootprint = string.Empty;
        public readonly List<TerritoryHoldingEntry> Holdings = new List<TerritoryHoldingEntry>();

        public bool IsContested
        {
            get
            {
                for (int i = 0; i < Holdings.Count; i++)
                {
                    if (Holdings[i].ContestedBy.Count > 0) return true;
                }
                return false;
            }
        }
    }

    public sealed class OperationWorkOffer
    {
        public string Kind = string.Empty; // "haul", "escort", or "bid"
        public string JobId = string.Empty;
        public string Summary = string.Empty;
        public string Pay = string.Empty;
        public string Venue = string.Empty;
    }

    public sealed class OperationSnapshot
    {
        public bool HasData;
        public bool IsActive;
        public string OperationId = string.Empty;
        public string Headline = string.Empty;
        public string Stake = string.Empty;
        public string WindowLine = string.Empty;
        public string DecisionRule = string.Empty;
        public int TankFarmCurrentT = -1;
        public int TankFarmThresholdT = -1;
        public string TankFarmGood = "propellant";
        public string HolderLine = string.Empty;
        public readonly List<WorldClockEntry> Clocks = new List<WorldClockEntry>();
        public readonly List<OperationWorkOffer> OpenWork = new List<OperationWorkOffer>();
        public readonly List<string> PastOperations = new List<string>();
    }

    public sealed class ChronicleEventEntry
    {
        public string Summary = string.Empty;
        public readonly List<string> Entities = new List<string>();
        public bool Retconned;
    }

    public sealed class WorldAffairsSnapshot
    {
        public readonly List<WorldFactionEntry> Factions = new List<WorldFactionEntry>();
        public readonly List<WorldClockEntry> Clocks = new List<WorldClockEntry>();
        public readonly List<TerritoryRegionEntry> Territories = new List<TerritoryRegionEntry>();
        public readonly OperationSnapshot Operation = new OperationSnapshot();
        public readonly List<ChronicleEventEntry> Chronicle = new List<ChronicleEventEntry>();
        public int ChronicleArchivePage = -1; // -1 = recent tail
        public string ChronicleNotice = string.Empty;

        public string SelectedFactionName = string.Empty;
        public readonly List<string> SelectedFactionDossierLines = new List<string>();
        public readonly List<StandingCauseReceipt> SelectedFactionReceipts = new List<StandingCauseReceipt>();
    }

    /// <summary>
    /// Wave O: Pure, headless-testable state collector and parser for Corridor World Affairs
    /// (`+factions`, `+faction <name>`, `+standing`, `+clocks`, `+territory`, `+operation`, `+chronicle`).
    /// </summary>
    public sealed class TacSimWorldAffairsState
    {
        private enum CaptureStream
        {
            None = 0,
            FactionsList = 1,
            ClocksList = 2,
            TerritoryList = 3,
            ChronicleList = 4,
            OperationBlock = 5,
            FactionDossier = 6,
            StandingReceipts = 7
        }

        private static readonly Regex RxFactionListRow = new Regex(
            @"^(?<name>.+?)(?:\s+\[HIDDEN\])?\s+\((?<count>\d+)\s+known\s+members?\)(?:\s+[—-]\s+you\s+are\s+(?<role>.+))?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxStandingRow = new Regex(
            @"^(?<name>[^:]{2,72}):\s*(?<band>[A-Za-z][A-Za-z -]{1,30})\s*\((?<score>[+-]?\d+)\)\.?$",
            RegexOptions.Compiled);

        private static readonly Regex RxStandingReceipt = new Regex(
            @"^(?<delta>[+-]\d+):\s*(?<reason>.+?)\s+\[(?<cause>[^\]]+)\](?<void>\s+\(voided\))?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxClockRow = new Regex(
            @"^(?<title>.+?)\s+\[(?<filled>\d+)/(?<segs>\d+)\]\s+[—-]\s+(?<faction>.+)$",
            RegexOptions.Compiled);

        private static readonly Regex RxTerritoryRow = new Regex(
            @"^(?<region>.+?)\s+[—-]\s+(?<rest>.+)$",
            RegexOptions.Compiled);

        private static readonly Regex RxTerritoryMap = new Regex(
            @"\s+\[map:\s*(?<map>[^\]]+)\]\s*$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Review B-16: `since_date()` contains a comma (e.g. "March 1, 2350", `mush-faction/src/data.rs:521-524`).
        private static readonly Regex RxTerritoryHold = new Regex(
            @"^(?<holder>.+?)\s+\((?<kind>[^,()]+?)\s+since\s+(?<since>.+?)(?:,\s*contested\s+by\s+(?<contest>[^)]+))?\)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxOpActive = new Regex(
            @"^The Isidis operation\s+\(operation\s+(?<id>\d+)\):",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxOpDecision = new Regex(
            @"stands\s+at\s+(?<thresh>\d+)\s*t\s+of\s+(?<good>.+?)\s+when\s+the\s+window\s+closes\.(?:\s*It\s+holds\s+(?<cur>\d+)\s*t\s+now\.)?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxOpClock = new Regex(
            @"^(?<title>.+?)\s+\((?<side>[^)]+)\):\s*(?<filled>\d+)\s+of\s+(?<segs>\d+)(?<done>,\s*filled)?\.?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxOpHaul = new Regex(
            @"^Haul\s+(?<id>\d+)\s+for\s+the\s+Freeport:\s*(?<body1>.+?);\s*pays\s+(?<pay>.+?)\.\s*Take\s+it\s+at\s+(?<venue>[^:]+):",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxOpEscort = new Regex(
            @"^Escort\s+(?<id>\d+)\s+for\s+the\s+Freeport:\s*(?<body1>.+?);\s*pays\s+(?<pay>.+?)\.\s*Take\s+it\s+at\s+(?<venue>[^:]+):",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Review B-182: Server `op_page.rs:526-527` emits Republic customs bids under `Open work:`.
        private static readonly Regex RxOpBid = new Regex(
            @"^The\s+Republic's\s+bid:\s*(?<body1>.+?)\s+at\s+(?<pay>.+?)\s+a\s+tonne\s+at\s+(?<venue>[^.]+)\.\s*Sell\s+into\s+it\s+there:\s*\+market/sell\s+(?<id>\d+)=",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxChronicleArchiveHeader = new Regex(
            @"^Previously,\s+in\s+the\s+chronicle\s+\(archive\s+page\s+(?<page>\d+)\):",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxChronicleEntities = new Regex(
            @"\s+\[(?<ents>[^\]]+)\]\s*$",
            RegexOptions.Compiled);

        private static readonly Regex RxSafeFactionToken = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9 .,'&_-]{0,63}$",
            RegexOptions.Compiled);

        private readonly WorldAffairsSnapshot _snapshot = new WorldAffairsSnapshot();
        private CaptureStream _stream = CaptureStream.None;
        private string _pendingInspectFaction = string.Empty;
        private bool _opInPastSection;
        private bool _opInWorkSection;

        public WorldAffairsSnapshot Snapshot => _snapshot;

        public void Reset()
        {
            _snapshot.Factions.Clear();
            _snapshot.Clocks.Clear();
            _snapshot.Territories.Clear();
            ResetOperation();
            _snapshot.Chronicle.Clear();
            _snapshot.ChronicleArchivePage = -1;
            _snapshot.ChronicleNotice = string.Empty;
            _snapshot.SelectedFactionName = string.Empty;
            _snapshot.SelectedFactionDossierLines.Clear();
            _snapshot.SelectedFactionReceipts.Clear();
            _stream = CaptureStream.None;
            _pendingInspectFaction = string.Empty;
        }

        public void BeginFactionInspect(string factionName)
        {
            string clean = SanitizeFactionName(factionName);
            if (string.IsNullOrEmpty(clean)) return;
            _snapshot.SelectedFactionName = clean;
            _pendingInspectFaction = clean;
            _snapshot.SelectedFactionDossierLines.Clear();
            _snapshot.SelectedFactionReceipts.Clear();
        }

        public static string SanitizeFactionName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string trimmed = raw.Trim();
            if (!RxSafeFactionToken.IsMatch(trimmed)) return string.Empty;
            return trimmed;
        }

        public static string BuildFactionInspectCommand(string factionName)
        {
            string safe = SanitizeFactionName(factionName);
            return string.IsNullOrEmpty(safe) ? string.Empty : $"+faction {safe}";
        }

        public static string BuildStandingInspectCommand(string factionName)
        {
            string safe = SanitizeFactionName(factionName);
            return string.IsNullOrEmpty(safe) ? string.Empty : $"+standing {safe}";
        }

        public static string BuildOperationAcceptCommand(OperationWorkOffer offer, string hullId)
        {
            if (offer == null || string.IsNullOrWhiteSpace(offer.JobId)) return string.Empty;
            string job = offer.JobId.Trim();
            for (int i = 0; i < job.Length; i++)
            {
                if (!char.IsDigit(job[i])) return string.Empty;
            }
            if (string.Equals(offer.Kind, "haul", StringComparison.OrdinalIgnoreCase))
                return $"+haul/accept {job}";
            if (string.Equals(offer.Kind, "bid", StringComparison.OrdinalIgnoreCase))
                return $"+market/sell {job}=all";
            if (string.Equals(offer.Kind, "escort", StringComparison.OrdinalIgnoreCase))
            {
                string cleanHull = (hullId ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(cleanHull))
                {
                    if (!cleanHull.StartsWith("#", StringComparison.Ordinal))
                        cleanHull = "#" + cleanHull;
                    bool ok = cleanHull.Length > 1;
                    for (int i = 1; i < cleanHull.Length && ok; i++)
                    {
                        if (!char.IsDigit(cleanHull[i])) ok = false;
                    }
                    if (ok)
                        return $"+escort/accept {job} with={cleanHull}";
                }
                return $"+escort/accept {job}";
            }
            return string.Empty;
        }

        public static float NormalizeStandingRatio(int score)
        {
            int clamped = Math.Max(-100, Math.Min(100, score));
            return (clamped + 100f) / 200f;
        }

        public static string StandingColorHex(int score, string band)
        {
            string b = (band ?? string.Empty).Trim().ToLowerInvariant();
            if (score >= 60 || b.Contains("allied") || b.Contains("devoted") || b.Contains("champion"))
                return "#4CE8FF";
            if (score >= 25 || b.Contains("trusted") || b.Contains("warm") || b.Contains("friendly"))
                return "#5BE59C";
            if (score <= -50 || b.Contains("hostile") || b.Contains("enemy") || b.Contains("hated"))
                return "#FF5B6B";
            if (score <= -15 || b.Contains("cold") || b.Contains("unfriendly") || b.Contains("wary"))
                return "#FF9955";
            return "#8FAFC8";
        }

        /// <summary>
        /// Ingests one server output block (may contain embedded newlines) and returns true
        /// when any World Affairs state changed.
        /// </summary>
        public bool IngestOutput(string rawBlock)
        {
            if (string.IsNullOrWhiteSpace(rawBlock)) return false;
            string[] lines = rawBlock.Replace("\r\n", "\n").Split('\n');
            bool changed = false;
            for (int i = 0; i < lines.Length; i++)
            {
                if (IngestSingleLine(lines[i]))
                    changed = true;
            }
            return changed;
        }

        private bool IngestSingleLine(string rawLine)
        {
            if (string.IsNullOrWhiteSpace(rawLine)) return false;
            bool indented = rawLine.Length >= 2 && rawLine[0] == ' ' && rawLine[1] == ' ';
            string trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed)) return false;

            // --- Stream headers & empty-state notices ---
            if (string.Equals(trimmed, "Factions:", StringComparison.Ordinal))
            {
                _stream = CaptureStream.FactionsList;
                for (int i = 0; i < _snapshot.Factions.Count; i++)
                    _snapshot.Factions[i].KnownMembers = 0;
                return true;
            }
            if (string.Equals(trimmed, "No factions are known.", StringComparison.Ordinal))
            {
                _stream = CaptureStream.None;
                _snapshot.Factions.Clear();
                return true;
            }

            if (string.Equals(trimmed, "Faction clocks you know of:", StringComparison.Ordinal))
            {
                _stream = CaptureStream.ClocksList;
                _snapshot.Clocks.Clear();
                return true;
            }
            if (string.Equals(trimmed, "You know of no active faction clocks.", StringComparison.Ordinal))
            {
                _stream = CaptureStream.None;
                _snapshot.Clocks.Clear();
                return true;
            }

            if (string.Equals(trimmed, "Territory:", StringComparison.Ordinal))
            {
                _stream = CaptureStream.TerritoryList;
                _snapshot.Territories.Clear();
                return true;
            }
            if (string.Equals(trimmed, "No territory is mapped.", StringComparison.Ordinal))
            {
                _stream = CaptureStream.None;
                _snapshot.Territories.Clear();
                return true;
            }

            if (string.Equals(trimmed, "Previously, in the chronicle:", StringComparison.Ordinal))
            {
                _stream = CaptureStream.ChronicleList;
                _snapshot.Chronicle.Clear();
                _snapshot.ChronicleArchivePage = -1;
                _snapshot.ChronicleNotice = string.Empty;
                return true;
            }
            var archMatch = RxChronicleArchiveHeader.Match(trimmed);
            if (archMatch.Success)
            {
                _stream = CaptureStream.ChronicleList;
                _snapshot.Chronicle.Clear();
                _snapshot.ChronicleArchivePage = int.TryParse(archMatch.Groups["page"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) ? p : 0;
                _snapshot.ChronicleNotice = string.Empty;
                return true;
            }
            if (string.Equals(trimmed, "The chronicle is empty so far.", StringComparison.Ordinal))
            {
                _stream = CaptureStream.None;
                _snapshot.Chronicle.Clear();
                _snapshot.ChronicleArchivePage = -1;
                _snapshot.ChronicleNotice = trimmed;
                return true;
            }
            if (trimmed.StartsWith("Nothing of the chronicle is archived yet", StringComparison.Ordinal) ||
                string.Equals(trimmed, "No such archive page.", StringComparison.Ordinal) ||
                trimmed.StartsWith("Reading archive page ", StringComparison.Ordinal))
            {
                _snapshot.ChronicleNotice = trimmed;
                return true;
            }

            // --- Isidis Operation headers ---
            var opActive = RxOpActive.Match(trimmed);
            if (opActive.Success || trimmed.StartsWith("No operation is declared at Isidis.", StringComparison.Ordinal))
            {
                ResetOperation();
                _snapshot.Operation.HasData = true;
                _snapshot.Operation.IsActive = opActive.Success;
                _snapshot.Operation.OperationId = opActive.Success ? opActive.Groups["id"].Value : string.Empty;
                _snapshot.Operation.Headline = trimmed;
                _stream = CaptureStream.OperationBlock;
                _opInPastSection = false;
                _opInWorkSection = false;
                return true;
            }

            // --- Standing rows (standalone or followed by receipts) ---
            if (!indented)
            {
                var standingMatch = RxStandingRow.Match(trimmed);
                if (standingMatch.Success)
                {
                    string fName = standingMatch.Groups["name"].Value.Trim();
                    string band = standingMatch.Groups["band"].Value.Trim();
                    int score = int.TryParse(standingMatch.Groups["score"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sc) ? sc : 0;
                    var entry = GetOrCreateFaction(fName);
                    entry.HasStanding = true;
                    entry.StandingBand = band;
                    entry.StandingScore = score;

                    if (!string.IsNullOrEmpty(_snapshot.SelectedFactionName) &&
                        string.Equals(_snapshot.SelectedFactionName, fName, StringComparison.OrdinalIgnoreCase))
                    {
                        _snapshot.SelectedFactionReceipts.Clear();
                        _stream = CaptureStream.StandingReceipts;
                    }
                    return true;
                }
            }

            // --- Faction Dossier header match when inspecting a selected faction ---
            if (!indented && !string.IsNullOrEmpty(_pendingInspectFaction) &&
                (string.Equals(trimmed, _pendingInspectFaction, StringComparison.OrdinalIgnoreCase) ||
                 trimmed.StartsWith(_pendingInspectFaction + "  (also known as ", StringComparison.OrdinalIgnoreCase)))
            {
                _snapshot.SelectedFactionDossierLines.Clear();
                _snapshot.SelectedFactionDossierLines.Add(trimmed);
                _stream = CaptureStream.FactionDossier;
                return true;
            }

            // --- Stream body continuations ---
            switch (_stream)
            {
                case CaptureStream.FactionsList:
                    if (!indented)
                    {
                        _stream = CaptureStream.None;
                        return false;
                    }
                    return ParseFactionListRow(trimmed);

                case CaptureStream.ClocksList:
                    if (!indented)
                    {
                        _stream = CaptureStream.None;
                        return false;
                    }
                    return ParseClockRow(trimmed);

                case CaptureStream.TerritoryList:
                    if (!indented)
                    {
                        _stream = CaptureStream.None;
                        return false;
                    }
                    return ParseTerritoryRow(trimmed);

                case CaptureStream.ChronicleList:
                    if (!indented)
                    {
                        _stream = CaptureStream.None;
                        return false;
                    }
                    return ParseChronicleRow(trimmed);

                case CaptureStream.OperationBlock:
                    return ParseOperationLine(trimmed, indented);

                case CaptureStream.FactionDossier:
                    if (!indented)
                    {
                        _stream = CaptureStream.None;
                        return false;
                    }
                    if (_snapshot.SelectedFactionDossierLines.Count < 32)
                        _snapshot.SelectedFactionDossierLines.Add(trimmed);
                    return true;

                case CaptureStream.StandingReceipts:
                    if (!indented)
                    {
                        _stream = CaptureStream.None;
                        return false;
                    }
                    var rm = RxStandingReceipt.Match(trimmed);
                    if (!rm.Success)
                    {
                        _stream = CaptureStream.None;
                        return false;
                    }
                    int delta = int.TryParse(rm.Groups["delta"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) ? d : 0;
                    _snapshot.SelectedFactionReceipts.Add(new StandingCauseReceipt
                    {
                        Delta = delta,
                        Reason = rm.Groups["reason"].Value.Trim(),
                        Cause = rm.Groups["cause"].Value.Trim(),
                        Voided = rm.Groups["void"].Success
                    });
                    return true;
            }

            return false;
        }

        private WorldFactionEntry GetOrCreateFaction(string name)
        {
            for (int i = 0; i < _snapshot.Factions.Count; i++)
            {
                if (string.Equals(_snapshot.Factions[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return _snapshot.Factions[i];
            }
            var created = new WorldFactionEntry { Name = name };
            _snapshot.Factions.Add(created);
            return created;
        }

        private bool ParseFactionListRow(string trimmed)
        {
            var m = RxFactionListRow.Match(trimmed);
            if (!m.Success) return false;
            string name = m.Groups["name"].Value.Trim();
            int members = int.TryParse(m.Groups["count"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int c) ? c : 0;
            bool isHidden = trimmed.IndexOf("[HIDDEN]", StringComparison.Ordinal) >= 0;
            string role = m.Groups["role"].Success ? m.Groups["role"].Value.Trim() : string.Empty;

            var entry = GetOrCreateFaction(name);
            entry.KnownMembers = members;
            entry.IsHiddenStaff = isHidden;
            entry.IsMember = !string.IsNullOrEmpty(role);
            entry.MemberTitle = string.Equals(role, "a member", StringComparison.OrdinalIgnoreCase) ? "Member" : role;
            return true;
        }

        private bool ParseClockRow(string trimmed)
        {
            var m = RxClockRow.Match(trimmed);
            if (!m.Success) return false;
            int filled = int.TryParse(m.Groups["filled"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int f) ? f : 0;
            int segs = int.TryParse(m.Groups["segs"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) ? s : 1;
            _snapshot.Clocks.Add(new WorldClockEntry
            {
                Title = m.Groups["title"].Value.Trim(),
                Filled = filled,
                Segments = Math.Max(1, segs),
                Faction = m.Groups["faction"].Value.Trim(),
                Completed = segs > 0 && filled >= segs
            });
            return true;
        }

        private bool ParseTerritoryRow(string trimmed)
        {
            var m = RxTerritoryRow.Match(trimmed);
            if (!m.Success) return false;
            string regionName = m.Groups["region"].Value.Trim();
            string rest = m.Groups["rest"].Value.Trim();
            string footprint = string.Empty;

            var mapMatch = RxTerritoryMap.Match(rest);
            if (mapMatch.Success)
            {
                footprint = mapMatch.Groups["map"].Value.Trim();
                rest = rest.Substring(0, mapMatch.Index).Trim();
            }

            var region = new TerritoryRegionEntry
            {
                Name = regionName,
                MapFootprint = footprint,
                IsUnclaimed = string.Equals(rest, "unclaimed", StringComparison.OrdinalIgnoreCase)
            };

            if (!region.IsUnclaimed)
            {
                string[] parts = rest.Split(';');
                for (int i = 0; i < parts.Length; i++)
                {
                    string p = parts[i].Trim();
                    if (string.IsNullOrEmpty(p)) continue;
                    var hm = RxTerritoryHold.Match(p);
                    if (hm.Success)
                    {
                        var hold = new TerritoryHoldingEntry
                        {
                            Holder = hm.Groups["holder"].Value.Trim(),
                            Kind = hm.Groups["kind"].Value.Trim(),
                            SinceDate = hm.Groups["since"].Value.Trim()
                        };
                        if (hm.Groups["contest"].Success)
                        {
                            string[] challengers = hm.Groups["contest"].Value.Split(',');
                            for (int c = 0; c < challengers.Length; c++)
                            {
                                string ch = challengers[c].Trim();
                                if (!string.IsNullOrEmpty(ch)) hold.ContestedBy.Add(ch);
                            }
                        }
                        region.Holdings.Add(hold);
                    }
                    else
                    {
                        region.Holdings.Add(new TerritoryHoldingEntry { Holder = p });
                    }
                }
            }

            _snapshot.Territories.Add(region);
            return true;
        }

        private bool ParseChronicleRow(string trimmed)
        {
            if (trimmed.StartsWith("(nothing you may see", StringComparison.OrdinalIgnoreCase))
            {
                _snapshot.ChronicleNotice = trimmed;
                return true;
            }

            bool retconned = false;
            string body = trimmed;
            if (body.EndsWith("(retconned)", StringComparison.OrdinalIgnoreCase))
            {
                retconned = true;
                body = body.Substring(0, body.Length - "(retconned)".Length).Trim();
            }

            var ev = new ChronicleEventEntry { Retconned = retconned };
            var em = RxChronicleEntities.Match(body);
            if (em.Success)
            {
                string[] ents = em.Groups["ents"].Value.Split(',');
                for (int i = 0; i < ents.Length; i++)
                {
                    string ent = ents[i].Trim();
                    if (!string.IsNullOrEmpty(ent)) ev.Entities.Add(ent);
                }
                body = body.Substring(0, em.Index).Trim();
            }

            ev.Summary = body;
            if (!string.IsNullOrEmpty(ev.Summary))
            {
                _snapshot.Chronicle.Add(ev);
                return true;
            }
            return false;
        }

        private void ResetOperation()
        {
            _snapshot.Operation.HasData = false;
            _snapshot.Operation.IsActive = false;
            _snapshot.Operation.OperationId = string.Empty;
            _snapshot.Operation.Headline = string.Empty;
            _snapshot.Operation.Stake = string.Empty;
            _snapshot.Operation.WindowLine = string.Empty;
            _snapshot.Operation.DecisionRule = string.Empty;
            _snapshot.Operation.TankFarmCurrentT = -1;
            _snapshot.Operation.TankFarmThresholdT = -1;
            _snapshot.Operation.TankFarmGood = "propellant";
            _snapshot.Operation.HolderLine = string.Empty;
            _snapshot.Operation.Clocks.Clear();
            _snapshot.Operation.OpenWork.Clear();
            _snapshot.Operation.PastOperations.Clear();
        }

        private bool ParseOperationLine(string trimmed, bool indented)
        {
            if (string.Equals(trimmed, "Clocks:", StringComparison.Ordinal))
            {
                _opInWorkSection = false;
                _opInPastSection = false;
                return true;
            }
            if (string.Equals(trimmed, "Work for it:", StringComparison.Ordinal))
            {
                _opInWorkSection = true;
                _opInPastSection = false;
                return true;
            }
            if (string.Equals(trimmed, "Past operations:", StringComparison.Ordinal))
            {
                _opInPastSection = true;
                _opInWorkSection = false;
                return true;
            }
            if (trimmed.StartsWith("Isidis now:", StringComparison.Ordinal))
            {
                _snapshot.Operation.HolderLine = trimmed.Substring("Isidis now:".Length).Trim();
                _opInWorkSection = false;
                _opInPastSection = false;
                return true;
            }
            if (!indented)
            {
                _stream = CaptureStream.None;
                return false;
            }

            if (trimmed.StartsWith("The stake:", StringComparison.Ordinal))
            {
                _snapshot.Operation.Stake = trimmed.Substring("The stake:".Length).Trim();
                return true;
            }
            if (trimmed.StartsWith("Declared ", StringComparison.Ordinal) ||
                trimmed.StartsWith("Notice runs:", StringComparison.Ordinal) ||
                trimmed.StartsWith("The window is open:", StringComparison.Ordinal) ||
                trimmed.StartsWith("Decided:", StringComparison.Ordinal))
            {
                _snapshot.Operation.WindowLine = trimmed;
                return true;
            }
            if (trimmed.StartsWith("How it is decided:", StringComparison.Ordinal))
            {
                _snapshot.Operation.DecisionRule = trimmed.Substring("How it is decided:".Length).Trim();
                var dm = RxOpDecision.Match(trimmed);
                if (dm.Success)
                {
                    if (int.TryParse(dm.Groups["thresh"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int th))
                        _snapshot.Operation.TankFarmThresholdT = th;
                    _snapshot.Operation.TankFarmGood = dm.Groups["good"].Value.Trim();
                    if (dm.Groups["cur"].Success && int.TryParse(dm.Groups["cur"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cur))
                        _snapshot.Operation.TankFarmCurrentT = cur;
                }
                return true;
            }

            if (_opInPastSection)
            {
                _snapshot.Operation.PastOperations.Add(trimmed);
                return true;
            }

            if (_opInWorkSection)
            {
                if (string.Equals(trimmed, "No job is posted for it now.", StringComparison.OrdinalIgnoreCase))
                    return true;
                var hm = RxOpHaul.Match(trimmed);
                if (hm.Success)
                {
                    _snapshot.Operation.OpenWork.Add(new OperationWorkOffer
                    {
                        Kind = "haul",
                        JobId = hm.Groups["id"].Value,
                        Summary = hm.Groups["body1"].Value.Trim(),
                        Pay = hm.Groups["pay"].Value.Trim(),
                        Venue = hm.Groups["venue"].Value.Trim()
                    });
                    return true;
                }
                var em = RxOpEscort.Match(trimmed);
                if (em.Success)
                {
                    _snapshot.Operation.OpenWork.Add(new OperationWorkOffer
                    {
                        Kind = "escort",
                        JobId = em.Groups["id"].Value,
                        Summary = em.Groups["body1"].Value.Trim(),
                        Pay = em.Groups["pay"].Value.Trim(),
                        Venue = em.Groups["venue"].Value.Trim()
                    });
                    return true;
                }
                var bm = RxOpBid.Match(trimmed);
                if (bm.Success)
                {
                    _snapshot.Operation.OpenWork.Add(new OperationWorkOffer
                    {
                        Kind = "bid",
                        JobId = bm.Groups["id"].Value,
                        Summary = bm.Groups["body1"].Value.Trim(),
                        Pay = bm.Groups["pay"].Value.Trim(),
                        Venue = bm.Groups["venue"].Value.Trim()
                    });
                    return true;
                }
                return true;
            }

            var cm = RxOpClock.Match(trimmed);
            if (cm.Success)
            {
                int filled = int.TryParse(cm.Groups["filled"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fl) ? fl : 0;
                int segs = int.TryParse(cm.Groups["segs"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sg) ? sg : 1;
                _snapshot.Operation.Clocks.Add(new WorldClockEntry
                {
                    Title = cm.Groups["title"].Value.Trim(),
                    Faction = cm.Groups["side"].Value.Trim(),
                    Filled = filled,
                    Segments = Math.Max(1, segs),
                    Completed = cm.Groups["done"].Success || (segs > 0 && filled >= segs)
                });
                return true;
            }

            return true;
        }
    }
}
