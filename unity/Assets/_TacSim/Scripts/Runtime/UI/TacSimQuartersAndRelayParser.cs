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

    public sealed class ControlBilletEntry
    {
        public string UnitName = string.Empty;
        public string StationId = string.Empty;
        public string Role = string.Empty;
        public bool IsFocused;
        public bool IsProxySeat;
        public string ProxyNpcName = string.Empty;
    }

    public sealed class RelayLinkEntry
    {
        public string PairState = string.Empty;
        public string UserClass = string.Empty;
        public string ServiceState = string.Empty; // Served | Throttled | Suspended
        public string ScheduleDetail = string.Empty;
    }

    public sealed class RelayReceiptEntry
    {
        public string Pair = string.Empty;
        public string Kind = string.Empty;
        public string TrafficClass = string.Empty;
        public string Timing = string.Empty;
        public string Units = string.Empty;
    }

    public sealed class QuartersAndRelaySnapshot
    {
        public readonly List<HomeTenancyEntry> Tenancies = new List<HomeTenancyEntry>();
        public string HomeNotice = string.Empty;

        public readonly List<ControlBilletEntry> Billets = new List<ControlBilletEntry>();
        public string BilletsNotice = string.Empty;

        public string RelayBoardHeader = string.Empty;
        public string RelayTariffLine = string.Empty;
        public string RelayNotice = string.Empty;
        public readonly List<RelayLinkEntry> RelayLinks = new List<RelayLinkEntry>();
        public readonly List<RelayReceiptEntry> RelayReceipts = new List<RelayReceiptEntry>();
    }

    /// <summary>
    /// Wave Q: Pure, headless-testable state collector and command builder for:
    /// - Quarters &amp; Guest Access (`+home`, `+guest add/remove`, `+home/leave`)
    /// - Control Billets &amp; Foreground Focus (`+stations`, `+focus`, `+focus/release`, `+seat/leave`)
    /// - Corridor Relay &amp; Light-Speed Tariff Board (`+relay`, `+relay/receipts`, `+relay/outbox`)
    /// </summary>
    public sealed class TacSimQuartersAndRelayState
    {
        private enum StreamMode
        {
            None = 0,
            TenancyBody = 1,
            BilletsList = 2,
            RelayBoard = 3
        }

        private static readonly Regex RxTenancyHead = new Regex(
            @"^Tenancy\s+#(?<tid>\d+)\s+[—-]\s+(?<pname>.+?)\s+\(property\s+#(?<pid>\d+)\)\s+·\s+(?<status>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxGuestLine = new Regex(
            @"^(?<pname>.+?):\s+you\s+are\s+a\s+guest\s+here\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxBilletRow = new Regex(
            @"^(?<unit>.+?)\s+[—-]\s+`(?<station>[^`]+)`\s+\((?<role>[^)]+)\)(?<foc>\s+\[FOCUSED\])?$",
            RegexOptions.Compiled);

        private static readonly Regex RxProxyRole = new Regex(
            @"^seat:\s+you\s+are\s+directing\s+(?<npc>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxRelayLink = new Regex(
            @"^(?<pstate>[^;]+);\s+your\s+class\s+(?<cls>[^;]+);\s+service\s+(?<svc>[A-Za-z]+);\s+(?<sched>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxRelayReceipt = new Regex(
            @"^(?<pair>\S+)\s+(?<kind>\S+)\s+(?<cls>[^:]+):\s+(?<timing>.+?);\s+(?<units>\d+)\s+units\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxSafeActor = new Regex(
            @"^[#A-Za-z0-9][A-Za-z0-9 .,'_-]{0,47}$",
            RegexOptions.Compiled);

        private static readonly Regex RxSafeUnit = new Regex(
            @"^[#A-Za-z0-9][A-Za-z0-9 .,'_-]{0,47}$",
            RegexOptions.Compiled);

        private static readonly Regex RxSafeStation = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9._-]{0,31}$",
            RegexOptions.Compiled);

        private readonly QuartersAndRelaySnapshot _snapshot = new QuartersAndRelaySnapshot();
        private StreamMode _stream = StreamMode.None;
        private HomeTenancyEntry _currentTenancy;
        private bool _expectingFreshHome;
        private bool _expectingFreshReceipts;

        public QuartersAndRelaySnapshot Snapshot => _snapshot;

        public void Reset()
        {
            _snapshot.Tenancies.Clear();
            _snapshot.HomeNotice = string.Empty;
            _snapshot.Billets.Clear();
            _snapshot.BilletsNotice = string.Empty;
            _snapshot.RelayBoardHeader = string.Empty;
            _snapshot.RelayTariffLine = string.Empty;
            _snapshot.RelayNotice = string.Empty;
            _snapshot.RelayLinks.Clear();
            _snapshot.RelayReceipts.Clear();
            _stream = StreamMode.None;
            _currentTenancy = null;
            _expectingFreshHome = false;
            _expectingFreshReceipts = false;
        }

        public void PrepareFreshHomeQuery()
        {
            _expectingFreshHome = true;
            _snapshot.Tenancies.Clear();
            _snapshot.HomeNotice = string.Empty;
            _currentTenancy = null;
        }

        public void PrepareFreshRelayReceiptsQuery()
        {
            _expectingFreshReceipts = true;
            _snapshot.RelayReceipts.Clear();
        }

        public static string BuildGuestAddCommand(string rawPlayer, string tenancyId = null)
        {
            string who = (rawPlayer ?? string.Empty).Trim();
            if (!RxSafeActor.IsMatch(who)) return string.Empty;
            string tid = TacSimSquadAndLogState.StripNumericId(tenancyId);
            return string.IsNullOrEmpty(tid) ? $"+guest add {who}" : $"+guest add {who} home=#{tid}";
        }

        public static string BuildGuestRemoveCommand(string rawPlayer, string tenancyId = null)
        {
            string who = (rawPlayer ?? string.Empty).Trim();
            if (!RxSafeActor.IsMatch(who)) return string.Empty;
            string tid = TacSimSquadAndLogState.StripNumericId(tenancyId);
            return string.IsNullOrEmpty(tid) ? $"+guest remove {who}" : $"+guest remove {who} home=#{tid}";
        }

        public static string BuildHomeLeaveCommand(string tenancyId = null)
        {
            string tid = TacSimSquadAndLogState.StripNumericId(tenancyId);
            return string.IsNullOrEmpty(tid) ? "+home/leave" : $"+home/leave #{tid}";
        }

        public static string BuildFocusCommand(string unitName, string stationId)
        {
            string unit = (unitName ?? string.Empty).Trim();
            string st = (stationId ?? string.Empty).Trim();
            if (!RxSafeUnit.IsMatch(unit) || !RxSafeStation.IsMatch(st)) return string.Empty;
            return $"+focus {unit}/{st}";
        }

        public static string BuildReleaseFocusCommand(bool isProxySeat)
        {
            return isProxySeat ? "+seat/leave" : "+focus/release";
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

            // --- Control Billets (+stations) ---
            if (string.Equals(trimmed, "You hold no billets.", StringComparison.Ordinal))
            {
                _snapshot.Billets.Clear();
                _snapshot.BilletsNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }
            if (string.Equals(trimmed, "Your billets:", StringComparison.Ordinal))
            {
                _snapshot.Billets.Clear();
                _snapshot.BilletsNotice = string.Empty;
                _stream = StreamMode.BilletsList;
                return true;
            }

            // --- Relay Board & Receipts (+relay, +relay/receipts) ---
            if (string.Equals(trimmed, "Relay service unavailable.", StringComparison.Ordinal) ||
                string.Equals(trimmed, "No public relay service.", StringComparison.Ordinal))
            {
                _snapshot.RelayLinks.Clear();
                _snapshot.RelayNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }
            if (trimmed.StartsWith("Relay board v", StringComparison.Ordinal))
            {
                _snapshot.RelayBoardHeader = trimmed;
                _snapshot.RelayTariffLine = string.Empty;
                _snapshot.RelayNotice = string.Empty;
                _snapshot.RelayLinks.Clear();
                _stream = StreamMode.RelayBoard;
                return true;
            }
            if (trimmed.StartsWith("Retail tariff v", StringComparison.Ordinal) ||
                trimmed.StartsWith("No paid service composed", StringComparison.Ordinal) ||
                trimmed.StartsWith("Exchange charter capitalization pending", StringComparison.OrdinalIgnoreCase))
            {
                int cut = trimmed.IndexOf("+relay/outbox", StringComparison.OrdinalIgnoreCase);
                _snapshot.RelayTariffLine = cut > 0 ? trimmed.Substring(0, cut).Trim() : trimmed;
                return true;
            }
            var rl = RxRelayLink.Match(trimmed);
            if (rl.Success)
            {
                _snapshot.RelayLinks.Add(new RelayLinkEntry
                {
                    PairState = rl.Groups["pstate"].Value.Trim(),
                    UserClass = rl.Groups["cls"].Value.Trim(),
                    ServiceState = rl.Groups["svc"].Value.Trim(),
                    ScheduleDetail = rl.Groups["sched"].Value.Trim()
                });
                return true;
            }
            var rr = RxRelayReceipt.Match(trimmed);
            if (rr.Success)
            {
                if (_expectingFreshReceipts)
                {
                    _snapshot.RelayReceipts.Clear();
                    _expectingFreshReceipts = false;
                }
                _snapshot.RelayReceipts.Add(new RelayReceiptEntry
                {
                    Pair = rr.Groups["pair"].Value.Trim(),
                    Kind = rr.Groups["kind"].Value.Trim(),
                    TrafficClass = rr.Groups["cls"].Value.Trim(),
                    Timing = rr.Groups["timing"].Value.Trim(),
                    Units = rr.Groups["units"].Value.Trim()
                });
                return true;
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

                case StreamMode.BilletsList:
                    if (!indented)
                    {
                        _stream = StreamMode.None;
                        return false;
                    }
                    var bm = RxBilletRow.Match(trimmed);
                    if (!bm.Success) return false;
                    string role = bm.Groups["role"].Value.Trim();
                    var pm = RxProxyRole.Match(role);
                    _snapshot.Billets.Add(new ControlBilletEntry
                    {
                        UnitName = bm.Groups["unit"].Value.Trim(),
                        StationId = bm.Groups["station"].Value.Trim(),
                        Role = role,
                        IsFocused = bm.Groups["foc"].Success,
                        IsProxySeat = pm.Success,
                        ProxyNpcName = pm.Success ? pm.Groups["npc"].Value.Trim() : string.Empty
                    });
                    return true;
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
