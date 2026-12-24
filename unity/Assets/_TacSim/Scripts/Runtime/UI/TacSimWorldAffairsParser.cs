using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    public sealed class WorldClockEntry
    {
        public string Title = string.Empty;
        public int Filled;
        public int Segments;
        public string Faction = string.Empty;
        public bool Completed;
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

    public sealed class WorldAffairsSnapshot
    {
        public readonly OperationSnapshot Operation = new OperationSnapshot();
    }

    /// <summary>
    /// Wave O: Pure, headless-testable state collector and parser for the Isidis operation (`+operation`), until it is a
    /// section of a feed (doc 53c unit CL.60). The colors of a standing are here too. The factions and the regions are rows
    /// of `port.network`, and the clocks and the chronicle are only read.
    /// </summary>
    public sealed class TacSimWorldAffairsState
    {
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

        private readonly WorldAffairsSnapshot _snapshot = new WorldAffairsSnapshot();
        /// <summary>A reply to `+operation` has begun, and its lines go on.</summary>
        private bool _inOperation;
        private bool _opInPastSection;
        private bool _opInWorkSection;

        public WorldAffairsSnapshot Snapshot => _snapshot;

        public void Reset()
        {
            ResetOperation();
            _inOperation = false;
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

            // --- Isidis Operation headers ---
            var opActive = RxOpActive.Match(trimmed);
            if (opActive.Success || trimmed.StartsWith("No operation is declared at Isidis.", StringComparison.Ordinal))
            {
                ResetOperation();
                _snapshot.Operation.HasData = true;
                _snapshot.Operation.IsActive = opActive.Success;
                _snapshot.Operation.OperationId = opActive.Success ? opActive.Groups["id"].Value : string.Empty;
                _snapshot.Operation.Headline = trimmed;
                _inOperation = true;
                _opInPastSection = false;
                _opInWorkSection = false;
                return true;
            }

            return _inOperation && ParseOperationLine(trimmed, indented);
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
                _inOperation = false;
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
