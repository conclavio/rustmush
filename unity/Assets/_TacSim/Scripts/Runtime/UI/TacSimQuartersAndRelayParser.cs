using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    public sealed class HomeTenancyEntry
    {
        public string TenancyId = string.Empty;
        public string PropertyName = string.Empty;
        public string PropertyId = string.Empty;
        public string Status = string.Empty;
        public readonly List<string> Tenants = new List<string>();
        public readonly List<string> Guests = new List<string>();
        public string PendingNotice = string.Empty;
        public bool IsGuestOnly;
    }

    public sealed class QuartersAndRelaySnapshot
    {
        public readonly List<HomeTenancyEntry> Tenancies = new List<HomeTenancyEntry>();
        public string HomeNotice = string.Empty;
    }

    /// <summary>
    /// What `+home` prints, until the homes move onto their feed (doc 53c unit CL.56), and the commands of a home and its
    /// guests. The billets and the relay board beside them are sections of the feeds.
    /// </summary>
    public sealed class TacSimQuartersAndRelayState
    {
        private enum StreamMode
        {
            None = 0,
            TenancyBody = 1
        }

        private static readonly Regex RxTenancyHead = new Regex(
            @"^Tenancy\s+#(?<tid>\d+)\s+[—-]\s+(?<pname>.+?)\s+\(property\s+#(?<pid>\d+)\)\s+·\s+(?<status>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxGuestLine = new Regex(
            @"^(?<pname>.+?):\s+you\s+are\s+a\s+guest\s+here\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxSafeActor = new Regex(
            @"^[#A-Za-z0-9][A-Za-z0-9 .,'_-]{0,47}$",
            RegexOptions.Compiled);

        private readonly QuartersAndRelaySnapshot _snapshot = new QuartersAndRelaySnapshot();
        private StreamMode _stream = StreamMode.None;
        private HomeTenancyEntry _currentTenancy;
        private bool _expectingFreshHome;

        public QuartersAndRelaySnapshot Snapshot => _snapshot;

        public void Reset()
        {
            _snapshot.Tenancies.Clear();
            _snapshot.HomeNotice = string.Empty;
            _stream = StreamMode.None;
            _currentTenancy = null;
            _expectingFreshHome = false;
        }

        public void PrepareFreshHomeQuery()
        {
            _expectingFreshHome = true;
            _snapshot.Tenancies.Clear();
            _snapshot.HomeNotice = string.Empty;
            _currentTenancy = null;
        }

        public static string BuildGuestAddCommand(string rawPlayer, string tenancyId = null)
        {
            string who = (rawPlayer ?? string.Empty).Trim();
            if (!RxSafeActor.IsMatch(who)) return string.Empty;
            string tid = TacSimSquadAndLogCommands.StripNumericId(tenancyId);
            return string.IsNullOrEmpty(tid) ? $"+guest add {who}" : $"+guest add {who} home=#{tid}";
        }

        public static string BuildGuestRemoveCommand(string rawPlayer, string tenancyId = null)
        {
            string who = (rawPlayer ?? string.Empty).Trim();
            if (!RxSafeActor.IsMatch(who)) return string.Empty;
            string tid = TacSimSquadAndLogCommands.StripNumericId(tenancyId);
            return string.IsNullOrEmpty(tid) ? $"+guest remove {who}" : $"+guest remove {who} home=#{tid}";
        }

        public static string BuildHomeLeaveCommand(string tenancyId = null)
        {
            string tid = TacSimSquadAndLogCommands.StripNumericId(tenancyId);
            return string.IsNullOrEmpty(tid) ? "+home/leave" : $"+home/leave #{tid}";
        }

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

            // --- Home / Quarters ---
            if (string.Equals(trimmed, "You have no home and no standing invitation.", StringComparison.Ordinal))
            {
                _snapshot.Tenancies.Clear();
                _snapshot.HomeNotice = trimmed;
                _stream = StreamMode.None;
                _currentTenancy = null;
                _expectingFreshHome = false;
                return true;
            }

            if (!indented)
            {
                var tm = RxTenancyHead.Match(trimmed);
                if (tm.Success)
                {
                    if (_expectingFreshHome)
                    {
                        _snapshot.Tenancies.Clear();
                        _snapshot.HomeNotice = string.Empty;
                        _expectingFreshHome = false;
                    }
                    string tid = tm.Groups["tid"].Value;
                    _currentTenancy = FindOrAddTenancy(tid);
                    _currentTenancy.PropertyName = tm.Groups["pname"].Value.Trim();
                    _currentTenancy.PropertyId = tm.Groups["pid"].Value;
                    _currentTenancy.Status = tm.Groups["status"].Value.Trim();
                    _currentTenancy.Tenants.Clear();
                    _currentTenancy.Guests.Clear();
                    _currentTenancy.PendingNotice = string.Empty;
                    _currentTenancy.IsGuestOnly = false;
                    _stream = StreamMode.TenancyBody;
                    return true;
                }

                var gm = RxGuestLine.Match(trimmed);
                if (gm.Success)
                {
                    if (_expectingFreshHome)
                    {
                        _snapshot.Tenancies.Clear();
                        _snapshot.HomeNotice = string.Empty;
                        _expectingFreshHome = false;
                    }
                    string pname = gm.Groups["pname"].Value.Trim();
                    bool exists = false;
                    for (int i = 0; i < _snapshot.Tenancies.Count; i++)
                    {
                        if (_snapshot.Tenancies[i].IsGuestOnly &&
                            string.Equals(_snapshot.Tenancies[i].PropertyName, pname, StringComparison.OrdinalIgnoreCase))
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (!exists)
                    {
                        _snapshot.Tenancies.Add(new HomeTenancyEntry
                        {
                            PropertyName = pname,
                            Status = "guest",
                            IsGuestOnly = true
                        });
                    }
                    _stream = StreamMode.None;
                    return true;
                }
            }

            // --- Stream body continuations ---
            switch (_stream)
            {
                case StreamMode.TenancyBody:
                    if (!indented || _currentTenancy == null)
                    {
                        _stream = StreamMode.None;
                        _currentTenancy = null;
                        return false;
                    }
                    if (trimmed.StartsWith("tenants:", StringComparison.OrdinalIgnoreCase))
                    {
                        ParseCsvInto(trimmed.Substring("tenants:".Length), _currentTenancy.Tenants);
                        return true;
                    }
                    if (trimmed.StartsWith("guests:", StringComparison.OrdinalIgnoreCase))
                    {
                        ParseCsvInto(trimmed.Substring("guests:".Length), _currentTenancy.Guests);
                        return true;
                    }
                    if (trimmed.StartsWith("waiting for you:", StringComparison.OrdinalIgnoreCase))
                    {
                        _currentTenancy.PendingNotice = trimmed.Substring("waiting for you:".Length).Trim();
                        return true;
                    }
                    // Review B-185: Server `+home` emits indented `funding:`, `inspection:`, `defaults:`, `notice:` lines.
                    if (trimmed.StartsWith("funding:", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith("inspection:", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith("defaults:", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith("notice:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(_currentTenancy.PendingNotice))
                            _currentTenancy.PendingNotice = trimmed;
                        return true;
                    }
                    return false;
            }

            return false;
        }

        private HomeTenancyEntry FindOrAddTenancy(string tenancyId)
        {
            for (int i = 0; i < _snapshot.Tenancies.Count; i++)
            {
                if (!_snapshot.Tenancies[i].IsGuestOnly &&
                    string.Equals(_snapshot.Tenancies[i].TenancyId, tenancyId, StringComparison.Ordinal))
                    return _snapshot.Tenancies[i];
            }
            var created = new HomeTenancyEntry { TenancyId = tenancyId };
            _snapshot.Tenancies.Add(created);
            return created;
        }

        private static void ParseCsvInto(string csv, List<string> target)
        {
            target.Clear();
            string[] parts = csv.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (!string.IsNullOrEmpty(p)) target.Add(p);
            }
        }
    }
}
