using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    public sealed class RelayFabricationReceipt
    {
        public string WorkOrderHex = string.Empty;
        public string ConsumedLot = string.Empty;
        public bool Collected;
    }

    public sealed class MusterSlotEntry
    {
        public string UnitName = string.Empty;
        public string Station = string.Empty;
        public string FillLabel = string.Empty;
        public bool IsVacant;
    }

    public sealed class RelayFoundryAndMusterSnapshot
    {
        // Lunar Relay Foundry (+relaypair)
        public bool HasFoundryData;
        public string FacilityId = string.Empty;
        public string PlaceId = string.Empty;
        public string OwnerOrg = string.Empty;
        public string VaultId = string.Empty;
        public bool OriginalStockIssued;
        public int BlanksReceived;
        public int BlanksIssued;
        public int InstallableLimit;
        public int ReceiptsCount;
        public string FoundryNotice = string.Empty;
        public readonly List<RelayFabricationReceipt> Receipts = new List<RelayFabricationReceipt>();

        // Mobile Relay Fleet (+relayfleet — A Half Afloat)
        public bool HasFleetData;
        public int FleetProgress;
        public int FleetProgressMax = 8;
        public string FleetHullId = string.Empty;
        public int TreasuryPayments;
        public int TreasuryPaymentsMax = 6;
        public string PostmasterId = string.Empty;
        public bool PostmasterConsent;
        public bool RefitDone;
        public bool Launched;
        public bool Mounted;
        public string FleetNotice = string.Empty;

        // Operation Muster (+muster / +muster/lock)
        public bool HasMusterData;
        public string MusterOperationId = string.Empty;
        public bool RosterLocked;
        public int Vacancies;
        public string MusterNotice = string.Empty;
        public readonly List<MusterSlotEntry> MusterSlots = new List<MusterSlotEntry>();
    }

    /// <summary>
    /// Wave U pure parser, line folder, and safe command builder for:
    /// - Lunar Relay Foundry (+relaypair, /stock, /claim, /receive, /collect, /load, /unload, /install, /discover)
    /// - Mobile Relay Fleet (+relayfleet, /fund, /consent yes, /refit, /remove)
    /// - Operation Muster &amp; Roster Lock (+muster &lt;op&gt;, +muster/lock &lt;op&gt;)
    /// </summary>
    public sealed class TacSimRelayFoundryAndMusterState
    {
        private enum StreamMode
        {
            None = 0,
            MusterList = 1
        }

        private static readonly Regex FoundryHeaderRx = new Regex(
            @"^Lunar relay foundry\s+#(\d+)\s+at\s+#(\d+);\s*org:([^;]+);\s*vault\s+(\S+)\.",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex FoundryQuotaRx = new Regex(
            @"^Original blank stock issued:\s*(true|false);\s*blanks received:\s*(\d+);\s*blanks issued:\s*(\d+)\s*/\s*(\d+);\s*fabrication receipts:\s*(\d+)\s*/\s*(\d+)\.",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex FoundryReceiptRx = new Regex(
            @"^Work order\s+([0-9a-fA-F]{16}),\s*consumed lot\s+([^,]+),\s*collected:\s*(true|false)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RelayCargoRx = new Regex(
            @"^Relay cargo\s+#(\d+)\s+(loaded|unloaded)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex FleetStatusRx = new Regex(
            @"^A Half Afloat:\s*(\d+)/(\d+);\s*hull\s+#(\d+);\s*(\d+)\s+of\s+(\d+)\s+treasury payments;\s*Postmaster\s+#(\d+)\s+consent\s+(true|false);\s*refit\s+(true|false);\s*launched\s+(true|false);\s*mounted\s+(true|false)\.",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex MusterHeaderRx = new Regex(
            @"^Muster for operation\s+([A-Za-z0-9#_-]+)(\s+\(roster locked\))?:$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex MusterSlotRx = new Regex(
            @"^(.+?)\s+`([^`]+)`\s+[—-]+\s+(.+)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex MusterVacanciesRx = new Regex(
            @"^(\d+)\s+vacancy\(ies\)\s+[—-]+\s+the operation stands\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex Hex16Rx = new Regex(@"([0-9a-fA-F]{16})", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex DigitsRx = new Regex(@"(\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public RelayFoundryAndMusterSnapshot Snapshot { get; } = new RelayFoundryAndMusterSnapshot();
        private StreamMode _stream = StreamMode.None;

        public void Reset()
        {
            Snapshot.HasFoundryData = false;
            Snapshot.FacilityId = string.Empty;
            Snapshot.PlaceId = string.Empty;
            Snapshot.OwnerOrg = string.Empty;
            Snapshot.VaultId = string.Empty;
            Snapshot.OriginalStockIssued = false;
            Snapshot.BlanksReceived = 0;
            Snapshot.BlanksIssued = 0;
            Snapshot.InstallableLimit = 0;
            Snapshot.ReceiptsCount = 0;
            Snapshot.FoundryNotice = string.Empty;
            Snapshot.Receipts.Clear();

            Snapshot.HasFleetData = false;
            Snapshot.FleetProgress = 0;
            Snapshot.FleetHullId = string.Empty;
            Snapshot.TreasuryPayments = 0;
            Snapshot.PostmasterId = string.Empty;
            Snapshot.PostmasterConsent = false;
            Snapshot.RefitDone = false;
            Snapshot.Launched = false;
            Snapshot.Mounted = false;
            Snapshot.FleetNotice = string.Empty;

            Snapshot.HasMusterData = false;
            Snapshot.MusterOperationId = string.Empty;
            Snapshot.RosterLocked = false;
            Snapshot.Vacancies = 0;
            Snapshot.MusterNotice = string.Empty;
            Snapshot.MusterSlots.Clear();

            _stream = StreamMode.None;
        }

        /// <summary>Bare `+relaypair` reads the foundry's stock. `+relaypair/stock` issues it, once (53a B-028).</summary>
        public const string RelayStockReadCommand = "+relaypair";

        public static string BuildRelayPairStockCommand() => "+relaypair/stock";

        public static string BuildRelayPairCollectCommand(string workOrderHex)
        {
            string hex = NormalizeWorkOrderHex(workOrderHex);
            return hex != null ? "+relaypair/collect wo#" + hex : null;
        }

        public static string BuildRelayPairCargoCommand(bool load, string halfId)
        {
            string id = NormalizeNumericId(halfId);
            if (id == null) return null;
            return (load ? "+relaypair/load #" : "+relaypair/unload #") + id;
        }

        public static string BuildRelayPairDiscoverCommand(string halfId)
        {
            string id = NormalizeNumericId(halfId);
            return id != null ? "+relaypair/discover #" + id : null;
        }

        public static string BuildRelayFleetFundCommand() => "+relayfleet/fund";
        public static string BuildRelayFleetConsentCommand() => "+relayfleet/consent yes";
        public static string BuildRelayFleetRemoveCommand() => "+relayfleet/remove";

        public static string BuildRelayFleetRefitCommand(string workOrderHex)
        {
            string hex = NormalizeWorkOrderHex(workOrderHex);
            return hex != null ? "+relayfleet/refit wo#" + hex : null;
        }

        public static string BuildMusterCommand(string opId, bool lockRoster = false)
        {
            string op = TacSimTravelSeatsOrdersState.NormalizeOperationId(opId);
            if (op == null) return null;
            return (lockRoster ? "+muster/lock " : "+muster ") + op;
        }

        public static string NormalizeWorkOrderHex(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            Match m = Hex16Rx.Match(raw.Trim());
            return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
        }

        private static string NormalizeNumericId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            Match m = DigitsRx.Match(raw.Trim());
            return m.Success ? m.Groups[1].Value : null;
        }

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

            // ---- Lunar Relay Foundry (+relaypair) ----
            Match fh = FoundryHeaderRx.Match(trimmed);
            if (fh.Success)
            {
                Snapshot.HasFoundryData = true;
                Snapshot.FacilityId = fh.Groups[1].Value;
                Snapshot.PlaceId = fh.Groups[2].Value;
                Snapshot.OwnerOrg = fh.Groups[3].Value.Trim();
                Snapshot.VaultId = fh.Groups[4].Value.Trim();
                Snapshot.Receipts.Clear();
                Snapshot.FoundryNotice = string.Empty;
                _stream = StreamMode.None;
                return true;
            }

            Match fq = FoundryQuotaRx.Match(trimmed);
            if (fq.Success)
            {
                Snapshot.HasFoundryData = true;
                Snapshot.OriginalStockIssued = string.Equals(fq.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
                Snapshot.BlanksReceived = ParseInt(fq.Groups[2].Value);
                Snapshot.BlanksIssued = ParseInt(fq.Groups[3].Value);
                Snapshot.InstallableLimit = ParseInt(fq.Groups[4].Value);
                Snapshot.ReceiptsCount = ParseInt(fq.Groups[5].Value);
                return true;
            }

            Match fr = FoundryReceiptRx.Match(trimmed);
            if (fr.Success)
            {
                Snapshot.HasFoundryData = true;
                string hex = fr.Groups[1].Value.ToLowerInvariant();
                var entry = new RelayFabricationReceipt
                {
                    WorkOrderHex = hex,
                    ConsumedLot = fr.Groups[2].Value.Trim(),
                    Collected = string.Equals(fr.Groups[3].Value, "true", StringComparison.OrdinalIgnoreCase)
                };
                bool replaced = false;
                for (int i = 0; i < Snapshot.Receipts.Count; i++)
                {
                    if (Snapshot.Receipts[i].WorkOrderHex == hex)
                    {
                        Snapshot.Receipts[i] = entry;
                        replaced = true;
                        break;
                    }
                }
                if (!replaced) Snapshot.Receipts.Add(entry);
                return true;
            }

            if (RelayCargoRx.IsMatch(trimmed) ||
                trimmed == "The lunar relay foundry is unavailable" ||
                trimmed == "The lunar relay foundry needs repair" ||
                trimmed.StartsWith("The lunar relay foundry has not been commissioned yet", StringComparison.OrdinalIgnoreCase))
            {
                if (trimmed.StartsWith("The lunar relay foundry has not been commissioned yet", StringComparison.OrdinalIgnoreCase))
                {
                    Snapshot.HasFoundryData = false;
                    Snapshot.Receipts.Clear();
                }
                Snapshot.FoundryNotice = trimmed;
                return true;
            }

            // ---- Mobile Relay Fleet (+relayfleet) ----
            Match fl = FleetStatusRx.Match(trimmed);
            if (fl.Success)
            {
                Snapshot.HasFleetData = true;
                Snapshot.FleetProgress = ParseInt(fl.Groups[1].Value);
                Snapshot.FleetProgressMax = Math.Max(1, ParseInt(fl.Groups[2].Value));
                Snapshot.FleetHullId = fl.Groups[3].Value;
                Snapshot.TreasuryPayments = ParseInt(fl.Groups[4].Value);
                Snapshot.TreasuryPaymentsMax = Math.Max(1, ParseInt(fl.Groups[5].Value));
                Snapshot.PostmasterId = fl.Groups[6].Value;
                Snapshot.PostmasterConsent = string.Equals(fl.Groups[7].Value, "true", StringComparison.OrdinalIgnoreCase);
                Snapshot.RefitDone = string.Equals(fl.Groups[8].Value, "true", StringComparison.OrdinalIgnoreCase);
                Snapshot.Launched = string.Equals(fl.Groups[9].Value, "true", StringComparison.OrdinalIgnoreCase);
                Snapshot.Mounted = string.Equals(fl.Groups[10].Value, "true", StringComparison.OrdinalIgnoreCase);
                Snapshot.FleetNotice = string.Empty;
                _stream = StreamMode.None;
                return true;
            }

            if (trimmed == "Postmaster consent recorded." ||
                trimmed.StartsWith("Fleet refit complete;", StringComparison.Ordinal) ||
                trimmed.StartsWith("Fleet pair removed to the Lunar dock", StringComparison.Ordinal) ||
                trimmed.StartsWith("Fleet refit restored using", StringComparison.Ordinal) ||
                trimmed.StartsWith("Fleet program not present", StringComparison.OrdinalIgnoreCase))
            {
                if (trimmed.StartsWith("Fleet program not present", StringComparison.OrdinalIgnoreCase))
                    Snapshot.HasFleetData = false;
                Snapshot.FleetNotice = trimmed;
                return true;
            }

            // ---- Operation Muster (+muster) ----
            Match mh = MusterHeaderRx.Match(trimmed);
            if (mh.Success)
            {
                Snapshot.HasMusterData = true;
                Snapshot.MusterOperationId = mh.Groups[1].Value.Trim();
                Snapshot.RosterLocked = mh.Groups[2].Success;
                Snapshot.MusterSlots.Clear();
                Snapshot.Vacancies = 0;
                Snapshot.MusterNotice = string.Empty;
                _stream = StreamMode.MusterList;
                return true;
            }

            if (indented && _stream == StreamMode.MusterList)
            {
                if (trimmed == "(no committed units)")
                {
                    Snapshot.MusterNotice = "No committed units on this operation.";
                    return true;
                }
                Match ms = MusterSlotRx.Match(trimmed);
                if (ms.Success)
                {
                    string fill = ms.Groups[3].Value.Trim();
                    Snapshot.MusterSlots.Add(new MusterSlotEntry
                    {
                        UnitName = ms.Groups[1].Value.Trim(),
                        Station = ms.Groups[2].Value.Trim(),
                        FillLabel = fill,
                        IsVacant = string.Equals(fill, "VACANT", StringComparison.OrdinalIgnoreCase)
                    });
                    return true;
                }
            }

            Match mv = MusterVacanciesRx.Match(trimmed);
            if (mv.Success)
            {
                Snapshot.Vacancies = ParseInt(mv.Groups[1].Value);
                _stream = StreamMode.None;
                return true;
            }

            if (!indented) _stream = StreamMode.None;
            return false;
        }

        private static int ParseInt(string s) => int.TryParse(s, out int v) ? v : 0;
    }
}
