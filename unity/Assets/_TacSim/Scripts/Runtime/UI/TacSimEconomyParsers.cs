using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    public sealed class ParsedJobBoardCard
    {
        public string Kind = string.Empty;
        public string Subject = string.Empty;
        public string PayText = string.Empty;
        public string BondText = string.Empty;
        public string TermText = string.Empty;
        public string Poster = string.Empty;
        public string TakeCommand = string.Empty;
        public string PrimaryLabel = "Accept";
        public string PrimaryCommand = string.Empty;
    }

    public enum IndustryOrderPhase
    {
        NeedsBill = 0,
        Queued = 1,
        Running = 2,
        Ready = 3,
        Closed = 4
    }

    public sealed class ParsedIndustryOrderCard
    {
        public string OrderId = string.Empty;
        public bool IsYard;
        public string Recipe = string.Empty;
        public int Quantity = 1;
        public string StateText = string.Empty;
        public IndustryOrderPhase Phase = IndustryOrderPhase.Queued;
        public int ProgressDone;
        public int ProgressTotal;
        public string BuyCommand = string.Empty;
        public string CollectCommand = string.Empty;
        public string CancelCommand = string.Empty;
    }

    public sealed class ParsedDebtCard
    {
        public string Id = string.Empty;
        public string AmountText = string.Empty;
        public string Creditor = string.Empty;
        public bool IsDelinquent;
        public string PayCommand = string.Empty;
    }

    public sealed class ParsedSailingOrderCard
    {
        public int OrderId;
        public string Summary = string.Empty;
        public string Status = string.Empty;
        public string PortLabel = string.Empty;
        public bool IsNext;
        public bool IsTerminal;
        public string StrikeCommand = string.Empty;
        public string SkipCommand = string.Empty;
    }

    public sealed class ParsedSailingPlan
    {
        public string HullLabel = string.Empty;
        public int Revision;
        public string PlanState = string.Empty;
        public string NextDue = string.Empty;
        public string HoldReason = string.Empty;
        public readonly List<ParsedSailingOrderCard> Orders = new List<ParsedSailingOrderCard>();
    }

    /// <summary>
    /// Wave B (P0): Deterministic parsers turning `+market/jobs`, `+sortie/crew`, `+works`, `+yard`,
    /// and `+debts` server replies into structured interactive cards with direct 1-click actions.
    /// </summary>
    public static class TacSimEconomyParsers
    {
        private static readonly Regex RxJobLine = new Regex(
            @"^\s*([A-Za-z][A-Za-z0-9 _-]{1,24}):\s*(.+?)\.\s*Pays\s+(.+?)(?:,\s*bond\s+(.+?))?\.?\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxJobTake = new Regex(
            @"^\s*(.+?);\s*posted by\s+(.+?)\.\s*Take it:\s*(\+\S+(?:\s+.*)?)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCrewHeader = new Regex(
            @"^\s*([^:()\r\n]{2,60}?)\s+\(#(\d+)\):\s*(.+)$",
            RegexOptions.Compiled);

        private static readonly Regex RxCrewAction = new Regex(
            @"^\s*(?:Accept|Board):\s*(\+sortie/(?:hire|board)\s+#\d+)\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFacilityHead = new Regex(
            @"^The\s+(works|yard)\s+here:\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxOrderLine = new Regex(
            @"^\s*Order\s+(\d+):\s*([A-Za-z0-9_.-]+)\s+x(\d+),\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxOrderProgress = new Regex(
            @"running,\s*(\d+)\s+of\s+(\d+)\s+work units",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxDebtLine = new Regex(
            @"^\s*#(\d+)\s+(.+?)\s+to\s+(.+?)\s+\((due|delinquent)\)\s*(?:—|--|-)?\s*\+debts/pay\s+\d+\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFineLine = new Regex(
            @"fine\s+#(\d+)\s+of\s+([^,]+),\s*(past its grace|due)[^()]*\(\+debts/pay\s+\d+\)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // `+ship/orders`: `The Salt Moth's sailing plan (DR-01), revision 3: running.`
        private static readonly Regex RxSailingHeader = new Regex(
            @"^The\s+(.+?)'s\s+sailing\s+plan\s*\([^)]*\),\s*revision\s+(\d+):\s*([a-z]+)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // `  1. buy 10t metals — next, at Ceres Freeport`
        private static readonly Regex RxSailingOrderRow = new Regex(
            @"^(\d+)\.\s+(.+?)\s+[—-]\s+(next|pending|at the counter|done|skipped|held)(?:,\s*at\s+(.+))?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Fallback: `1: buy metals 10` or `Order 2 filed: depart stickney`
        private static readonly Regex RxSailingOrderSimple = new Regex(
            @"^(?:Order\s+)?(\d+)(?:[.:]\s+|\s+filed:\s+)(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static List<ParsedJobBoardCard> ParseJobBoardLines(IReadOnlyList<string> rawLines)
        {
            var result = new List<ParsedJobBoardCard>();
            if (rawLines == null || rawLines.Count == 0) return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string pendingKind = null, pendingSubject = null, pendingPay = null, pendingBond = null;
            string pendingCrewName = null, pendingCrewDesc = null;

            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    string line = lines[j].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    var jm = RxJobLine.Match(line);
                    if (jm.Success)
                    {
                        pendingKind = jm.Groups[1].Value.Trim();
                        pendingSubject = jm.Groups[2].Value.Trim();
                        pendingPay = jm.Groups[3].Value.Trim();
                        pendingBond = jm.Groups[4].Success ? jm.Groups[4].Value.Trim() : string.Empty;
                        pendingCrewName = null;
                        continue;
                    }

                    var tm = RxJobTake.Match(line);
                    if (tm.Success && !string.IsNullOrEmpty(pendingKind))
                    {
                        string takeCmd = tm.Groups[3].Value.Trim();
                        if (seen.Add(takeCmd))
                        {
                            ResolveJobPrimaryAction(pendingKind, takeCmd, out string label, out string cmd);
                            result.Add(new ParsedJobBoardCard
                            {
                                Kind = pendingKind,
                                Subject = pendingSubject ?? string.Empty,
                                PayText = pendingPay ?? string.Empty,
                                BondText = pendingBond ?? string.Empty,
                                TermText = tm.Groups[1].Value.Trim(),
                                Poster = tm.Groups[2].Value.Trim(),
                                TakeCommand = takeCmd,
                                PrimaryLabel = label,
                                PrimaryCommand = cmd
                            });
                        }
                        pendingKind = null;
                        continue;
                    }

                    var ch = RxCrewHeader.Match(line);
                    if (ch.Success)
                    {
                        pendingCrewName = ch.Groups[1].Value.Trim();
                        pendingCrewDesc = ch.Groups[3].Value.Trim();
                        pendingKind = null;
                        continue;
                    }

                    var ca = RxCrewAction.Match(line);
                    if (ca.Success)
                    {
                        string takeCmd = ca.Groups[1].Value.Trim();
                        if (seen.Add(takeCmd))
                        {
                            bool isBoard = takeCmd.StartsWith("+sortie/board", StringComparison.OrdinalIgnoreCase);
                            result.Add(new ParsedJobBoardCard
                            {
                                Kind = "Crew",
                                Subject = !string.IsNullOrEmpty(pendingCrewName) ? $"{pendingCrewName} — {pendingCrewDesc}" : takeCmd,
                                PayText = isBoard ? "Contract active" : "Daily wage",
                                TermText = isBoard ? "Ready to board" : "Port hiring terms",
                                Poster = pendingCrewName ?? "Port Roster",
                                TakeCommand = takeCmd,
                                PrimaryLabel = isBoard ? "BOARD CREW" : "HIRE CREW",
                                PrimaryCommand = takeCmd
                            });
                        }
                        pendingCrewName = null;
                    }
                }
            }
            return result;
        }

        private static void ResolveJobPrimaryAction(string kind, string takeCmd, out string label, out string cmd)
        {
            string trimmed = takeCmd.Trim();
            string low = trimmed.ToLowerInvariant();
            bool needsGo =
                (low.StartsWith("+haul/accept ") ||
                 low.StartsWith("+escort/accept ") ||
                 low.StartsWith("+survey/accept ") ||
                 low.StartsWith("+salvage/accept ")) &&
                !low.EndsWith(" go");

            cmd = needsGo ? trimmed + " go" : trimmed;
            if (low.StartsWith("+haul/accept")) label = "ACCEPT HAUL";
            else if (low.StartsWith("+escort/accept")) label = "ACCEPT ESCORT";
            else if (low.StartsWith("+survey/accept")) label = "ACCEPT SURVEY";
            else if (low.StartsWith("+salvage/accept")) label = "ACCEPT RETRIEVAL";
            else if (low.StartsWith("+passage/offer")) label = "ASK FOR QUOTE";
            else if (low.StartsWith("+sortie/hire")) label = "HIRE CREW";
            else if (low.StartsWith("+sortie/board")) label = "BOARD CREW";
            else label = $"ACCEPT {kind.ToUpperInvariant()}";
        }

        public static List<ParsedIndustryOrderCard> ParseIndustryOrderLines(
            IReadOnlyList<string> rawLines,
            out string slotsSummary)
        {
            slotsSummary = string.Empty;
            var result = new List<ParsedIndustryOrderCard>();
            if (rawLines == null || rawLines.Count == 0) return result;

            bool isYard = false;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    string line = lines[j].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    var fh = RxFacilityHead.Match(line);
                    if (fh.Success)
                    {
                        isYard = string.Equals(fh.Groups[1].Value, "yard", StringComparison.OrdinalIgnoreCase);
                        slotsSummary = $"{(isYard ? "Shipyard" : "Works")}: {fh.Groups[2].Value.Trim()}";
                        continue;
                    }

                    var om = RxOrderLine.Match(line);
                    if (om.Success)
                    {
                        string id = om.Groups[1].Value;
                        string key = (isYard ? "yard:" : "works:") + id;
                        if (!seen.Add(key)) continue;

                        int qty = 1;
                        int.TryParse(om.Groups[3].Value, out qty);
                        if (qty < 1) qty = 1;
                        string state = om.Groups[4].Value.Trim();
                        string low = state.ToLowerInvariant();

                        var phase = IndustryOrderPhase.Queued;
                        if (low.Contains("ready to collect") || low.Contains("delivered")) phase = IndustryOrderPhase.Ready;
                        else if (low.Contains("short") || low == "booked") phase = IndustryOrderPhase.NeedsBill;
                        else if (low.Contains("running") || low.Contains("delivering")) phase = IndustryOrderPhase.Running;
                        else if (low.Contains("cancelled") || low.Contains("failed")) phase = IndustryOrderPhase.Closed;

                        int done = 0, total = 0;
                        var pm = RxOrderProgress.Match(state);
                        if (pm.Success)
                        {
                            int.TryParse(pm.Groups[1].Value, out done);
                            int.TryParse(pm.Groups[2].Value, out total);
                        }

                        string prefix = isYard ? "+yard" : "+works";
                        result.Add(new ParsedIndustryOrderCard
                        {
                            OrderId = id,
                            IsYard = isYard,
                            Recipe = om.Groups[2].Value,
                            Quantity = qty,
                            StateText = state,
                            Phase = phase,
                            ProgressDone = done,
                            ProgressTotal = total,
                            BuyCommand = $"{prefix}/buy {id}",
                            CollectCommand = $"{prefix}/collect {id}",
                            CancelCommand = $"{prefix}/cancel {id}"
                        });
                    }
                }
            }
            return result;
        }

        public static List<ParsedDebtCard> ParseDebtLines(IReadOnlyList<string> rawLines, out bool settledEmpty)
        {
            settledEmpty = false;
            var result = new List<ParsedDebtCard>();
            if (rawLines == null || rawLines.Count == 0) return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    string line = lines[j].Trim();
                    if (string.IsNullOrEmpty(line)) continue;
                    if (string.Equals(line, "You owe nothing.", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(line, "You owe nothing", StringComparison.OrdinalIgnoreCase))
                    {
                        settledEmpty = true;
                        continue;
                    }

                    var dm = RxDebtLine.Match(line);
                    if (dm.Success)
                    {
                        string id = dm.Groups[1].Value;
                        if (seen.Add(id))
                        {
                            settledEmpty = false;
                            result.Add(new ParsedDebtCard
                            {
                                Id = id,
                                AmountText = dm.Groups[2].Value.Trim(),
                                Creditor = dm.Groups[3].Value.Trim(),
                                IsDelinquent = string.Equals(dm.Groups[4].Value, "delinquent", StringComparison.OrdinalIgnoreCase),
                                PayCommand = $"+debts/pay {id}"
                            });
                        }
                        continue;
                    }

                    var fm = RxFineLine.Match(line);
                    if (fm.Success)
                    {
                        string id = fm.Groups[1].Value;
                        if (seen.Add(id))
                        {
                            settledEmpty = false;
                            result.Add(new ParsedDebtCard
                            {
                                Id = id,
                                AmountText = fm.Groups[2].Value.Trim(),
                                Creditor = "Port Registry Fine",
                                IsDelinquent = fm.Groups[3].Value.IndexOf("past", StringComparison.OrdinalIgnoreCase) >= 0,
                                PayCommand = $"+debts/pay {id}"
                            });
                        }
                    }
                }
            }
            if (result.Count > 0) settledEmpty = false;
            return result;
        }

        public static ParsedSailingPlan ParseSailingPlanLines(IReadOnlyList<string> rawLines)
        {
            var plan = new ParsedSailingPlan();
            if (rawLines == null || rawLines.Count == 0) return plan;

            var byId = new Dictionary<int, ParsedSailingOrderCard>();
            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    string line = lines[j].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    var hm = RxSailingHeader.Match(line);
                    if (hm.Success)
                    {
                        plan.HullLabel = hm.Groups[1].Value.Trim();
                        int.TryParse(hm.Groups[2].Value, out plan.Revision);
                        plan.PlanState = hm.Groups[3].Value.Trim().ToLowerInvariant();
                        continue;
                    }
                    if (line.StartsWith("The sailing plan is paused", StringComparison.OrdinalIgnoreCase))
                    {
                        plan.PlanState = "paused";
                        continue;
                    }
                    if (line.StartsWith("Next due:", StringComparison.OrdinalIgnoreCase))
                    {
                        plan.NextDue = line.Substring(9).Trim();
                        continue;
                    }
                    if (line.StartsWith("Waiting:", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("Held:", StringComparison.OrdinalIgnoreCase))
                    {
                        plan.HoldReason = line;
                        if (line.StartsWith("Held:", StringComparison.OrdinalIgnoreCase))
                            plan.PlanState = "held";
                        continue;
                    }

                    var rm = RxSailingOrderRow.Match(line);
                    if (rm.Success && int.TryParse(rm.Groups[1].Value, out int oid))
                    {
                        string status = rm.Groups[3].Value.Trim().ToLowerInvariant();
                        var card = new ParsedSailingOrderCard
                        {
                            OrderId = oid,
                            Summary = rm.Groups[2].Value.Trim(),
                            Status = status,
                            PortLabel = rm.Groups[4].Success ? rm.Groups[4].Value.Trim() : string.Empty,
                            IsNext = status == "next" || status == "at the counter",
                            IsTerminal = status == "done" || status == "skipped",
                            StrikeCommand = $"+ship/order del {oid}",
                            SkipCommand = $"+ship/order skip {oid}"
                        };
                        if (!byId.ContainsKey(oid))
                            plan.Orders.Add(card);
                        else
                        {
                            int idx = plan.Orders.FindIndex(o => o.OrderId == oid);
                            if (idx >= 0) plan.Orders[idx] = card;
                        }
                        byId[oid] = card;
                        continue;
                    }

                    var sm = RxSailingOrderSimple.Match(line);
                    if (sm.Success && int.TryParse(sm.Groups[1].Value, out int soid))
                    {
                        var card = new ParsedSailingOrderCard
                        {
                            OrderId = soid,
                            Summary = sm.Groups[2].Value.Trim(),
                            Status = "pending",
                            PortLabel = string.Empty,
                            IsNext = plan.Orders.Count == 0,
                            IsTerminal = false,
                            StrikeCommand = $"+ship/order del {soid}",
                            SkipCommand = $"+ship/order skip {soid}"
                        };
                        if (!byId.ContainsKey(soid))
                            plan.Orders.Add(card);
                        byId[soid] = card;
                    }
                }
            }
            return plan;
        }
    }
}
