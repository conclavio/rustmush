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

    public sealed class ParsedCoopStatement
    {
        public bool HasStatement;
        public bool NoCharter;
        public string HullName = string.Empty;
        public string Mark = string.Empty;
        public string StakeText = string.Empty;
        public int SharePermille;
        public string BuyoutText = string.Empty;
        public long BuyoutMinor;
        public int SalesCount;
        public string MarginText = string.Empty;
        public string SharePaidText = string.Empty;
        public string CashAvailableText = string.Empty;
        public long CashAvailableMinor;
        public bool HasCashAccount = true;
        public string CharterStatus = "none"; // in_force | bought_out | buyout_pending | ended | none
        public string CharterStatusLabel = "No Charter";
        public int ProgressPct;
        public bool CanBuyout;
        public long ShortfallMinor;
    }

    public sealed class ParsedActiveCrewCard
    {
        public string NpcId = string.Empty;
        public string EmployerId = string.Empty;
        public string RoleSummary = string.Empty;
        public string WageSummary = string.Empty;
        public string BoardCommand = string.Empty;
        public string UnseatCommand = string.Empty;
        public string DischargeCommand = string.Empty;
    }

    public sealed class ParsedPassageCard
    {
        public string TravelerName = string.Empty;
        public string TargetRef = string.Empty;
        public string Destination = string.Empty;
        public string HullName = string.Empty;
        public string FareText = string.Empty;
        public string Phase = "awaiting_funds"; // ready_to_board | awaiting_funds | aboard | delivered | canceled
        public string StatusText = string.Empty;
        public bool CanBoard;
        public bool CanCancel;
        public string BoardCommand = string.Empty;
        public string CancelCommand = string.Empty;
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

        // Wave F: `+coop/statement` verbatim lines (`crates/tacsim/src/port/coop.rs:1354-1394`)
        private static readonly Regex RxCoopStatementHead = new Regex(
            @"^Statement:\s+the\s+(.+?)\s*\(([^)]+)\),\s*First\s+Captain\s+program\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxCoopTerms = new Regex(
            @"^Terms:\s*stake\s+([^;]+);\s*(\d+)‰\s+of\s+trading\s+margin;\s*buyout\s+(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxCoopSales = new Regex(
            @"^Sales:\s*(\d+);\s*margin\s+([^;]+);\s*Co-op\s+share\s+paid\s+(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxCoopCash = new Regex(
            @"^Cash:\s*(.+?)\s+available;\s*the\s+buyout\s+is\s+(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxCoopNoAccount = new Regex(
            @"^Cash:\s*no\s+account\s+is\s+open;\s*the\s+buyout\s+is\s+(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxCoopCharter = new Regex(
            @"^Charter:\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Wave F: `+sortie/contract` & `+passage` verbatim lines
        private static readonly Regex RxCrewContractHead = new Regex(
            @"^Crew\s+contract\s+[—-]\s+NPC\s+#(\d+);\s*employer\s+#(\d+);\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxPassageRow = new Regex(
            @"^([^:\r\n]{2,64}):\s*(fare\s+reserved;\s*ready\s+to\s+board|awaiting\s+fare\s+reservation|aboard|arrived\s+and\s+paid|arrived;\s*payment\s+settling|canceled[^.]*)\.\s*Passage\s+to\s+(.+?)\s+aboard\s+([^;]+);\s*agreed\s+fare\s+(.+?)\.?$",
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

        private static long ParseCreditsMinor(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return 0L;
            var cleaned = Regex.Replace(raw, @"[^\d.\-]", string.Empty);
            if (decimal.TryParse(cleaned, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out decimal major))
                return (long)Math.Round(major * 100m, MidpointRounding.AwayFromZero);
            return 0L;
        }

        public static ParsedCoopStatement ParseCoopStatementLines(IReadOnlyList<string> rawLines)
        {
            var st = new ParsedCoopStatement();
            if (rawLines == null || rawLines.Count == 0) return st;

            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    string line = lines[j].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    if (line.Equals("You hold no charter.", StringComparison.OrdinalIgnoreCase))
                    {
                        st = new ParsedCoopStatement { NoCharter = true, CharterStatus = "none", CharterStatusLabel = "No Charter" };
                        continue;
                    }

                    var hm = RxCoopStatementHead.Match(line);
                    if (hm.Success)
                    {
                        st = new ParsedCoopStatement
                        {
                            HasStatement = true,
                            HullName = hm.Groups[1].Value.Trim(),
                            Mark = hm.Groups[2].Value.Trim()
                        };
                        continue;
                    }

                    var tm = RxCoopTerms.Match(line);
                    if (tm.Success)
                    {
                        st.HasStatement = true;
                        st.StakeText = tm.Groups[1].Value.Trim();
                        int.TryParse(tm.Groups[2].Value, out st.SharePermille);
                        st.BuyoutText = tm.Groups[3].Value.Trim();
                        st.BuyoutMinor = ParseCreditsMinor(st.BuyoutText);
                        continue;
                    }

                    var sm = RxCoopSales.Match(line);
                    if (sm.Success)
                    {
                        st.HasStatement = true;
                        int.TryParse(sm.Groups[1].Value, out st.SalesCount);
                        st.MarginText = sm.Groups[2].Value.Trim();
                        st.SharePaidText = sm.Groups[3].Value.Trim();
                        continue;
                    }

                    var cm = RxCoopCash.Match(line);
                    if (cm.Success)
                    {
                        st.HasStatement = true;
                        st.HasCashAccount = true;
                        st.CashAvailableText = cm.Groups[1].Value.Trim();
                        st.CashAvailableMinor = ParseCreditsMinor(st.CashAvailableText);
                        st.BuyoutText = cm.Groups[2].Value.Trim();
                        st.BuyoutMinor = ParseCreditsMinor(st.BuyoutText);
                        continue;
                    }

                    var nm = RxCoopNoAccount.Match(line);
                    if (nm.Success)
                    {
                        st.HasStatement = true;
                        st.HasCashAccount = false;
                        st.CashAvailableText = "0.00cr";
                        st.CashAvailableMinor = 0L;
                        st.BuyoutText = nm.Groups[1].Value.Trim();
                        st.BuyoutMinor = ParseCreditsMinor(st.BuyoutText);
                        continue;
                    }

                    var chm = RxCoopCharter.Match(line);
                    if (chm.Success)
                    {
                        st.HasStatement = true;
                        string rawStatus = chm.Groups[1].Value.Trim().ToLowerInvariant();
                        if (rawStatus.StartsWith("in force"))
                        {
                            st.CharterStatus = "in_force";
                            st.CharterStatusLabel = "In Force";
                        }
                        else if (rawStatus.StartsWith("bought out; the hull is yours"))
                        {
                            st.CharterStatus = "bought_out";
                            st.CharterStatusLabel = "Bought Out — Hull Owned";
                        }
                        else if (rawStatus.StartsWith("bought out"))
                        {
                            st.CharterStatus = "bought_out";
                            st.CharterStatusLabel = "Bought Out";
                        }
                        else if (rawStatus.Contains("buyout being entered"))
                        {
                            st.CharterStatus = "buyout_pending";
                            st.CharterStatusLabel = "Buyout Pending";
                        }
                        else if (rawStatus.StartsWith("ended"))
                        {
                            st.CharterStatus = "ended";
                            st.CharterStatusLabel = "Ended";
                        }
                        else
                        {
                            st.CharterStatus = "none";
                            st.CharterStatusLabel = "Not In Force";
                        }
                    }
                }
            }

            if (st.HasStatement)
            {
                if (st.CharterStatus == "bought_out")
                {
                    st.ProgressPct = 100;
                    st.ShortfallMinor = 0;
                    st.CanBuyout = false;
                }
                else if (st.BuyoutMinor > 0)
                {
                    double pct = (Math.Max(0L, st.CashAvailableMinor) * 100.0) / st.BuyoutMinor;
                    st.ProgressPct = (int)Math.Max(0, Math.Min(100, Math.Round(pct)));
                    st.ShortfallMinor = Math.Max(0L, st.BuyoutMinor - st.CashAvailableMinor);
                    st.CanBuyout = st.CharterStatus == "in_force" && st.HasCashAccount && st.CashAvailableMinor >= st.BuyoutMinor;
                }
            }

            return st;
        }

        public static void ParseActiveCrewAndPassages(
            IReadOnlyList<string> rawLines,
            out List<ParsedActiveCrewCard> crew,
            out List<ParsedPassageCard> passengers)
        {
            crew = new List<ParsedActiveCrewCard>();
            passengers = new List<ParsedPassageCard>();
            if (rawLines == null || rawLines.Count == 0) return;

            var crewById = new Dictionary<string, ParsedActiveCrewCard>(StringComparer.OrdinalIgnoreCase);
            var passByName = new Dictionary<string, ParsedPassageCard>(StringComparer.OrdinalIgnoreCase);
            ParsedActiveCrewCard lastCrew = null;

            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    string line = lines[j].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    var cm = RxCrewContractHead.Match(line);
                    if (cm.Success)
                    {
                        string npcId = "#" + cm.Groups[1].Value;
                        var card = new ParsedActiveCrewCard
                        {
                            NpcId = npcId,
                            EmployerId = "#" + cm.Groups[2].Value,
                            RoleSummary = cm.Groups[3].Value.Trim(),
                            BoardCommand = $"+sortie/board {npcId}",
                            UnseatCommand = $"+sortie/unseat {npcId}",
                            DischargeCommand = $"+sortie/discharge {npcId}"
                        };
                        if (!crewById.ContainsKey(npcId))
                            crew.Add(card);
                        else
                        {
                            int idx = crew.FindIndex(x => string.Equals(x.NpcId, npcId, StringComparison.OrdinalIgnoreCase));
                            if (idx >= 0) crew[idx] = card;
                        }
                        crewById[npcId] = card;
                        lastCrew = card;
                        continue;
                    }

                    if (lastCrew != null &&
                        (line.StartsWith("Wage:", StringComparison.OrdinalIgnoreCase) ||
                         line.StartsWith("No wage is charged:", StringComparison.OrdinalIgnoreCase)))
                    {
                        lastCrew.WageSummary = line;
                        continue;
                    }

                    var pm = RxPassageRow.Match(line);
                    if (pm.Success)
                    {
                        string traveler = pm.Groups[1].Value.Trim();
                        string statusRaw = pm.Groups[2].Value.Trim();
                        string low = statusRaw.ToLowerInvariant();
                        string phase = "awaiting_funds";
                        if (low.Contains("ready to board")) phase = "ready_to_board";
                        else if (low == "aboard") phase = "aboard";
                        else if (low.StartsWith("arrived")) phase = "delivered";
                        else if (low.StartsWith("canceled")) phase = "canceled";

                        var pCard = new ParsedPassageCard
                        {
                            TravelerName = traveler,
                            TargetRef = traveler,
                            StatusText = statusRaw,
                            Destination = pm.Groups[3].Value.Trim(),
                            HullName = pm.Groups[4].Value.Trim(),
                            FareText = pm.Groups[5].Value.Trim(),
                            Phase = phase,
                            CanBoard = phase == "ready_to_board",
                            CanCancel = phase == "ready_to_board" || phase == "awaiting_funds",
                            BoardCommand = $"+passage/board {traveler}",
                            CancelCommand = $"+passage/cancel {traveler}"
                        };
                        if (!passByName.ContainsKey(traveler))
                            passengers.Add(pCard);
                        else
                        {
                            int idx = passengers.FindIndex(x => string.Equals(x.TravelerName, traveler, StringComparison.OrdinalIgnoreCase));
                            if (idx >= 0) passengers[idx] = pCard;
                        }
                        passByName[traveler] = pCard;
                        lastCrew = null;
                    }
                }
            }
        }
    }
}
