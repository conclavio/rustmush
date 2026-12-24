using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{

    public sealed class ParsedDebtCard
    {
        public string Id = string.Empty;
        public string AmountText = string.Empty;
        /// <summary>Null when the server did not say how much.</summary>
        public long? AmountMinor;
        public string Creditor = string.Empty;
        public bool IsDelinquent;
        /// <summary>Whether the player pays it with a command. The server takes the others by itself.</summary>
        public bool IsPaidByHand;
        public PortGateButton Pay;
        public string PayCommand = string.Empty;
    }

    public sealed class ParsedSailingOrderCard
    {
        public int OrderId;
        public int QueuePosition;
        public string Summary = string.Empty;
        public string Status = string.Empty;
        public string PortLabel = string.Empty;
        public bool IsNext;
        public bool IsInflight;
        public bool IsTerminal;
        public bool CanMoveUp;
        public bool CanMoveDown;
        public string StrikeCommand = string.Empty;
        public string SkipCommand = string.Empty;
        public string MoveUpCommand = string.Empty;
        public string MoveDownCommand = string.Empty;
    }

    public sealed class ParsedSailingPlan
    {
        public static readonly int MaxOrders = Ref.Constant("max_sailing_orders");
        public string HullLabel = string.Empty;
        public int Revision;
        public string PlanState = string.Empty;
        public string NextDue = string.Empty;
        public string HoldReason = string.Empty;
        public readonly List<ParsedSailingOrderCard> Orders = new List<ParsedSailingOrderCard>();
        /// <summary>
        /// Review B-159: Count of unfinished (<c>!IsTerminal</c>) orders occupying the server's 16-order cap
        /// (`crates/tacsim/src/port/orders.rs:1668-1676` auto-evicts oldest `Done`/`Skipped` rows).
        /// </summary>
        public int ActiveOrderCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Orders.Count; i++)
                    if (Orders[i] != null && !Orders[i].IsTerminal) n++;
                return n;
            }
        }
        public int RemainingSlots => Math.Max(0, MaxOrders - ActiveOrderCount);
        public bool IsQueueFull => ActiveOrderCount >= MaxOrders;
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

    public sealed class ParsedPersonalListingCard
    {
        public string ListingId = string.Empty;
        public bool IsBid;
        /// <summary>One that has run out or is sold stays until its goods are out of it.</summary>
        public bool IsOpen;
        public string GoodCode = string.Empty;
        public string ItemName = string.Empty;
        public long? Quantity;
        public long? UnitPriceMinor;
        public string UnitPriceText = string.Empty;
        public string Venue = string.Empty;
        public string PortName = string.Empty;
        public PortGateButton Withdraw;
        public string WithdrawCommand = string.Empty;
        public string InspectCommand = string.Empty;
        public bool IsPrivate;
        public string OrgLabel = string.Empty;
    }

    // Wave NX: Inventory Lot Inspector (`@inv/lots`, `@inv/lot`) models
    public sealed class ParsedInventoryLot
    {
        public string LotId = string.Empty;
        public int Quantity;
        public string Commodity = string.Empty;
        public int Grade;
        public ulong VaultId;
    }

    public sealed class ParsedInventoryLotDetail
    {
        public string LotId = string.Empty;
        public int Quantity;
        public string Commodity = string.Empty;
        public int Grade;
        public string EndpointText = string.Empty;
        public int LineageDepth;
        public readonly List<string> LineageLines = new List<string>();
    }

    public sealed class ParsedInventoryLotsView
    {
        public ulong VaultId;
        public string EndpointLabel = string.Empty;
        public readonly List<ParsedInventoryLot> Lots = new List<ParsedInventoryLot>();
        public bool Empty;
        public string ContinuationCommand = string.Empty;
        public ParsedInventoryLotDetail InspectedDetail;
        public string Notice = string.Empty;
    }

    public sealed class ParsedOpenQuoteCard
    {
        public string QuoteId = string.Empty;
        public string Summary = string.Empty;
        public string StateText = string.Empty;
        public bool IsOpen;
        public int Quantity;
        /// <summary>Null when the server did not say how much.</summary>
        public long? TotalMinor;
        public string AcceptCommand = string.Empty;
    }

    public enum BatchObserveOutcome
    {
        Ignored = 0,
        Queued = 1,
        Advanced = 2,
        Completed = 3,
        Aborted = 4
    }

    /// <summary>
    /// Review B-86 / B-150 / B-172: Commit-paced sequential command queue for multi-command
    /// authoritative batch buttons.
    ///
    /// Server lifecycle (`crates/mush-core/src/engine.rs:5342-5375`, `world_task.rs:2835-2837, 4969`):
    /// - Synchronous handler lines and `"Queued."` arrive BEFORE `authoritative_submits` clears.
    /// - `"Done."` (or a post-`"Queued."` provider summary) confirms commit and releases the slot.
    /// - Refusals abort the remaining queue instead of firing dependent/paid commands blindly.
    /// - A per-step watchdog timeout guarantees `_inFlight` can never wedge permanently.
    /// </summary>
    public sealed class TacSimBatchCommandQueue
    {
        private static readonly Regex RxAuthoritativeCmd = new Regex(
            @"^(?:\+market/(?:buy|sell|accept|withdraw)|\+(?:works|yard)/(?:deliver|collect)|\+claim/renew|@inv/move)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxQueued = new Regex(@"^queued\.?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxDone = new Regex(@"^done\.?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxRefusal = new Regex(
            @"(?:your earlier action is still committing|too many commands|doing that too fast|too many actions are committing|still settling|insufficient|not enough|no room|cannot\b|refused|usage:|no such\b|that order\b|that hold\b|you have no\b|is already\b|not docked|expired\b|closed\b|not found\b|not allowed\b|permission denied|error:|could not\b|failed\b)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxNoise = new Regex(
            @"^(?:>\s|\S+\s+(?:says|whispers|pages),|\S+\s+(?:arrives|leaves)\b)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>`collect` in `crates/tacsim/src/port/works.rs`: the order is done, and it stages nothing, so no "Queued." follows.</summary>
        private static readonly Regex RxEscrowEmpty = new Regex(@"^Order \d+ is closed; its escrow was empty\.$", RegexOptions.Compiled);

        // A sailing order is filed only when the server says so (`crates/tacsim/src/port/orders.rs`). Another
        // line that comes first must not send the next order.
        private static readonly Regex RxSailingOrderCmd = new Regex(@"^\+ship/order\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxSailingOrderFiled = new Regex(@"^Order \d+ filed: ", RegexOptions.Compiled);

        private readonly Queue<string> _queue = new Queue<string>();
        private readonly List<Action> _onCompleteQueue = new List<Action>();
        private bool _inFlight;
        private string _currentCmd = string.Empty;
        private bool _currentIsAuthoritative;
        private bool _seenQueued;
        private float _dispatchedAtUnscaled;
        private Action<string> _send;
        private Action<string, int> _onAbort;

        public float StepTimeoutSeconds { get; set; } = 8f;
        public int PendingCount => _queue.Count;
        public bool IsInFlight => _inFlight;
        public string CurrentCommand => _currentCmd;
        public bool SeenQueued => _seenQueued;

        public static bool IsAuthoritativeBatchCommand(string cmd)
        {
            return !string.IsNullOrWhiteSpace(cmd) && RxAuthoritativeCmd.IsMatch(cmd.Trim());
        }

        public static bool IsServerRefusalLine(string line)
        {
            return !string.IsNullOrWhiteSpace(line) && RxRefusal.IsMatch(line.Trim());
        }

        public int Enqueue(
            IReadOnlyList<string> commands,
            Action<string> send,
            Action onComplete = null,
            Action<string, int> onAbort = null)
        {
            if (commands == null || commands.Count == 0 || send == null) return 0;
            int added = 0;
            _send = send;
            if (onComplete != null) _onCompleteQueue.Add(onComplete);
            if (onAbort != null) _onAbort = onAbort;
            for (int i = 0; i < commands.Count; i++)
            {
                string c = (commands[i] ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(c)) continue;
                _queue.Enqueue(c);
                added++;
            }
            if (added > 0 && !_inFlight)
                DispatchNext();
            return added;
        }

        public BatchObserveOutcome ObserveServerLine(string line, bool isError = false)
        {
            if (!_inFlight) return BatchObserveOutcome.Ignored;
            string trimmed = (line ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed)) return BatchObserveOutcome.Ignored;
            if (!isError && RxNoise.IsMatch(trimmed)) return BatchObserveOutcome.Ignored;

            if (RxEscrowEmpty.IsMatch(trimmed)) return FinishCurrentAndAdvance();
            if (isError || IsServerRefusalLine(trimmed))
                return Abort(trimmed);

            if (RxQueued.IsMatch(trimmed))
            {
                _seenQueued = true;
                return BatchObserveOutcome.Queued;
            }

            if (_currentIsAuthoritative)
            {
                if (RxDone.IsMatch(trimmed) || _seenQueued)
                    return FinishCurrentAndAdvance();
                // Pre-Queued synchronous handler info line: keep waiting for `"Queued."` -> `"Done."`.
                return BatchObserveOutcome.Ignored;
            }

            if (RxSailingOrderCmd.IsMatch(_currentCmd) && !RxSailingOrderFiled.IsMatch(trimmed))
                return BatchObserveOutcome.Ignored;

            return FinishCurrentAndAdvance();
        }

        public bool NotifyReceipt()
        {
            if (!_inFlight) return false;
            return FinishCurrentAndAdvance() == BatchObserveOutcome.Advanced;
        }

        public bool NotifyReceipt(string serverLine, bool isError = false)
        {
            return ObserveServerLine(serverLine, isError) == BatchObserveOutcome.Advanced;
        }

        public bool TickWatchdog(float unscaledNow)
        {
            if (!_inFlight || StepTimeoutSeconds <= 0f) return false;
            if (unscaledNow - _dispatchedAtUnscaled >= StepTimeoutSeconds)
            {
                Abort("Batch command timed out waiting for server confirmation.");
                return true;
            }
            return false;
        }

        public void Clear()
        {
            _queue.Clear();
            _inFlight = false;
            _currentCmd = string.Empty;
            _currentIsAuthoritative = false;
            _seenQueued = false;
            _onCompleteQueue.Clear();
            _onAbort = null;
        }

        private BatchObserveOutcome FinishCurrentAndAdvance()
        {
            _inFlight = false;
            _currentCmd = string.Empty;
            _currentIsAuthoritative = false;
            _seenQueued = false;
            return DispatchNext() ? BatchObserveOutcome.Advanced : BatchObserveOutcome.Completed;
        }

        private BatchObserveOutcome Abort(string reason)
        {
            int dropped = _queue.Count;
            var onAbort = _onAbort;
            _queue.Clear();
            _inFlight = false;
            _currentCmd = string.Empty;
            _currentIsAuthoritative = false;
            _seenQueued = false;
            _onCompleteQueue.Clear();
            _onAbort = null;
            onAbort?.Invoke(reason, dropped);
            return BatchObserveOutcome.Aborted;
        }

        private bool DispatchNext()
        {
            if (_queue.Count == 0)
            {
                var callbacks = _onCompleteQueue.ToArray();
                _onCompleteQueue.Clear();
                _onAbort = null;
                for (int i = 0; i < callbacks.Length; i++)
                    callbacks[i]?.Invoke();
                return false;
            }
            string next = _queue.Dequeue();
            _inFlight = true;
            _currentCmd = next;
            _currentIsAuthoritative = IsAuthoritativeBatchCommand(next);
            _seenQueued = false;
            _dispatchedAtUnscaled = UnityEngine.Time.unscaledTime;
            _send?.Invoke(next);
            return true;
        }
    }

    public sealed class ParsedPersonalMarketDesk
    {
        public string SlotSummary = string.Empty;
        public List<ParsedPersonalListingCard> Listings = new List<ParsedPersonalListingCard>();
        public List<ParsedOpenQuoteCard> Quotes = new List<ParsedOpenQuoteCard>();
    }
    /// <summary>
    /// Wave B (P0): Deterministic parsers turning `+market/jobs`, `+sortie/crew`, `+works` and `+yard`
    /// server replies into structured interactive cards with direct 1-click actions.
    /// </summary>
    public static partial class TacSimEconomyParsers
    {

        // A person who lists themselves for hire is taken on by a page to them: `Take it: page <name>` (`BOARD_TAKE`).
        private static readonly Regex RxJobTake = new Regex(
            @"^\s*(.+?);\s*posted by\s+(.+?)\.\s*Take it:\s*(\+\S+(?:\s+.*)?|page\s+\S.*)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCrewAction = new Regex(
            @"^\s*(?:Accept|Board):\s*(\+sortie/(?:hire|board)\s+#\d+)\s*$",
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

        private static readonly Regex RxValidPersonalPostTarget = new Regex(
            @"^(?:(?:lot#)?[0-9a-f]{16}|#\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxValidLotId = new Regex(
            @"^(?:lot#)?[0-9a-f]{16}$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxInvLotsHead = new Regex(
            @"^Lots\s+at\s+(vault#(\d+)|[^:]+):$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxInvLotRow = new Regex(
            @"^(lot#[0-9a-f]{16})\s+[—-]\s+(\d+)\s+(\S+)\s+\(grade\s+(\d+)\)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxInvLotDetail = new Regex(
            @"^(lot#[0-9a-f]{16})\s+[—-]\s+(\d+)\s+(\S+)\s+\(grade\s+(\d+)\)\s+at\s+([^,]+),\s*lineage\s+depth\s+(\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxInvLotLineage = new Regex(
            @"^(?:origin:|heirloom:|gray:|split\s+from\s+|merged\s+from\s+|crystallized\s+from\s+|that\s+tranche\s+absorbed\s+|…\s+and\s+\d+\s+more\s+stored\s+parents)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxInvLotsCont = new Regex(
            @"continue\s+with\s+(@inv/lots\s+.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxInvLotsNotice = new Regex(
            @"^(?:No such (?:lot|endpoint)\.|Usage:\s*@inv/|That is too many lots\.|How much\?|A grade is 0 to 100\.|Indivisible\b|Cannot merge\b|Merged\b|Split\b|Dissolved\b|Crystallized\b)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// Whether a line reads as a job's `Take it:` or a crew `Accept:`/`Board:` line, but names a command the
        /// server did not mark as its own offer. A note or an order can hold the same words, so such a line
        /// must not reach the job cards.
        /// </summary>
        public static bool IsUnofferedJobLine(string rawLine, IReadOnlyList<string> serverOffers)
        {
            string line = TacSimEconomyPanels.StripRichTags(rawLine).Trim();
            Match m = RxJobTake.Match(line);
            string command = m.Success ? m.Groups[3].Value : null;
            if (command == null && (m = RxCrewAction.Match(line)).Success) command = m.Groups[1].Value;
            // The server marks no page as its offer: it is a talk, and the button only writes its first words.
            if (command == null || IsPageTo(command)) return false;
            for (int i = 0; serverOffers != null && i < serverOffers.Count; i++)
            {
                if (serverOffers[i] == command.Trim()) return false;
            }
            return true;
        }

        /// <summary>The start of a page. A button puts it in the input line, for the player to finish.</summary>
        public static bool IsPageTo(string command) =>
            command != null && command.TrimStart().StartsWith("page ", StringComparison.OrdinalIgnoreCase);

        /// <summary>The port here, for a card to show, or `unknown` where no port is known (53a B-277).</summary>
        private static string HereName(TacSimTradeAndShipState trade, string unknown = "Local") =>
            string.IsNullOrEmpty(trade?.PortHereName) ? unknown : trade.PortHereName;

        /// <summary>The last line of a job on a board. Its command belongs on the job's card, not in the chip bar.</summary>
        public static bool IsJobListingLine(string plainLine) => plainLine != null && RxJobTake.IsMatch(plainLine);

        /// <summary>A good's size in the server's goods table, or in the figures of the build. Zero when neither has the good.</summary>
        private static (double massKg, double volumeL) GoodSize(TacSimTradeAndShipState trade, string goodSlug)
        {
            string id = goodSlug.Trim().ToLowerInvariant();
            if (id.StartsWith("tacsim:", StringComparison.Ordinal)) id = id.Substring(7);
            var served = trade?.FindGoodByNameOrCode(id);
            double massKg = served?.MassKgPerUnit ?? 0.0, volumeL = served?.VolumeLPerUnit ?? 0.0;
            return (massKg > 0.0 ? massKg : Ref.GoodMassKg(id), volumeL > 0.0 ? volumeL : Ref.GoodVolumeL(id));
        }

        public static readonly int MaxSailingPlanOrders = ParsedSailingPlan.MaxOrders;
        public static readonly int MaxBayRigSlots = Ref.Constant("max_rig_slots");
        public static readonly int MaxAwaitRigIcHours = Ref.Constant("max_await_rig_ic_hours");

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
                        plan.Orders.Clear();
                        byId.Clear();
                        plan.NextDue = string.Empty;
                        plan.HoldReason = string.Empty;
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
                    // Review B-19: match real server resume lines (`crates/tacsim/src/port/orders.rs:831, 833`).
                    if (line.StartsWith("The sailing plan is resumed", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("The sailing plan runs again", StringComparison.OrdinalIgnoreCase))
                    {
                        plan.PlanState = "running";
                        plan.HoldReason = string.Empty;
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
                            IsInflight = status == "at the counter",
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
                            IsInflight = false,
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

            // Wave NT: Annotate 1-based queue position & server-valid `+ship/order move <id>=<pos>` bounds
            // (`crates/tacsim/src/port/orders.rs`: cannot move an inflight order or move any order to <= inflight pos).
            int inflightIdx = plan.Orders.FindIndex(o => o.IsInflight);
            for (int idx = 0; idx < plan.Orders.Count; idx++)
            {
                var card = plan.Orders[idx];
                int pos = idx + 1;
                card.QueuePosition = pos;
                bool movable = !card.IsTerminal && !card.IsInflight;
                card.CanMoveUp = movable && idx > 0 && (inflightIdx < 0 || (pos - 1) > inflightIdx + 1);
                card.CanMoveDown = movable && idx + 1 < plan.Orders.Count;
                card.MoveUpCommand = card.CanMoveUp ? $"+ship/order move {card.OrderId}={pos - 1}" : string.Empty;
                card.MoveDownCommand = card.CanMoveDown ? $"+ship/order move {card.OrderId}={pos + 1}" : string.Empty;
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
                    st.ProgressPct = (int)Math.Max(0, Math.Min(100, TacSimTradeAndShipState.RoundHalfUp(pct)));
                    st.ShortfallMinor = Math.Max(0L, st.BuyoutMinor - st.CashAvailableMinor);
                    st.CanBuyout = st.CharterStatus == "in_force" && st.HasCashAccount && st.CashAvailableMinor >= st.BuyoutMinor;
                }
            }

            return st;
        }

        /// <summary>
        /// Review B-58: Server `+market/post` accepts only a 16-hex lot ID (with optional `lot#`)
        /// or a titled `#object` ref (`crates/mush-market/src/commands.rs:1255-1273`).
        /// </summary>
        public static bool IsValidPersonalPostTarget(string targetLotOrHull)
        {
            string clean = (targetLotOrHull ?? string.Empty).Trim();
            return !string.IsNullOrEmpty(clean) && RxValidPersonalPostTarget.IsMatch(clean);
        }

        /// <summary>
        /// An option's value as the one word that the server reads: empty when the box is empty, and null
        /// when it holds more than one. A command is never sent without an option the player filled in.
        /// </summary>
        public static string OptionWord(string raw)
        {
            string clean = (raw ?? string.Empty).Trim();
            for (int i = 0; i < clean.Length; i++)
            {
                if (char.IsWhiteSpace(clean[i])) return null;
            }
            return clean;
        }

        /// <summary>Why no command can be built from a box, or empty when one can.</summary>
        public static string OptionWordProblem(string label, string value, string whatToType) =>
            OptionWord(value) == null ? $"{label} takes one word: {whatToType}." : string.Empty;

        public const string OrgWordHint = "the organization's alias or its #id";
        public const string PlayerWordHint = "the player's name or their #id";
        public const string VenueWordHint = "the port's id, such as stickney";

        public static string FormatPersonalPostCommand(
            string targetLotOrHull,
            decimal priceCredits,
            int days = 0,
            string privateTo = null,
            string asOrg = null,
            string marketVenue = null)
        {
            string cleanTarget = (targetLotOrHull ?? string.Empty).Trim();
            if (!IsValidPersonalPostTarget(cleanTarget) || priceCredits <= 0m) return string.Empty;
            long minor = (long)Math.Round(priceCredits * 100m, MidpointRounding.AwayFromZero);
            if (minor <= 0) return string.Empty;
            var sb = new System.Text.StringBuilder(96);
            sb.Append("+market/post ").Append(cleanTarget).Append(" price=").Append(minor);
            if (days > 0) sb.Append(" days=").Append(days);
            string cleanTo = OptionWord(privateTo);
            string cleanOrg = OptionWord(asOrg);
            string cleanVenue = OptionWord(marketVenue);
            if (cleanTo == null || cleanOrg == null || cleanVenue == null) return string.Empty;
            if (!string.IsNullOrEmpty(cleanTo)) sb.Append(" to=").Append(cleanTo);
            if (!string.IsNullOrEmpty(cleanOrg)) sb.Append(" as=").Append(cleanOrg);
            if (!string.IsNullOrEmpty(cleanVenue)) sb.Append(" market=").Append(cleanVenue.ToLowerInvariant());
            return sb.ToString();
        }

        /// <summary>
        /// Wave NX: Formats `+market/bid tacsim:&lt;good&gt; qty=&lt;n&gt; price=&lt;minor&gt; into=&lt;vault&gt;`
        /// (`crates/mush-market/src/commands.rs:1402-1466`). Note: server rejects `as=&lt;org&gt;` on bids.
        /// </summary>
        public static string FormatPersonalBidCommand(
            string goodSlug,
            int quantity,
            decimal priceCredits,
            ulong intoVaultId,
            int days = 0,
            string privateTo = null,
            string marketVenue = null)
        {
            string cleanGood = (goodSlug ?? string.Empty).Trim().ToLowerInvariant();
            if (cleanGood.StartsWith("tacsim:", StringComparison.Ordinal)) cleanGood = cleanGood.Substring("tacsim:".Length);
            if (string.IsNullOrEmpty(cleanGood) || !Regex.IsMatch(cleanGood, @"^[a-z0-9_]+$")) return string.Empty;
            if (quantity < 1 || priceCredits <= 0m || intoVaultId == 0UL) return string.Empty;
            long minor = (long)Math.Round(priceCredits * 100m, MidpointRounding.AwayFromZero);
            if (minor <= 0L) return string.Empty;
            var sb = new System.Text.StringBuilder(96);
            sb.Append("+market/bid tacsim:").Append(cleanGood)
              .Append(" qty=").Append(quantity)
              .Append(" price=").Append(minor)
              .Append(" into=").Append(intoVaultId);
            if (days > 0) sb.Append(" days=").Append(days);
            string cleanTo = OptionWord(privateTo);
            string cleanVenue = OptionWord(marketVenue);
            if (cleanTo == null || cleanVenue == null) return string.Empty;
            if (!string.IsNullOrEmpty(cleanTo)) sb.Append(" to=").Append(cleanTo);
            if (!string.IsNullOrEmpty(cleanVenue)) sb.Append(" market=").Append(cleanVenue.ToLowerInvariant());
            return sb.ToString();
        }

        public static string NormalizeLotIdToken(string lotId)
        {
            string clean = (lotId ?? string.Empty).Trim();
            if (!RxValidLotId.IsMatch(clean)) return string.Empty;
            string low = clean.ToLowerInvariant();
            if (low.StartsWith("lot#", StringComparison.Ordinal)) return low;
            return "lot#" + low;
        }

        public static string FormatInvLotsCommand(ulong vaultId, string commodityFilter = null, string afterCursor = null)
        {
            if (vaultId == 0UL) return string.Empty;
            var sb = new System.Text.StringBuilder(48);
            sb.Append("@inv/lots ").Append(vaultId);
            string cleanFilter = OptionWord(commodityFilter) ?? string.Empty;
            if (cleanFilter.StartsWith("tacsim:", StringComparison.OrdinalIgnoreCase))
                cleanFilter = cleanFilter.Substring("tacsim:".Length);
            if (!string.IsNullOrEmpty(cleanFilter)) sb.Append(' ').Append(cleanFilter);
            string cleanAfter = OptionWord(afterCursor);
            if (!string.IsNullOrEmpty(cleanAfter)) sb.Append(" after=").Append(cleanAfter);
            return sb.ToString();
        }

        public static string FormatInvLotInspectCommand(string lotId)
        {
            string norm = NormalizeLotIdToken(lotId);
            return string.IsNullOrEmpty(norm) ? string.Empty : $"@inv/lot {norm}";
        }

        public static string FormatInvSplitCommand(string lotId, int splitQty)
        {
            string norm = NormalizeLotIdToken(lotId);
            if (string.IsNullOrEmpty(norm) || splitQty < 1) return string.Empty;
            return $"@inv/split {norm}={splitQty}";
        }

        public static string FormatInvMergeCommand(IReadOnlyList<string> lotIds)
        {
            if (lotIds == null || lotIds.Count < 2) return string.Empty;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var ordered = new List<string>(lotIds.Count);
            for (int i = 0; i < lotIds.Count; i++)
            {
                string norm = NormalizeLotIdToken(lotIds[i]);
                if (string.IsNullOrEmpty(norm)) return string.Empty;
                if (seen.Add(norm)) ordered.Add(norm);
            }
            if (ordered.Count < 2) return string.Empty;
            return "@inv/merge " + string.Join(",", ordered);
        }

        public static string FormatInvDissolveCommand(string lotId)
        {
            string norm = NormalizeLotIdToken(lotId);
            return string.IsNullOrEmpty(norm) ? string.Empty : $"@inv/dissolve {norm}";
        }

        public static string FormatInvCrystallizeCommand(ulong vaultId, string goodSlug, int quantity, int grade = 0)
        {
            if (vaultId == 0UL || quantity < 1) return string.Empty;
            string cleanGood = (goodSlug ?? string.Empty).Trim().ToLowerInvariant();
            if (cleanGood.StartsWith("tacsim:", StringComparison.Ordinal)) cleanGood = cleanGood.Substring("tacsim:".Length);
            if (string.IsNullOrEmpty(cleanGood) || !Regex.IsMatch(cleanGood, @"^[a-z0-9_]+$")) return string.Empty;
            int g = Math.Max(0, Math.Min(100, grade));
            return g > 0
                ? $"@inv/crystallize {vaultId}/{cleanGood}={quantity}/{g}"
                : $"@inv/crystallize {vaultId}/{cleanGood}={quantity}";
        }

        // Wave NY: History, Multi-venue Jobs (`+market/jobs [kind] [market=<venue>]`), & Remote Quote
        /// <summary>The order book of a good, at the port here or at the venue that is named.</summary>
        private static string FormatMarketDepthCommand(string goodSlug, string venueId) =>
            string.IsNullOrEmpty(venueId) ? $"+market/depth tacsim:{goodSlug}" : $"+market/depth tacsim:{goodSlug} market={venueId}";

        /// <summary>Past prices are read at the port here alone: of another the server tells only its daily bulletin (Q-53-10).</summary>
        public static string FormatMarketHistoryCommand(string goodSlug)
        {
            string cleanGood = (goodSlug ?? string.Empty).Trim().ToLowerInvariant();
            if (cleanGood.StartsWith("tacsim:", StringComparison.Ordinal)) cleanGood = cleanGood.Substring("tacsim:".Length);
            if (string.IsNullOrEmpty(cleanGood)) cleanGood = "volatiles";
            return $"+market/history tacsim:{cleanGood}";
        }

        public static string FormatMarketQuoteCommand(ulong listingId, int quantity = 0, bool remote = false)
        {
            if (listingId == 0UL) return string.Empty;
            string head = quantity > 0 ? $"+market/quote {listingId}={quantity}" : $"+market/quote {listingId}";
            return remote ? head + " remote" : head;
        }

        /// <summary>
        /// Wave NX: Parses `@inv/lots` &amp; `@inv/lot` server replies into structured lot cards and lineage details.
        /// </summary>
        public static ParsedInventoryLotsView ParseInventoryLotsLines(IReadOnlyList<string> rawLines)
        {
            var view = new ParsedInventoryLotsView();
            if (rawLines == null || rawLines.Count == 0) return view;
            var indexById = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    string line = lines[j].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    var hm = RxInvLotsHead.Match(line);
                    if (hm.Success)
                    {
                        view.EndpointLabel = hm.Groups[1].Value.Trim();
                        ulong vid = 0UL;
                        if (hm.Groups[2].Success)
                            ulong.TryParse(hm.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out vid);
                        view.VaultId = vid;
                        view.Lots.Clear();
                        indexById.Clear();
                        view.Empty = false;
                        view.ContinuationCommand = string.Empty;
                        continue;
                    }
                    if (line.Equals("(none)", StringComparison.OrdinalIgnoreCase))
                    {
                        view.Empty = true;
                        view.Lots.Clear();
                        indexById.Clear();
                        continue;
                    }
                    var cm = RxInvLotsCont.Match(line);
                    if (cm.Success)
                    {
                        view.ContinuationCommand = cm.Groups[1].Value.Trim();
                        continue;
                    }
                    var dm = RxInvLotDetail.Match(line);
                    if (dm.Success)
                    {
                        int.TryParse(dm.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int q);
                        int.TryParse(dm.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int g);
                        int.TryParse(dm.Groups[6].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int depth);
                        view.InspectedDetail = new ParsedInventoryLotDetail
                        {
                            LotId = dm.Groups[1].Value.ToLowerInvariant(),
                            Quantity = q,
                            Commodity = dm.Groups[3].Value.Trim(),
                            Grade = g,
                            EndpointText = dm.Groups[5].Value.Trim(),
                            LineageDepth = depth
                        };
                        continue;
                    }
                    if (view.InspectedDetail != null && RxInvLotLineage.IsMatch(line))
                    {
                        view.InspectedDetail.LineageLines.Add(line);
                        continue;
                    }
                    var rm = RxInvLotRow.Match(line);
                    if (rm.Success)
                    {
                        string id = rm.Groups[1].Value.ToLowerInvariant();
                        int.TryParse(rm.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int q);
                        int.TryParse(rm.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int g);
                        var lot = new ParsedInventoryLot
                        {
                            LotId = id,
                            Quantity = q,
                            Commodity = rm.Groups[3].Value.Trim(),
                            Grade = g,
                            VaultId = view.VaultId
                        };
                        if (indexById.TryGetValue(id, out int idx)) view.Lots[idx] = lot;
                        else { indexById[id] = view.Lots.Count; view.Lots.Add(lot); }
                        view.Empty = false;
                        continue;
                    }
                    if (RxInvLotsNotice.IsMatch(line))
                    {
                        view.Notice = line;
                    }
                }
            }
            if (view.Lots.Count > 0) view.Empty = false;
            return view;
        }

        public static readonly int MinDepartThrottlePermille = Ref.Constant("min_throttle_permille");
        public static readonly int MaxDepartThrottlePermille = Ref.Constant("max_throttle_permille");

        public static readonly string[] EscortFieldSites = new List<string>(Ref.SiteIds).ToArray();

        public static readonly string[] DepartAtPresets =
        {
            "", "+15m", "+1h", "+4h", "daily 08:00", "daily 20:00"
        };

        public static readonly string[] DepartUntilPresets =
        {
            "", "+1h", "+4h", "+12h", "+24h"
        };

        public static readonly int[] DepartThrottlePresets =
        {
            MaxDepartThrottlePermille, 750, 500, MinDepartThrottlePermille
        };

        private static readonly Regex RxDepartRelWindow = new Regex(
            @"^\+([1-9]\d*)([hm])$",
            RegexOptions.Compiled);

        private static readonly Regex RxDepartDailyClock = new Regex(
            @"^daily\s+(\d{2}):(\d{2})$",
            RegexOptions.Compiled);

        private static readonly Regex RxDepartClock = new Regex(
            @"^(\d{2}):(\d{2})$",
            RegexOptions.Compiled);


        public static long ComputeDeclaredHaulBondMinor(int valueCredits)
        {
            if (valueCredits <= 0) return 0L;
            return (long)Math.Round(valueCredits * 100.0 * 0.25, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Wave OD: Formats `+haul/post &lt;qty&gt; &lt;good&gt; to=&lt;port&gt; fee=&lt;cr&gt; [value=&lt;cr&gt;] [as=&lt;org&gt; [into=&lt;org&gt;]] [go]`.
        /// </summary>
        public static string FormatHaulPostCommand(
            int qty,
            string goodCode,
            string destPort,
            int feeCredits,
            bool commit = true,
            int valueCredits = 0,
            string asOrg = null,
            string intoOrg = null)
        {
            int q = Math.Max(1, qty);
            string g = string.IsNullOrWhiteSpace(goodCode) ? "volatiles" : goodCode.Trim();
            string p = string.IsNullOrWhiteSpace(destPort) ? "stickney" : destPort.Trim();
            int f = Math.Max(1, feeCredits);
            var sb = new System.Text.StringBuilder(96);
            sb.Append("+haul/post ").Append(q).Append(' ').Append(g).Append(" to=").Append(p).Append(" fee=").Append(f);
            if (valueCredits > 0)
                sb.Append(" value=").Append(valueCredits);
            string org = OptionWord(asOrg);
            if (org == null) return string.Empty;
            if (org.Length > 0)
            {
                sb.Append(" as=").Append(org);
                string into = OptionWord(intoOrg);
                if (into == null) return string.Empty;
                if (!string.IsNullOrEmpty(into))
                    sb.Append(" into=").Append(into);
            }
            if (commit) sb.Append(" go");
            return sb.ToString();
        }

        /// <summary>
        /// Wave OD: Formats `+haul/accept #&lt;job&gt; [as=&lt;org&gt;] [go]`.
        /// </summary>
        public static string FormatHaulAcceptCommand(string jobId, bool commit = true, string asOrg = null)
        {
            string digits = (jobId ?? string.Empty).Trim().TrimStart('#');
            if (!int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id) || id <= 0)
                return string.Empty;
            string org = OptionWord(asOrg);
            if (org == null) return string.Empty;
            string orgTok = string.IsNullOrEmpty(org) ? string.Empty : $" as={org}";
            return commit ? $"+haul/accept #{id}{orgTok} go" : $"+haul/accept #{id}{orgTok}";
        }

        /// <summary>
        /// Wave OD: Formats all 3 server-verified `+escort/post` modes (`passage`, `field`, `haul`).
        /// </summary>
        public static string FormatEscortPostByModeCommand(
            string mode,
            string hullDbref,
            string destPort,
            string fieldSite,
            string haulJobId,
            int feeCredits,
            bool commit = true,
            string asOrg = null)
        {
            if (feeCredits <= 0) return string.Empty;
            string m = (mode ?? "passage").Trim().ToLowerInvariant();
            string org = OptionWord(asOrg);
            if (org == null) return string.Empty;
            string orgTok = string.IsNullOrEmpty(org) ? string.Empty : $" as={org}";
            string goTok = commit ? " go" : string.Empty;

            if (m == "haul")
            {
                string digits = (haulJobId ?? string.Empty).Trim().TrimStart('#');
                if (!int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id) || id <= 0)
                    return string.Empty;
                return $"+escort/post haul=#{id} fee={feeCredits}{orgTok}{goTok}";
            }

            string h = (hullDbref ?? string.Empty).Trim();
            if (!Regex.IsMatch(h, @"^#\d+$")) return string.Empty;

            if (m == "field")
            {
                string site = OptionWord(fieldSite)?.ToLowerInvariant();
                if (string.IsNullOrEmpty(site)) return string.Empty;
                return $"+escort/post {h} field={site} fee={feeCredits}{orgTok}{goTok}";
            }

            string p = string.IsNullOrWhiteSpace(destPort) ? "stickney" : destPort.Trim();
            return $"+escort/post {h} to={p} fee={feeCredits}{orgTok}{goTok}";
        }

        /// <summary>
        /// Wave OD: Formats `+escort/accept #&lt;job&gt; with=#&lt;hull&gt; [as=&lt;org&gt;] [go]`.
        /// </summary>
        public static string FormatEscortAcceptCommand(string jobId, string hullDbref, bool commit = true, string asOrg = null)
        {
            string digits = (jobId ?? string.Empty).Trim().TrimStart('#');
            if (!int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id) || id <= 0)
                return string.Empty;
            string h = (hullDbref ?? string.Empty).Trim();
            if (!Regex.IsMatch(h, @"^#\d+$")) return string.Empty;
            string org = OptionWord(asOrg);
            if (org == null) return string.Empty;
            string orgTok = string.IsNullOrEmpty(org) ? string.Empty : $" as={org}";
            return commit
                ? $"+escort/accept #{id} with={h}{orgTok} go"
                : $"+escort/accept #{id} with={h}{orgTok}";
        }

        public static bool TryNormalizeDepartAtToken(string raw, out string normalized)
        {
            normalized = string.Empty;
            string s = Regex.Replace((raw ?? string.Empty).Trim().ToLowerInvariant(), @"\s+", " ");
            if (string.IsNullOrEmpty(s) || s == "now") return true;
            var mRel = RxDepartRelWindow.Match(s);
            if (mRel.Success)
            {
                if (!int.TryParse(mRel.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return false;
                string unit = mRel.Groups[2].Value;
                if ((unit == "h" && n >= 1 && n <= 24) || (unit == "m" && n >= 1 && n <= 1440))
                {
                    normalized = $"+{n}{unit}";
                    return true;
                }
                return false;
            }
            var mDaily = RxDepartDailyClock.Match(s);
            if (mDaily.Success)
            {
                int hh = int.Parse(mDaily.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                int mm = int.Parse(mDaily.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (hh <= 23 && mm <= 59)
                {
                    normalized = $"daily {mDaily.Groups[1].Value}:{mDaily.Groups[2].Value}";
                    return true;
                }
                return false;
            }
            var mClock = RxDepartClock.Match(s);
            if (mClock.Success)
            {
                int hh = int.Parse(mClock.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                int mm = int.Parse(mClock.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (hh <= 23 && mm <= 59)
                {
                    normalized = $"{mClock.Groups[1].Value}:{mClock.Groups[2].Value}";
                    return true;
                }
                return false;
            }
            return false;
        }

        public static bool TryNormalizeDepartUntilToken(string raw, out string normalized)
        {
            normalized = string.Empty;
            string s = (raw ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s)) return true;
            var mRel = RxDepartRelWindow.Match(s);
            if (!mRel.Success) return false;
            if (!int.TryParse(mRel.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return false;
            string unit = mRel.Groups[2].Value;
            if ((unit == "h" && n >= 1 && n <= 24) || (unit == "m" && n >= 1 && n <= 1440))
            {
                normalized = $"+{n}{unit}";
                return true;
            }
            return false;
        }

        /// <summary>
        /// Wave I / NT / OD: Formats a canonical `+ship/order` leg matching `crates/tacsim/src/port/orders.rs`
        /// (`buy`, `sell`, `depart` with `at=`/`until=`/`via=`/`throttle=`, `stop`, and `await tv`).
        /// </summary>
        public static string FormatSailingOrderLegCommand(
            string action,
            string goodSlug = null,
            int quantity = 1,
            string qtyMode = "count",
            int priceLimitMajor = 0,
            string shortPolicy = "partial",
            string destPortId = null,
            bool viaKirkwood = false,
            int awaitRigSlot = 0,
            int awaitUntilIcHours = 0,
            string departAt = null,
            string departUntil = null,
            int? throttlePermille = null)
        {
            int throttle = throttlePermille ?? MaxDepartThrottlePermille;
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (act == "stop") return "+ship/order stop";
            if (act == "await" || act == "await_tv")
            {
                string slotTok = (awaitRigSlot >= 1 && awaitRigSlot <= MaxBayRigSlots)
                    ? awaitRigSlot.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : "all";
                string untilTok = awaitUntilIcHours > 0
                    ? $" until={Math.Min(awaitUntilIcHours, MaxAwaitRigIcHours).ToString(System.Globalization.CultureInfo.InvariantCulture)}h"
                    : string.Empty;
                return $"+ship/order await tv {slotTok}{untilTok}";
            }
            if (act == "depart")
            {
                string port = (destPortId ?? string.Empty).Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(port)) return string.Empty;
                if (!TryNormalizeDepartAtToken(departAt, out string atTok)) return string.Empty;
                if (!TryNormalizeDepartUntilToken(departUntil, out string untilTok)) return string.Empty;
                if (throttle < MinDepartThrottlePermille || throttle > MaxDepartThrottlePermille)
                    return string.Empty;
                var dsb = new System.Text.StringBuilder(72);
                dsb.Append("+ship/order depart ").Append(port);
                if (!string.IsNullOrEmpty(atTok)) dsb.Append(" at=").Append(atTok);
                if (!string.IsNullOrEmpty(untilTok)) dsb.Append(" until=").Append(untilTok);
                if (viaKirkwood) dsb.Append(" via=kirkwood");
                if (throttle < MaxDepartThrottlePermille) dsb.Append(" throttle=").Append(throttle);
                return dsb.ToString();
            }
            if (act != "buy" && act != "sell") return string.Empty;

            string good = (goodSlug ?? string.Empty).Trim().ToLowerInvariant();
            if (good.StartsWith("tacsim:", StringComparison.Ordinal)) good = good.Substring(7);
            if (string.IsNullOrEmpty(good)) return string.Empty;

            string mode = (qtyMode ?? "count").Trim().ToLowerInvariant();
            bool isConsumable = good == "propellant" || good == "provisions";
            string qtyTok;
            if (act == "buy" && mode == "fill")
            {
                if (!isConsumable) return string.Empty;
                qtyTok = "fill";
            }
            else if (act == "sell" && mode == "all")
            {
                qtyTok = "all";
            }
            else
            {
                if (quantity <= 0) return string.Empty;
                qtyTok = quantity.ToString();
            }

            var sb = new System.Text.StringBuilder(64);
            sb.Append("+ship/order ").Append(act).Append(' ').Append(good).Append(' ').Append(qtyTok);
            if (priceLimitMajor > 0)
            {
                sb.Append(act == "buy" ? " max=" : " min=").Append(priceLimitMajor);
            }
            string sp = (shortPolicy ?? string.Empty).Trim().ToLowerInvariant();
            if (sp == "partial" || sp == "skip" || sp == "hold")
            {
                sb.Append(" short=").Append(sp);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Review B-64: Standing orders (`+ship/order`) refuse `GoodClass::Part` and `GoodClass::Kit`
        /// (`crates/tacsim/src/port/orders.rs:1256-1263`).
        /// </summary>
        public static bool IsStandingOrderEligibleGood(string goodSlug)
        {
            string good = (goodSlug ?? string.Empty).Trim().ToLowerInvariant();
            if (good.StartsWith("tacsim:", StringComparison.Ordinal)) good = good.Substring(7);
            if (string.IsNullOrEmpty(good)) return false;
            if (good.StartsWith("tacsim.part.", StringComparison.Ordinal) ||
                good.StartsWith("part.", StringComparison.Ordinal) ||
                good.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal) ||
                good.StartsWith("hull_kit.", StringComparison.Ordinal))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Wave I / Review B-64: Builds a full multi-leg trade loop (`[pre-depart] -> buy -> [refuel/stores] -> depart -> sell all`)
        /// from a Daily Bulletin Arbitrage plan with 5% buy ceiling &amp; 10% sell floor guards.
        /// </summary>
        /// <summary>
        /// The port that a new run must sail to before it can buy at <paramref name="buyPort"/>, or null when
        /// the orders already filed end there. A buy filed after them happens where they end, not where the
        /// ship is now.
        /// </summary>
        public static string DepartureToBuyPort(ParsedSailingPlan plan, string currentPort, string buyPort)
        {
            var legs = new List<TacSimTradeAndShipState.SailingOrderLegInput>();
            if (plan != null)
            {
                foreach (var o in plan.Orders)
                    legs.Add(new TacSimTradeAndShipState.SailingOrderLegInput
                    {
                        Summary = o.Summary,
                        PortLabel = o.PortLabel,
                        IsTerminal = o.IsTerminal
                    });
            }
            bool endsThere = string.Equals(
                TacSimTradeAndShipState.ResolveCanonicalVenuePortId(buyPort),
                TacSimTradeAndShipState.ResolveSailingPlanTerminalPortId(legs, currentPort),
                StringComparison.OrdinalIgnoreCase);
            return endsThere ? null : buyPort;
        }

        public static List<string> BuildArbitrageLoopCommands(
            string goodSlug,
            int quantity,
            long askUnitPriceMinor,
            string destPortId,
            long remoteUnitBidMinor,
            bool includeConsumableFill = false,
            bool viaKirkwood = false,
            string preDepartPortId = null,
            bool preDepartViaKirkwood = false)
        {
            var cmds = new List<string>(6);
            string good = (goodSlug ?? string.Empty).Trim().ToLowerInvariant();
            if (good.StartsWith("tacsim:", StringComparison.Ordinal)) good = good.Substring(7);
            string dest = (destPortId ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(good) || quantity <= 0 || string.IsNullOrEmpty(dest) || !IsStandingOrderEligibleGood(good))
                return cmds;

            int maxMajor = askUnitPriceMinor > 0 ? Math.Max(1, (int)Math.Ceiling((askUnitPriceMinor / 100.0) * 1.05)) : 0;
            int minMajor = remoteUnitBidMinor > 0 ? Math.Max(1, (int)Math.Floor((remoteUnitBidMinor / 100.0) * 0.90)) : 0;

            string preDepart = (preDepartPortId ?? string.Empty).Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(preDepart))
            {
                string preCmd = FormatSailingOrderLegCommand("depart", destPortId: preDepart, viaKirkwood: preDepartViaKirkwood);
                if (!string.IsNullOrEmpty(preCmd)) cmds.Add(preCmd);
            }
            // Review B-171: Use `short=hold` on buy legs so a 0-fill buy safely pauses the plan
            // instead of skipping straight to `depart` and deadheading empty (`executor.rs:2368-2388`).
            string buyCmd = FormatSailingOrderLegCommand("buy", good, quantity, "count", maxMajor, "hold");
            if (!string.IsNullOrEmpty(buyCmd)) cmds.Add(buyCmd);
            if (includeConsumableFill)
            {
                cmds.Add("+ship/order buy propellant fill short=partial");
                cmds.Add("+ship/order buy provisions fill short=partial");
            }
            string depCmd = FormatSailingOrderLegCommand("depart", destPortId: dest, viaKirkwood: viaKirkwood);
            if (!string.IsNullOrEmpty(depCmd)) cmds.Add(depCmd);
            string sellCmd = FormatSailingOrderLegCommand("sell", good, quantity, "all", minMajor, "partial");
            if (!string.IsNullOrEmpty(sellCmd)) cmds.Add(sellCmd);
            return cmds;
        }

        // ── Wave J: Core Shop (`+core`), License (`+license`) ──

        public static string BuildCoopRefitCommand(bool toProspector)
        {
            return toProspector ? "+coop/refit prospector" : "+coop/refit standard";
        }

        public static CoopDrydockReadiness EvaluateCoopDrydockReadiness(
            TacSimTradeAndShipState trade,
            TacSimBayFacts bay)
        {
            var res = new CoopDrydockReadiness();
            string cls = trade != null
                ? $"{trade.ShipHullClass} {trade.ShipUnitId}".Trim().ToLowerInvariant()
                : string.Empty;
            if (cls.Contains("dray_p") || cls.Contains("dray-p") || cls.Contains("prospector"))
                res.CurrentVariant = "prospector";
            else if (cls.Contains("dray"))
                res.CurrentVariant = "standard";
            else if (!string.IsNullOrEmpty(cls))
                res.CurrentVariant = "other";
            else
                res.CurrentVariant = "unknown";

            bool dockedOk = trade != null && !string.IsNullOrEmpty(trade.ShipDockedPort) && !trade.IsVoyageUnderWay;
            bool cargoOk = trade == null || QuestRefitHoldReadiness.Of(trade).CargoEmpty;
            bool bayOk = bay?.HasOpenOrder == false && bay.NeedsRepair == false;

            res.Checks.Add(new CoopDrydockCheck { Label = "Docked at Co-op Port", Ok = dockedOk, Detail = dockedOk ? "Ship berthed & stationary" : "Must be docked (not under way)" });
            res.Checks.Add(new CoopDrydockCheck { Label = "Cargo Hold Empty", Ok = cargoOk, Detail = cargoOk ? "0 t cargo (tank and stores stay aboard)" : $"{trade.HoldMassKg / 1000.0:0.0} t cargo must be cleared" });
            res.Checks.Add(new CoopDrydockCheck { Label = "Bay Clear & Sound", Ok = bayOk, Detail = bayOk ? "No open bay work or damage"
                : bay?.HasOpenOrder == true ? "Open bay order in progress"
                : bay?.NeedsRepair == true ? "Repair hull damage before refit"
                : "Whether she has open bay work or damage is unknown" });

            bool allOk = dockedOk && cargoOk && bayOk && res.CurrentVariant != "other";
            res.AllChecksGreen = allOk;
            res.CanRefitProspector = allOk && res.CurrentVariant != "prospector";
            res.CanRefitStandard = allOk && res.CurrentVariant != "standard";
            return res;
        }

        private static readonly Regex RxLicNone = new Regex(
            @"^You\s+hold\s+no\s+prospecting\s+license\.\s*(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxLicActive = new Regex(
            @"^Your\s+prospecting\s+license\s+from\s+the\s+([^,]+),\s*account\s+#([^:]+):\s*in\s+force\s+until\s+([^(]+?)\s*\((\d+)\s+IC\s+days\s+left\)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxLicGrace = new Regex(
            @"^Your\s+prospecting\s+license\s+from\s+the\s+([^,]+),\s*account\s+#([^:]+):\s*it\s+ended\s+at\s+([^;]+);\s*its\s+grace\s+runs\s+to\s+([^.]+)\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxLicLapsed = new Regex(
            @"^Your\s+license\s+lapsed\s+at\s+([^.]+)\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxLicSuspended = new Regex(
            @"^The\s+(.+?)\s+has\s+suspended\s+your\s+prospecting\s+license,\s*account\s+#([^.]+)\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxLicPreview = new Regex(
            @"^The\s+(.+?)\s+(?:licenses\s+you\s+to\s+prospect\s+at\s+its\s+sites\s+for|extends\s+your\s+license\s+by)\s+(\d+)\s+IC\s+days.*?(?:until|to)\s+([^,]+),\s+for\s+(.+?)\.(?:\s|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Review B-144: `ic_stamp` contains a colon (`05-12 08:30`), so match up to `: <fee> paid`.
        private static readonly Regex RxLicBought = new Regex(
            @"^The\s+(.+?)\s+(?:licenses\s+you\s+to\s+prospect\s+at\s+its\s+sites\s+until|extends\s+your\s+license\s+to)\s+(.+?):\s*([\d.,]+\s*cr)\s+paid",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxLicNoneFee = new Regex(
            @"([\d.,]+\s*cr)\s+for\s+(\d+)\s+IC\s+days",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static ParsedAccountStanding ParseAccountStandingLines(IReadOnlyList<string> rawLines)
        {
            var res = new ParsedAccountStanding();
            if (rawLines == null || rawLines.Count == 0) return res;

            for (int i = 0; i < rawLines.Count; i++)
            {
                string rawBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(rawBlock)) continue;
                string[] sublines = rawBlock.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int s = 0; s < sublines.Length; s++)
                {
                    string line = sublines[s].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    var am = RxLicActive.Match(line);
                    if (am.Success)
                    {
                        int.TryParse(am.Groups[4].Value, out int days);
                        res.HasLicense = true;
                        res.LicenseState = "active";
                        res.LicenseBadgeLabel = $"ACTIVE ({days}d left)";
                        res.LicenseIssuer = am.Groups[1].Value.Trim();
                        res.LicenseAccount = am.Groups[2].Value.Trim();
                        res.LicenseUntil = am.Groups[3].Value.Trim();
                        res.LicenseDaysLeft = days;
                        res.LicenseDetail = $"In force until {res.LicenseUntil} (Acct #{res.LicenseAccount})";
                        continue;
                    }

                    var gm = RxLicGrace.Match(line);
                    if (gm.Success)
                    {
                        res.HasLicense = true;
                        res.LicenseState = "grace";
                        res.LicenseBadgeLabel = "GRACE PERIOD";
                        res.LicenseIssuer = gm.Groups[1].Value.Trim();
                        res.LicenseAccount = gm.Groups[2].Value.Trim();
                        res.LicenseUntil = gm.Groups[4].Value.Trim();
                        res.LicenseDaysLeft = 0;
                        res.LicenseDetail = $"Ended {gm.Groups[3].Value.Trim()} · grace to {res.LicenseUntil}";
                        continue;
                    }

                    var lm = RxLicLapsed.Match(line);
                    if (lm.Success)
                    {
                        res.HasLicense = true;
                        res.LicenseState = "lapsed";
                        res.LicenseBadgeLabel = "LAPSED";
                        res.LicenseUntil = lm.Groups[1].Value.Trim();
                        res.LicenseDaysLeft = 0;
                        res.LicenseDetail = $"Lapsed at {res.LicenseUntil}";
                        continue;
                    }

                    var sm = RxLicSuspended.Match(line);
                    if (sm.Success)
                    {
                        res.HasLicense = true;
                        res.LicenseState = "suspended";
                        res.LicenseBadgeLabel = "SUSPENDED";
                        res.LicenseIssuer = sm.Groups[1].Value.Trim();
                        res.LicenseAccount = sm.Groups[2].Value.Trim();
                        res.LicenseDetail = $"Suspended by {res.LicenseIssuer} (Acct #{res.LicenseAccount})";
                        continue;
                    }

                    var nm = RxLicNone.Match(line);
                    if (nm.Success)
                    {
                        res.HasLicense = true;
                        res.LicenseState = "none";
                        res.LicenseBadgeLabel = "NO LICENSE";
                        res.LicenseIssuer = "Freeport Registry";
                        var feeM = RxLicNoneFee.Match(nm.Groups[1].Value);
                        res.LicenseFeeText = feeM.Success ? feeM.Groups[1].Value.Trim() : string.Empty;
                        res.LicenseDetail = feeM.Success
                            ? $"Unlicensed ({feeM.Groups[1].Value.Trim()} for {feeM.Groups[2].Value} IC days)"
                            : "No prospecting license held";
                        continue;
                    }

                    var pm = RxLicPreview.Match(line);
                    if (pm.Success)
                    {
                        res.HasLicense = true;
                        res.LicenseState = "preview";
                        res.LicenseFeeText = pm.Groups[4].Value.Trim();
                        res.LicenseUntil = pm.Groups[3].Value.Trim();
                        res.LicenseBadgeLabel = $"QUOTE {res.LicenseFeeText}";
                        res.LicenseDetail = $"{pm.Groups[2].Value} IC days until {res.LicenseUntil} for {res.LicenseFeeText}";
                        continue;
                    }

                    var bm = RxLicBought.Match(line);
                    if (bm.Success)
                    {
                        res.HasLicense = true;
                        res.LicenseState = "active";
                        res.LicenseBadgeLabel = "ACTIVE";
                        res.LicenseUntil = bm.Groups[2].Value.Trim();
                        res.LicenseFeeText = bm.Groups[3].Value.Trim();
                        res.LicenseDetail = $"Active until {res.LicenseUntil} ({res.LicenseFeeText} paid)";
                    }
                }
            }

            return res;
        }
    }

    public sealed class CoopDrydockCheck
    {
        public string Label = string.Empty;
        public bool Ok;
        public string Detail = string.Empty;
    }

    public sealed class CoopDrydockReadiness
    {
        public string CurrentVariant = "unknown";
        public bool CanRefitProspector;
        public bool CanRefitStandard;
        public bool AllChecksGreen;
        public List<CoopDrydockCheck> Checks { get; } = new List<CoopDrydockCheck>();
    }

    public sealed class ParsedAccountStanding
    {

        public bool HasLicense;
        public string LicenseState = string.Empty;
        public string LicenseBadgeLabel = string.Empty;
        public string LicenseIssuer = string.Empty;
        public string LicenseAccount = string.Empty;
        public string LicenseUntil = string.Empty;
        public int LicenseDaysLeft;
        public string LicenseFeeText = string.Empty;
        public string LicenseDetail = string.Empty;
    }

    // ── Wave K: Pilot Medical & Condition Strip ──

    public sealed class ParsedPilotCondition
    {
        public bool HasStatus;
        public string Severity = "fit";
        public string BadgeLabel = "FIT";
        public string LocationText = string.Empty;
        public string TreatmentPort = string.Empty;
        public bool InMedicalRoom;
        public bool WaitingForBed;
        public string TreatmentHoursText = string.Empty;
        public bool NeedsPortForTreatment;
        public string ExtractionPort = string.Empty;
        public string ExtractionHoursText = string.Empty;
        public bool CanRequestExtract;
        public string SummaryText = string.Empty;
    }

    public static class TacSimSortieParsers
    {
        private static readonly Regex RxCrewFitClear = new Regex(
            @"^Crew:\s*fit;\s*the\s+field\s+has\s+nothing\s+on\s+you\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCrewStatus = new Regex(
            @"^Crew:\s*(fit|injured|incapacitated),\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCrewTreatBegun = new Regex(
            @"^You\s+are\s+under\s+treatment\s+at\s+([^:]+):\s*(?:every\s+bed\s+in\s+its\s+medical\s+room\s+is\s+taken,\s*so\s+it\s+is\s+the\s+full\s+time,\s*)?fit\s+again\s+in\s+about\s+([^\s]+)\s+IC\s+h",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCrewFitAgain = new Regex(
            @"^Your\s+treatment\s+is\s+done:\s*you\s+are\s+fit\s+again\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCrewStranded = new Regex(
            @"^#(\d+)\s+cannot\s+bring\s+you\s+home:\s*you\s+are\s+stranded\s+on\s+([^.]+)\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCrewIncap = new Regex(
            @"^Your\s+([^\s]+)\s+is\s+gone\s+and\s+you\s+with\s+it,\s*for\s+now:\s*you\s+are\s+incapacitated\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCrewExtractTaken = new Regex(
            @"^Extraction\s+requested\.\s+A\s+recovery\s+service\s+will\s+lift\s+you\s+to\s+(.+?)\s+in\s+about\s+([^\s]+)\s+IC\s+h",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCrewExtracted = new Regex(
            @"^The\s+recovery\s+service\s+sets\s+you\s+down\s+at\s+([^.]+)\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxClauseExtract = new Regex(
            @"(?:extraction\s+to|pickup\s+after\s+your\s+ejection,\s*to)\s+(.+?)\s+in\s+about\s+([^\s]+)\s+IC\s+h",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxClauseTreat = new Regex(
            @"under\s+treatment\s+at\s+([^,]+?)(?:'s\s+medical\s+room)?(?:,\s*waiting\s+for\s+a\s+bed)?,\s*fit\s+again\s+in\s+about\s+([^\s]+)\s+IC\s+h",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static ParsedPilotCondition ParsePilotConditionLines(IReadOnlyList<string> rawLines)
        {
            var res = new ParsedPilotCondition();
            if (rawLines == null || rawLines.Count == 0) return res;

            for (int i = 0; i < rawLines.Count; i++)
            {
                string rawBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(rawBlock)) continue;
                string[] sublines = rawBlock.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int k = 0; k < sublines.Length; k++)
                {
                    string line = sublines[k].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    if (RxCrewFitClear.IsMatch(line) || RxCrewFitAgain.IsMatch(line))
                    {
                        res.HasStatus = true;
                        res.Severity = "fit";
                        res.BadgeLabel = "FIT";
                        res.LocationText = "Cleared for duty";
                        res.TreatmentPort = string.Empty;
                        res.TreatmentHoursText = string.Empty;
                        res.NeedsPortForTreatment = false;
                        res.ExtractionPort = string.Empty;
                        res.ExtractionHoursText = string.Empty;
                        res.CanRequestExtract = false;
                        res.SummaryText = line;
                        continue;
                    }

                    var sm = RxCrewStatus.Match(line);
                    if (sm.Success)
                    {
                        res.HasStatus = true;
                        string condWord = sm.Groups[1].Value.ToLowerInvariant();
                        string[] clauses = sm.Groups[2].Value.Split(';');
                        string loc = clauses.Length > 0 ? clauses[0].Trim() : string.Empty;
                        res.LocationText = loc;
                        res.SummaryText = line;

                        bool isStranded = loc.StartsWith("stranded on", StringComparison.OrdinalIgnoreCase);
                        bool isCaptured = loc.StartsWith("held aboard", StringComparison.OrdinalIgnoreCase);
                        bool isProcessing = loc.StartsWith("in processing", StringComparison.OrdinalIgnoreCase);

                        if (isCaptured) { res.Severity = "captured"; res.BadgeLabel = "HELD CAPTIVE"; }
                        else if (isProcessing) { res.Severity = "processing"; res.BadgeLabel = "PROCESSING"; }
                        else if (condWord == "incapacitated") { res.Severity = "incapacitated"; res.BadgeLabel = "INCAPACITATED"; }
                        else if (isStranded) { res.Severity = "stranded"; res.BadgeLabel = "STRANDED"; }
                        else if (condWord == "injured") { res.Severity = "injured"; res.BadgeLabel = "INJURED"; }
                        else { res.Severity = "fit"; res.BadgeLabel = "FIT"; }

                        res.TreatmentPort = string.Empty;
                        res.InMedicalRoom = false;
                        res.WaitingForBed = false;
                        res.TreatmentHoursText = string.Empty;
                        res.NeedsPortForTreatment = false;
                        res.ExtractionPort = string.Empty;
                        res.ExtractionHoursText = string.Empty;

                        for (int c = 1; c < clauses.Length; c++)
                        {
                            string cl = clauses[c].Trim();
                            var extM = RxClauseExtract.Match(cl);
                            if (extM.Success)
                            {
                                res.ExtractionPort = extM.Groups[1].Value.Trim();
                                res.ExtractionHoursText = $"{extM.Groups[2].Value.Trim()} IC h";
                                continue;
                            }
                            var trM = RxClauseTreat.Match(cl);
                            if (trM.Success)
                            {
                                res.TreatmentPort = trM.Groups[1].Value.Trim();
                                res.InMedicalRoom = cl.IndexOf("'s medical room", StringComparison.OrdinalIgnoreCase) >= 0;
                                res.WaitingForBed = cl.IndexOf("waiting for a bed", StringComparison.OrdinalIgnoreCase) >= 0;
                                res.TreatmentHoursText = $"{trM.Groups[2].Value.Trim()} IC h";
                                continue;
                            }
                            if (cl.IndexOf("treatment begins at the next port", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                res.NeedsPortForTreatment = true;
                            }
                        }
                        res.CanRequestExtract = (isStranded || condWord == "incapacitated") && !isCaptured && string.IsNullOrEmpty(res.ExtractionPort);
                        continue;
                    }

                    var tb = RxCrewTreatBegun.Match(line);
                    if (tb.Success)
                    {
                        res.HasStatus = true;
                        res.Severity = "injured";
                        res.BadgeLabel = "IN TREATMENT";
                        string rawPort = tb.Groups[1].Value.Trim();
                        res.InMedicalRoom = rawPort.IndexOf("'s medical room", StringComparison.OrdinalIgnoreCase) >= 0;
                        res.WaitingForBed = line.IndexOf("every bed in its medical room is taken", StringComparison.OrdinalIgnoreCase) >= 0;
                        res.TreatmentPort = rawPort.Replace("'s medical room", string.Empty).Trim();
                        res.TreatmentHoursText = $"{tb.Groups[2].Value.Trim()} IC h";
                        res.LocationText = $"At {res.TreatmentPort}";
                        res.NeedsPortForTreatment = false;
                        res.CanRequestExtract = false;
                        res.SummaryText = line;
                        continue;
                    }

                    var st = RxCrewStranded.Match(line);
                    if (st.Success)
                    {
                        res.HasStatus = true;
                        res.Severity = "stranded";
                        res.BadgeLabel = "STRANDED";
                        res.LocationText = $"Stranded on {st.Groups[2].Value.Trim()} in #{st.Groups[1].Value}";
                        res.CanRequestExtract = true;
                        res.SummaryText = line;
                        continue;
                    }

                    var inc = RxCrewIncap.Match(line);
                    if (inc.Success)
                    {
                        res.HasStatus = true;
                        res.Severity = "incapacitated";
                        res.BadgeLabel = "INCAPACITATED";
                        res.LocationText = $"Control section ({inc.Groups[1].Value}) destroyed";
                        res.CanRequestExtract = true;
                        res.SummaryText = line;
                        continue;
                    }

                    var ext = RxCrewExtractTaken.Match(line);
                    if (ext.Success)
                    {
                        res.HasStatus = true;
                        res.Severity = "stranded";
                        res.BadgeLabel = "EXTRACTING";
                        res.ExtractionPort = ext.Groups[1].Value.Trim();
                        res.ExtractionHoursText = $"{ext.Groups[2].Value.Trim()} IC h";
                        res.CanRequestExtract = false;
                        res.SummaryText = line;
                        continue;
                    }

                    var ed = RxCrewExtracted.Match(line);
                    if (ed.Success)
                    {
                        res.HasStatus = true;
                        res.Severity = "fit";
                        res.BadgeLabel = "EXTRACTED";
                        res.LocationText = $"At {ed.Groups[1].Value.Trim()}";
                        res.ExtractionPort = string.Empty;
                        res.ExtractionHoursText = string.Empty;
                        res.CanRequestExtract = false;
                        res.SummaryText = line;
                    }
                }
            }

            return res;
        }
    }

    // ── Wave M: Visual Mining Claims Portfolio (`+claim/list`, `+registry`) & Sounding Yield Classification ──

    public sealed class ParsedMiningClaim
    {
        public string Site = string.Empty;
        public string Block = string.Empty;
        public string UntilText = string.Empty;
        public int WorkedT;
        public int FloorT;
        public int WorkedPct;
        public bool CanRenew;
        public string PlotCommand = string.Empty;
        public string RenewCommand = string.Empty;
        public string ReleaseCommand = string.Empty;
    }

    public sealed class ParsedRegistryBlock
    {
        public string Block = string.Empty;
        public string StatusKind = string.Empty;
        public string HolderOrIssuer = string.Empty;
        public string DetailText = string.Empty;
        public bool Contestable;
        public string ContestCommand = string.Empty;
        public string ContestGoCommand = string.Empty;
    }

    public sealed class ParsedClaimsPortfolio
    {
        public bool HasData;
        public int ClaimsCount;
        public int ClaimsCap = 2;
        public bool NoClaims;
        public List<ParsedMiningClaim> Claims { get; } = new List<ParsedMiningClaim>();
        public string RegistryIssuer = string.Empty;
        public string RegistrySite = string.Empty;
        public string RegistryOpenSummary = string.Empty;
        public List<ParsedRegistryBlock> RegistryBlocks { get; } = new List<ParsedRegistryBlock>();
    }

    public static class TacSimClaimsParsers
    {
        private static readonly Regex RxClaimHead = new Regex(
            @"^Your\s+claims\s*\((\d+)\s+of\s+(\d+)\):$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxClaimNone = new Regex(
            @"^You\s+hold\s+no\s+claims\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxClaimRow = new Regex(
            @"^(.+?)\s+block\s+([A-P]):\s*term\s+to\s+([^;]+);\s*worked\s+(\d+)\s+of\s+(\d+)\s+t\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxRegHead = new Regex(
            @"^The\s+(.+?)'s\s+claims\s+at\s+([^:]+):$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxRegClaim = new Regex(
            @"^Block\s+([A-P]):\s*([^;]+);\s*term\s+to\s+([^;]+);\s*epoch\s+(\d+);\s*([^;]+);\s*first\s+reading\s+([^;]+);\s*worked\s+(\d+)\s+of\s+(\d+)\s+t;\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxRegLapsing = new Regex(
            @"^Block\s+([A-P]):\s*([^;]+);\s*term\s+ended\s+([^,]+),\s*lapsing\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxRegHeld = new Regex(
            @"^Block\s+([A-P]):\s*held\s+by\s+(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxRegPaper = new Regex(
            @"^Block\s+([A-P]):\s*the\s+(.+?)'s\s+paper,\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxRegTail = new Regex(
            @"^(\d+)\s+open,\s*(\d+)\s+commons,\s*unclaimed\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string ClassifySoundingYieldGrade(string text)
        {
            // Review B-202 / B-139: Empty, ".", barren, none, or depleted readings are "barren" (0.0x), never "trace".
            if (string.IsNullOrWhiteSpace(text)) return "barren";
            string s = text.Trim().ToLowerInvariant();
            if (s == "." || s == "—" || Regex.IsMatch(s, @"\b(barren|none|empty|depleted|exhausted|spent)\b")) return "barren";
            if (s == "*" || Regex.IsMatch(s, @"\b(rich|high|dense|bonanza|grade\s*3)\b")) return "rich";
            if (s == "+" || Regex.IsMatch(s, @"\b(fair|medium|moderate|good|pocket|vein|grade\s*2)\b")) return "fair";
            if (s == "-" || Regex.IsMatch(s, @"\b(lean|low|weak|grade\s*1)\b")) return "lean";
            return "trace";
        }

        // Review B-96: Map shipped ground site display names / location slugs to canonical `+ship/plan` venue keys.
        private static readonly Dictionary<string, string> GroundSiteVenueKeys =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "freeport commons", "commons" },
                { "freeport_commons", "commons" },
                { "commons", "commons" },
                { "kerwan floor", "kerwan" },
                { "kerwan_floor", "kerwan" },
                { "kerwan", "kerwan" },
                { "ahuna flank", "ahuna" },
                { "ahuna_flank", "ahuna" },
                { "ahuna", "ahuna" },
                { "juling shadow", "juling" },
                { "juling_shadow", "juling" },
                { "juling", "juling" },
                { "occator rim", "occator" },
                { "occator_rim", "occator" },
                { "occator", "occator" },
                { "rheasilvia commons", "rheasilvia" },
                { "rheasilvia_commons", "rheasilvia" },
                { "rheasilvia", "rheasilvia" },
                { "urvara reach", "urvara" },
                { "urvara_reach", "urvara" },
                { "urvara", "urvara" },
            };

        public static string ResolveGroundSiteVenueKey(string siteName)
        {
            string norm = (siteName ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(norm)) return string.Empty;
            if (GroundSiteVenueKeys.TryGetValue(norm, out string direct)) return direct;
            string slug = Regex.Replace(norm, @"\s+", "_");
            if (GroundSiteVenueKeys.TryGetValue(slug, out string bySlug)) return bySlug;
            int sep = norm.IndexOfAny(new[] { ' ', '_' });
            return sep > 0 ? norm.Substring(0, sep) : slug;
        }

        public static ParsedClaimsPortfolio ParseClaimsAndRegistryLines(IReadOnlyList<string> rawLines)
        {
            var res = new ParsedClaimsPortfolio();
            if (rawLines == null || rawLines.Count == 0) return res;
            var claimMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < rawLines.Count; i++)
            {
                string rawBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(rawBlock)) continue;
                string[] sublines = rawBlock.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int k = 0; k < sublines.Length; k++)
                {
                    string line = sublines[k].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    var ch = RxClaimHead.Match(line);
                    if (ch.Success)
                    {
                        res.HasData = true;
                        res.NoClaims = false;
                        int.TryParse(ch.Groups[1].Value, out res.ClaimsCount);
                        int.TryParse(ch.Groups[2].Value, out int cap);
                        res.ClaimsCap = Math.Max(1, cap);
                        continue;
                    }

                    if (RxClaimNone.IsMatch(line))
                    {
                        res.HasData = true;
                        res.NoClaims = true;
                        res.ClaimsCount = 0;
                        res.Claims.Clear();
                        claimMap.Clear();
                        continue;
                    }

                    var cr = RxClaimRow.Match(line);
                    if (cr.Success)
                    {
                        res.HasData = true;
                        res.NoClaims = false;
                        string site = cr.Groups[1].Value.Trim();
                        string blk = cr.Groups[2].Value.ToUpperInvariant();
                        int.TryParse(cr.Groups[4].Value, out int worked);
                        int.TryParse(cr.Groups[5].Value, out int floor);
                        floor = Math.Max(1, floor);
                        string slug = Regex.Replace(site.ToLowerInvariant(), @"\s+", "_");
                        string venueKey = ResolveGroundSiteVenueKey(site);
                        var item = new ParsedMiningClaim
                        {
                            Site = site,
                            Block = blk,
                            UntilText = cr.Groups[3].Value.Trim(),
                            WorkedT = worked,
                            FloorT = floor,
                            WorkedPct = Math.Max(0, Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt(worked * 100.0 / floor))),
                            CanRenew = worked >= floor,
                            PlotCommand = $"+ship/plan {venueKey}",
                            RenewCommand = $"+claim/renew {slug} {blk} go",
                            // Review B-87: Confirmed release requires trailing `go` (`crates/tacsim/src/port/claims.rs:114-126`).
                            ReleaseCommand = $"+claim/release {slug} {blk} go"
                        };
                        string key = $"{site}:{blk}";
                        if (claimMap.TryGetValue(key, out int idx)) res.Claims[idx] = item;
                        else { claimMap[key] = res.Claims.Count; res.Claims.Add(item); }
                        continue;
                    }

                    var rh = RxRegHead.Match(line);
                    if (rh.Success)
                    {
                        res.HasData = true;
                        res.RegistryIssuer = rh.Groups[1].Value.Trim();
                        res.RegistrySite = rh.Groups[2].Value.Trim();
                        res.RegistryBlocks.Clear();
                        continue;
                    }

                    var rc = RxRegClaim.Match(line);
                    if (rc.Success)
                    {
                        res.HasData = true;
                        string blk = rc.Groups[1].Value.ToUpperInvariant();
                        string contestRaw = rc.Groups[9].Value.Trim();
                        bool contestable = !Regex.IsMatch(contestRaw, @"\b(?:closed|shut|past|uncontestable)\b", RegexOptions.IgnoreCase);
                        res.RegistryBlocks.Add(new ParsedRegistryBlock
                        {
                            Block = blk,
                            StatusKind = "player",
                            HolderOrIssuer = rc.Groups[2].Value.Trim(),
                            DetailText = $"{rc.Groups[5].Value.Trim()} · to {rc.Groups[3].Value.Trim()} · {rc.Groups[7].Value}/{rc.Groups[8].Value}t · {contestRaw}",
                            Contestable = contestable,
                            ContestCommand = $"+claim/contest {blk}",
                            ContestGoCommand = $"+claim/contest {blk} go"
                        });
                        continue;
                    }

                    var rl = RxRegLapsing.Match(line);
                    if (rl.Success)
                    {
                        res.HasData = true;
                        res.RegistryBlocks.Add(new ParsedRegistryBlock
                        {
                            Block = rl.Groups[1].Value.ToUpperInvariant(),
                            StatusKind = "lapsing",
                            HolderOrIssuer = rl.Groups[2].Value.Trim(),
                            DetailText = $"Term ended {rl.Groups[3].Value.Trim()} (lapsing)"
                        });
                        continue;
                    }

                    var ro = RxRegHeld.Match(line);
                    if (ro.Success)
                    {
                        res.HasData = true;
                        res.RegistryBlocks.Add(new ParsedRegistryBlock
                        {
                            Block = ro.Groups[1].Value.ToUpperInvariant(),
                            StatusKind = "org",
                            HolderOrIssuer = ro.Groups[2].Value.Trim(),
                            DetailText = $"Held by {ro.Groups[2].Value.Trim()}"
                        });
                        continue;
                    }

                    var rp = RxRegPaper.Match(line);
                    if (rp.Success)
                    {
                        res.HasData = true;
                        res.RegistryBlocks.Add(new ParsedRegistryBlock
                        {
                            Block = rp.Groups[1].Value.ToUpperInvariant(),
                            StatusKind = "paper",
                            HolderOrIssuer = rp.Groups[2].Value.Trim(),
                            DetailText = $"{rp.Groups[2].Value.Trim()} paper ({rp.Groups[3].Value.Trim()})"
                        });
                        continue;
                    }

                    var rt = RxRegTail.Match(line);
                    if (rt.Success)
                    {
                        res.HasData = true;
                        res.RegistryOpenSummary = $"{rt.Groups[1].Value} open · {rt.Groups[2].Value} commons";
                    }
                    else if (line.Equals("No block is under claim.", StringComparison.OrdinalIgnoreCase))
                    {
                        res.HasData = true;
                        res.RegistryOpenSummary = "No block under claim";
                    }
                }
            }

            if (res.Claims.Count > res.ClaimsCount) res.ClaimsCount = res.Claims.Count;
            return res;
        }
    }

    // ── Wave NL: Public Market Depth Order-Book Ladder (`order_depth` of `port.finance`) ────

    public sealed class ParsedMarketDepthLevel
    {
        public string PriceText;
        public long PriceMinor;
        public int Quantity;
        public int CumulativeQty;
        public int SharePct;
    }

    public sealed class ParsedMarketDepthBook
    {
        public bool HasData;
        public string GoodCode = string.Empty;
        public string Venue = string.Empty;
        public string LastTradeText = "—";
        public string BandLoText = "—";
        public string BandHiText = "—";
        public int WindowDays = 7;
        public string VolumeText = "—";
        /// <summary>Offers that are sold only whole. They are in no level.</summary>
        public int WholeLots;
        public int TotalDepthQty;
        public long WeightedAvgMinor;
        public readonly List<ParsedMarketDepthLevel> Levels = new List<ParsedMarketDepthLevel>();
        /// <summary>What buyers take and can pay for now.</summary>
        public readonly List<ParsedMarketDepthLevel> Bids = new List<ParsedMarketDepthLevel>();
    }

    public static partial class TacSimEconomyParsers
    {
        // ── Wave NV: Complete 28-Recipe Works & 17-Hull Shipyard Catalog, BoM Quote, Commission & Refining Chains ──

        public enum IndustryCatalogCategory
        {
            Refining = 0,
            Munitions = 1,
            Parts = 2,
            Modules = 3,
            LightYard = 4,
            HeavyYard = 5,
            Chains = 6,
            Drydock = 7
        }

        public sealed class IndustryCatalogEntry
        {
            public string Id;
            public string Label;
            public string InputsSummary;
            public string OutputSummary;
            public IndustryCatalogCategory Category;
            public int WorkUnits;
            public bool HeavyYardOnly;
            public bool IsYard;
        }

        public sealed class OreRefiningChainStage
        {
            public string StageLabel;
            public string RecipeId;
            public string GoodSlug;
            public double YieldTonnes;
            public long ValueMinor;
            public long UpliftVsRawMinor;
            public string BestPortName;
            public bool IsLiveBulletin;
        }

        public sealed class OreRefiningChainSummary
        {
            public string OreSlug;
            public string OreLabel;
            public int BatchOreTonnes;
            public string PrimaryRecipeId;
            public int HeldOreTonnes;
            public int CraftableBatches;
            public long RawBatchMinor;
            public OreRefiningChainStage BestStage;
            public List<OreRefiningChainStage> Stages = new List<OreRefiningChainStage>();
        }

        /// <summary>One recipe as the desks show it. A works recipe says what it makes, and a hull recipe says where it is built.</summary>
        private static IndustryCatalogEntry CatalogEntry(Ref.Recipe recipe)
        {
            bool works = recipe.Shop == "works";
            bool heavy = recipe.Shop == "heavy_yard";
            bool part = recipe.Output.StartsWith("tacsim.part.", StringComparison.Ordinal);
            return new IndustryCatalogEntry
            {
                Id = recipe.Id,
                Label = recipe.Label,
                InputsSummary = string.Join(" + ", Array.ConvertAll(recipe.Inputs, input => $"{input.Qty} {input.Good}")),
                OutputSummary = heavy ? "Stickney Heavy Yard"
                    : !works ? "Ceres & Stickney Yards"
                    : part ? $"{recipe.OutputQty} × {recipe.Label}" : $"{recipe.OutputQty} {recipe.Output}",
                Category = heavy ? IndustryCatalogCategory.HeavyYard
                    : !works ? IndustryCatalogCategory.LightYard
                    : recipe.Output.StartsWith("tacsim.part.core.", StringComparison.Ordinal) ? IndustryCatalogCategory.Modules
                    : part ? IndustryCatalogCategory.Parts
                    : Ref.At("goods", recipe.Output, "rounds_per_unit").IsNull ? IndustryCatalogCategory.Refining : IndustryCatalogCategory.Munitions,
                WorkUnits = recipe.WorkUnits,
                HeavyYardOnly = heavy,
                IsYard = !works
            };
        }

        private static IndustryCatalogEntry[] CatalogOf(params string[] shops)
        {
            var entries = new List<IndustryCatalogEntry>();
            foreach (string shop in shops) entries.AddRange(Ref.RecipesOf(shop).ConvertAll(CatalogEntry));
            return entries.ToArray();
        }

        /// <summary>Every works recipe.</summary>
        public static readonly IndustryCatalogEntry[] WorksCatalog = CatalogOf("works");

        /// <summary>Wave NV: every hull recipe, the light yards' first.</summary>
        public static readonly IndustryCatalogEntry[] YardCatalog = CatalogOf("yard", "heavy_yard");

        public static List<IndustryCatalogEntry> GetIndustryCatalogEntries(IndustryCatalogCategory category)
        {
            var list = new List<IndustryCatalogEntry>();
            if (category == IndustryCatalogCategory.LightYard || category == IndustryCatalogCategory.HeavyYard)
            {
                for (int i = 0; i < YardCatalog.Length; i++)
                {
                    if (YardCatalog[i].Category == category) list.Add(YardCatalog[i]);
                }
            }
            else if (category != IndustryCatalogCategory.Chains)
            {
                for (int i = 0; i < WorksCatalog.Length; i++)
                {
                    if (WorksCatalog[i].Category == category) list.Add(WorksCatalog[i]);
                }
            }
            return list;
        }

        private static (long minor, string portName, bool isLive) ResolveChainUnitSell(
            string slug,
            TacSimTradeAndShipState trade)
        {
            long bestMinor = 0L;
            string bestPort = "Corridor Ref";
            bool isLive = false;
            if (trade != null)
            {
                var quotes = trade.GetBulletinQuotesForGood(slug);
                if (quotes != null)
                {
                    for (int i = 0; i < quotes.Count; i++)
                    {
                        var q = quotes[i];
                        if (q == null || !q.BestBidMinor.HasValue || q.BestBidMinor.Value <= 0L) continue;
                        if (q.BestBidMinor.Value > bestMinor)
                        {
                            bestMinor = q.BestBidMinor.Value;
                            bestPort = !string.IsNullOrEmpty(q.PortName) ? q.PortName : q.PortId;
                            isLive = true;
                        }
                    }
                }
                if (trade.Listings != null)
                {
                    for (int i = 0; i < trade.Listings.Count; i++)
                    {
                        var l = trade.Listings[i];
                        if (l == null || !l.IsWantedBid || l.Quantity <= 0 || l.UnitPriceMinor <= 0L) continue;
                        string rawG = !string.IsNullOrEmpty(l.GoodCode) ? l.GoodCode : (l.ItemName ?? string.Empty);
                        string g = rawG.Trim().ToLowerInvariant().Replace(" ", "_");
                        if (g.StartsWith("tacsim:", StringComparison.Ordinal))
                            g = g.Substring("tacsim:".Length);
                        if (string.Equals(g, slug, StringComparison.OrdinalIgnoreCase) && l.UnitPriceMinor > bestMinor)
                        {
                            bestMinor = l.UnitPriceMinor;
                            bestPort = HereName(trade, "Local Port");
                            isLive = true;
                        }
                    }
                }
            }
            if (bestMinor > 0L) return (bestMinor, bestPort, isLive);
            // No live bid: the best that a house posts while no bulletin is read, and else the catalog's price, which names no port.
            string port = string.Empty;
            var posted = trade != null && trade.HasMarketBulletin ? null : Ref.BestPostedBid(slug, 1, out port);
            return posted != null ? (posted.PriceMinor, Ref.PortName(port), false) : (Ref.GoodPrice(slug), "Corridor Ref", false);
        }

        public static List<OreRefiningChainSummary> EvaluateOreRefiningChains(TacSimTradeAndShipState trade)
        {
            var metals = Ref.RecipeOf("metals");
            var alloys = Ref.RecipeOf("structural_alloys");
            var volatiles = Ref.RecipeOf("volatiles");
            var carbon = Ref.RecipeOf("carbon_feedstock");
            var defs = new (string oreSlug, string oreLabel, int batchT, string primaryId, (string stageLbl, string recId, string slug, double yieldT)[] steps)[]
            {
                (
                    "metal_ore", "Metal Ore", metals.Inputs[0].Qty, "metals",
                    new[]
                    {
                        ("Milled Metals", "metals", "metals", (double)metals.OutputQty),
                        ("Smelted Alloys", "structural_alloys", "structural_alloys", metals.OutputQty * alloys.OutputQty / (double)alloys.Inputs[0].Qty)
                    }
                ),
                ("ice_ore", "Ice Ore", volatiles.Inputs[0].Qty, "volatiles", new[] { ("Milled Volatiles", "volatiles", "volatiles", (double)volatiles.OutputQty) }),
                ("carbon_ore", "Carbon Ore", carbon.Inputs[0].Qty, "carbon_feedstock", new[] { ("Pressed Carbon", "carbon_feedstock", "carbon_feedstock", (double)carbon.OutputQty) })
            };

            var outList = new List<OreRefiningChainSummary>(defs.Length);
            for (int i = 0; i < defs.Length; i++)
            {
                var d = defs[i];
                var rawQ = ResolveChainUnitSell(d.oreSlug, trade);
                long rawVal = (long)Math.Round(d.batchT * (double)rawQ.minor, MidpointRounding.AwayFromZero);
                var rawStage = new OreRefiningChainStage
                {
                    StageLabel = "Raw Ore",
                    RecipeId = null,
                    GoodSlug = d.oreSlug,
                    YieldTonnes = d.batchT,
                    ValueMinor = rawVal,
                    UpliftVsRawMinor = 0L,
                    BestPortName = rawQ.portName,
                    IsLiveBulletin = rawQ.isLive
                };
                var summary = new OreRefiningChainSummary
                {
                    OreSlug = d.oreSlug,
                    OreLabel = d.oreLabel,
                    BatchOreTonnes = d.batchT,
                    PrimaryRecipeId = d.primaryId,
                    RawBatchMinor = rawVal,
                    BestStage = rawStage
                };
                summary.Stages.Add(rawStage);

                for (int s = 0; s < d.steps.Length; s++)
                {
                    var step = d.steps[s];
                    var q = ResolveChainUnitSell(step.slug, trade);
                    long val = (long)Math.Round(step.yieldT * (double)q.minor, MidpointRounding.AwayFromZero);
                    var stage = new OreRefiningChainStage
                    {
                        StageLabel = step.stageLbl,
                        RecipeId = step.recId,
                        GoodSlug = step.slug,
                        YieldTonnes = step.yieldT,
                        ValueMinor = val,
                        UpliftVsRawMinor = val - rawVal,
                        BestPortName = q.portName,
                        IsLiveBulletin = q.isLive
                    };
                    summary.Stages.Add(stage);
                    if (stage.ValueMinor > summary.BestStage.ValueMinor)
                        summary.BestStage = stage;
                }

                int held = trade != null ? Math.Max(0, trade.GetHoldCommodityQuantity(d.oreSlug)) : 0;
                summary.HeldOreTonnes = held;
                summary.CraftableBatches = Math.Min(99, held / Math.Max(1, d.batchT));
                outList.Add(summary);
            }
            return outList;
        }

        // ── Wave OA: Salvage Claims Desk, Legal Recovery Actions, Retrieval Posting & Restored Hull Dealership ──

        private static string NormalizeSalvageHullRef(string raw)
        {
            string clean = (raw ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean)) return string.Empty;
            bool allDigits = true;
            for (int i = 0; i < clean.Length; i++)
            {
                if (!char.IsDigit(clean[i])) { allDigits = false; break; }
            }
            return allDigits ? $"#{clean}" : clean;
        }

        public static string FormatSalvageContestCommand(string hullRef, string ground, bool confirm)
        {
            string r = NormalizeSalvageHullRef(hullRef);
            if (string.IsNullOrEmpty(r)) return string.Empty;
            string g = (ground ?? string.Empty).Trim().ToLowerInvariant();
            string suffix = (g == "recovery" || g == "procedure" || g == "right") ? $"={g}" : string.Empty;
            return confirm ? $"+salvage/contest {r}{suffix} go" : $"+salvage/contest {r}{suffix}";
        }

        public static string FormatSalvageInspectCommand(string hullRef)
        {
            string r = NormalizeSalvageHullRef(hullRef);
            return string.IsNullOrEmpty(r) ? string.Empty : $"+salvage/inspect {r}";
        }

        public static string FormatSalvageReportCommand(string hullRef, string recipient, bool confirm)
        {
            string r = NormalizeSalvageHullRef(hullRef);
            string who = (recipient ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(r) || string.IsNullOrEmpty(who)) return string.Empty;
            return confirm ? $"+salvage/report {r}={who} go" : $"+salvage/report {r}={who}";
        }

        public static string FormatSalvageRegistryLogCommand(string site, string filter = "")
        {
            string s = (site ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(s)) return string.Empty;
            string f = (filter ?? string.Empty).Trim();
            return string.IsNullOrEmpty(f) ? $"+salvage/report {s} registry" : $"+salvage/report {s}={f} registry";
        }

        public static string FormatSalvageAuthorizeCommand(string targetRef, string who, long? untilSec, bool confirm)
        {
            string t = (targetRef ?? string.Empty).Trim();
            string w = (who ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(t) || string.IsNullOrEmpty(w)) return string.Empty;
            string normTarget = NormalizeSalvageHullRef(t);
            string untilPart = untilSec.HasValue && untilSec.Value > 0L ? $" until={untilSec.Value}" : string.Empty;
            return confirm
                ? $"+salvage/authorize {normTarget}={w}{untilPart} go"
                : $"+salvage/authorize {normTarget}={w}{untilPart}";
        }

        public static string FormatSalvageAskConsentCommand(string siteBlock, bool confirm)
        {
            string sb = (siteBlock ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(sb) || !sb.Contains("/")) return string.Empty;
            return confirm ? $"+salvage/ask {sb} go" : $"+salvage/ask {sb}";
        }

        public static string FormatSalvageRefuseConsentCommand(string siteBlock, string who, bool confirm)
        {
            string sb = (siteBlock ?? string.Empty).Trim();
            string w = (who ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(sb) || !sb.Contains("/") || string.IsNullOrEmpty(w)) return string.Empty;
            return confirm ? $"+salvage/refuse {sb}={w} go" : $"+salvage/refuse {sb}={w}";
        }

        public static string FormatSalvageRetrieveCommand(string hullRef, string destPort, int? feeCredits, bool confirm)
        {
            string r = NormalizeSalvageHullRef(hullRef);
            if (string.IsNullOrEmpty(r)) return string.Empty;
            string p = (destPort ?? string.Empty).Trim();
            string head = string.IsNullOrEmpty(p) ? r : $"{r}={p}";
            string feePart = feeCredits.HasValue && feeCredits.Value > 0 ? $" fee={feeCredits.Value}" : string.Empty;
            return confirm ? $"+salvage/retrieve {head}{feePart} go" : $"+salvage/retrieve {head}{feePart}";
        }

        // ── Wave OB: Surface Mining Depth, Stealth Sounding, Route Plan Builder, Mind-Sealed Launch, Field Recovery & Claim Contestation ──

        private static int NormalizeRigSlot(int slot) => slot >= 1 ? slot : 1;

        public static string FormatSurfaceQuietSoundCommand(int rigSlot, bool confirm)
        {
            int n = NormalizeRigSlot(rigSlot);
            return confirm ? $"+tv/{n} sound quiet go" : $"+tv/{n} sound quiet";
        }

        public static string FormatSurfaceQuietAlertsCommand(bool mute) => mute ? "+tv/quiet on" : "+tv/quiet off";

        public static string FormatSurfaceTargetedMineCommand(int rigSlot, string family, int? cycles, bool confirm)
        {
            int n = NormalizeRigSlot(rigSlot);
            var parts = new List<string>(4) { $"+tv/{n} mine" };
            string fam = Regex.Replace((family ?? string.Empty).Trim().ToLowerInvariant(), @"[^a-z0-9_]", string.Empty);
            if (!string.IsNullOrEmpty(fam) && fam != "auto" && fam != "all") parts.Add(fam);
            if (cycles.HasValue) parts.Add(Math.Max(1, Math.Min(8, cycles.Value)).ToString(CultureInfo.InvariantCulture));
            if (confirm) parts.Add("go");
            return string.Join(" ", parts);
        }

        public static string FormatSurfaceRoutePlanCommand(int rigSlot, IReadOnlyList<string> targets, string family, bool confirm)
        {
            if (targets == null || targets.Count == 0) return string.Empty;
            int n = NormalizeRigSlot(rigSlot);
            var clean = new List<string>(targets.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < targets.Count; i++)
            {
                // One field name in the list would make the server refuse all of it.
                string tok = (targets[i] ?? string.Empty).Trim().ToUpperInvariant();
                if (TacSim.Surface.SurfaceMiningController.IsValidSurfacePlanAddress(tok) && seen.Add(tok)) clean.Add(tok);
            }
            if (clean.Count == 0) return string.Empty;
            var parts = new List<string>(4) { $"+tv/{n} plan", string.Join(",", clean) };
            string fam = Regex.Replace((family ?? string.Empty).Trim().ToLowerInvariant(), @"[^a-z0-9_]", string.Empty);
            if (!string.IsNullOrEmpty(fam) && fam != "auto" && fam != "all") parts.Add($"family={fam}");
            if (confirm) parts.Add("go");
            return string.Join(" ", parts);
        }

        public static string FormatSurfacePlanShowCommand(int rigSlot) => $"+tv/{NormalizeRigSlot(rigSlot)} plan show";

        public static string FormatSurfaceMindLaunchCommand(int rigSlot, string mindRef, string orgName, bool confirm)
        {
            int n = NormalizeRigSlot(rigSlot);
            // The organization holds the license of the mind, so without a mind the server takes none.
            if (string.IsNullOrWhiteSpace(mindRef)) return $"+tv/{n} launch{(confirm ? " go" : string.Empty)}";
            return FormatTvLaunchMindCommand(n, mindRef, orgName, confirm);
        }

        public static string FormatSurfacePostureCommand(int rigSlot, string posture)
        {
            int n = NormalizeRigSlot(rigSlot);
            string p = (posture ?? string.Empty).Trim().ToLowerInvariant();
            if (p == "return" || p == "guard" || p == "hold") return $"+tv/{n} posture {p}";
            return $"+tv/{n} posture";
        }

        public static string FormatSurfacePermissionsCommand(int rigSlot, bool confirm)
        {
            int n = NormalizeRigSlot(rigSlot);
            return confirm ? $"+tv/{n}/permissions go" : $"+tv/{n}/permissions";
        }

        public static string FormatSurfaceForgetCommand(string siteOrBody, bool confirm)
        {
            string clean = (siteOrBody ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean)) return string.Empty;
            return confirm ? $"+tv/forget {clean} go" : $"+tv/forget {clean}";
        }

        public static string FormatSurfaceFieldRecoveryCommand(int rigSlot, string action, string targetRef, bool confirm)
        {
            int n = NormalizeRigSlot(rigSlot);
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (act != "tow" && act != "release" && act != "load" && act != "pickup" && act != "scrap")
                return string.Empty;
            string rawT = (targetRef ?? string.Empty).Trim();
            var parts = new List<string>(3) { $"+tv/{n} {act}" };
            if (act == "tow" && !string.IsNullOrEmpty(rawT))
            {
                parts.Add(NormalizeSalvageHullRef(rawT));
            }
            else if ((act == "pickup" || act == "scrap") && !string.IsNullOrEmpty(rawT))
            {
                string digits = rawT.TrimStart('#');
                bool allDigits = digits.Length > 0;
                for (int i = 0; i < digits.Length; i++) { if (!char.IsDigit(digits[i])) { allDigits = false; break; } }
                if (allDigits) parts.Add(digits);
            }
            if (confirm) parts.Add("go");
            return string.Join(" ", parts);
        }

        public static string FormatClaimContestCommand(string block, bool confirm)
        {
            string clean = Regex.Replace((block ?? string.Empty).Trim().ToUpperInvariant(), @"[^A-P]", string.Empty);
            if (clean.Length != 1) return string.Empty;
            return confirm ? $"+claim/contest {clean} go" : $"+claim/contest {clean}";
        }

        // ── Wave OE: Org Treasury, Escrow Holds, Recurring Obligations & Bilateral Contracts Governance ──

        private static readonly Regex RxTreasuryAccountRow = new Regex(
            @"^#(\d+)\s+(.+?)\s+([A-Za-z0-9_.:-]+)\s+=\s+(.+?)\s+\[([^\]]+)\](\s+\(approval rule\))?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxTreasuryApprovalRow = new Regex(
            @"^#(\d+)\s+[—-]\s+requested\s+by\s+(.+?),\s+(\d+)\s+approval\(s\)\s+so\s+far,\s+account\(s\)\s+(.+?)(?:\s+\(yours\))?(?:\s+\[approved\])?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxTreasuryHoldRow = new Regex(
            @"^#(\d+)\s+(#\d+|an\s+account)\s+(.+?)\s+\[(held|captured|released|expired)\]$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxTreasuryObligationRow = new Regex(
            @"^#(\d+)\s+(#\d+|an\s+account)\s+(?:→|->)\s+(#\d+|an\s+account)\s+(.+?)\s+\[([^\]]+)\]$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxTreasuryContractRow = new Regex(
            @"^#(\d+)\s+""([^""]+)""\s+[—-]\s+(.+?)(?:\s+\((\d+)\s+part(?:y|ies)\))?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxTreasuryEmptyOrNotice = new Regex(
            @"^(?:No accounts\.|No approval requests await you\.|No holds\.|No obligations\.|No contracts\.|Account #\d+|Approval #\d+|Request #\d+|Hold #\d+|Obligation #\d+|Contract #\d+|Approval required: request #\d+|Approved request #\d+|Denied request #\d+|Paid\b|Transferred\b|Released\b|Captured\b|\(store \[ECONOMY FROZEN\]\))",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>The end of a list that was cut (`emit_list` in `crates/mush-economy/src/commands.rs`). It names no list.</summary>
        private static readonly Regex RxTreasuryCut = new Regex(@"^\((\d+) more\)$", RegexOptions.Compiled);

        private static readonly Regex RxTreasuryForPrincipal = new Regex(
            @"^(?:#\d+|org:[A-Za-z0-9_.-]+|sys:[A-Za-z0-9_.-]+)$",
            RegexOptions.Compiled);

        private static readonly Regex RxTreasuryExpiresToken = new Regex(
            @"^(?:ic:)?[1-9]\d*$",
            RegexOptions.Compiled);

        private static readonly Regex RxTreasuryApprovalTagStrip = new Regex(
            @"\s*\(yours\)|\s*\[approved\]",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// Converts player-entered whole/decimal credits to exact integer minor units (centicredits)
        /// expected by `mush-economy::commands::parse_amount`.
        /// </summary>
        public static long CreditsToMinorInt(decimal credits)
        {
            if (credits <= 0m) return 0L;
            return (long)Math.Round(credits * 100m, MidpointRounding.AwayFromZero);
        }

        private static string NormalizePositiveNumericId(string raw)
        {
            string digits = (raw ?? string.Empty).Trim().TrimStart('#');
            if (string.IsNullOrEmpty(digits)) return string.Empty;
            for (int i = 0; i < digits.Length; i++)
            {
                if (!char.IsDigit(digits[i])) return string.Empty;
            }
            return ulong.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong val) && val > 0UL
                ? digits
                : string.Empty;
        }

        public static string FormatAccountListCommand() => "@account/list";

        public static string FormatAccountShowCommand(string accountId)
        {
            string id = NormalizePositiveNumericId(accountId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@account/show #{id}";
        }

        public static string FormatEconPayCommand(string fromAccountId, string toAccountId, decimal credits, string assetObjId = null)
        {
            string from = NormalizePositiveNumericId(fromAccountId);
            string to = NormalizePositiveNumericId(toAccountId);
            long minor = CreditsToMinorInt(credits);
            if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || minor <= 0L)
                return string.Empty;
            string cmd = $"@econ/pay #{from}=#{to} {minor.ToString(CultureInfo.InvariantCulture)}";
            string asset = NormalizePositiveNumericId(assetObjId);
            if (!string.IsNullOrEmpty(asset))
                cmd += $" asset=#{asset}";
            return cmd;
        }

        public static string FormatEconHistoryCommand(string accountId, int count = 0)
        {
            string id = NormalizePositiveNumericId(accountId);
            if (string.IsNullOrEmpty(id)) return string.Empty;
            if (count > 0)
            {
                int clamped = Math.Max(1, Math.Min(20, count));
                return $"@econ/history #{id} {clamped.ToString(CultureInfo.InvariantCulture)}";
            }
            return $"@econ/history #{id}";
        }

        public static string FormatEconApprovalsCommand() => "@econ/approvals";

        public static string FormatEconApprovalDecisionCommand(string requestId, bool approve)
        {
            string id = NormalizePositiveNumericId(requestId);
            if (string.IsNullOrEmpty(id)) return string.Empty;
            return approve ? $"@econ/approve #{id}" : $"@econ/deny #{id}";
        }

        public static string FormatHoldListCommand(string accountId = null)
        {
            string id = NormalizePositiveNumericId(accountId);
            return string.IsNullOrEmpty(id) ? "@hold/list" : $"@hold/list account=#{id}";
        }

        public static string FormatHoldShowCommand(string holdId)
        {
            string id = NormalizePositiveNumericId(holdId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@hold/show #{id}";
        }

        public static string FormatHoldPlaceCommand(
            string accountId,
            decimal credits,
            string forPrincipal = null,
            string expiresToken = null,
            string reason = null)
        {
            string id = NormalizePositiveNumericId(accountId);
            long minor = CreditsToMinorInt(credits);
            if (string.IsNullOrEmpty(id) || minor <= 0L)
                return string.Empty;
            string cmd = $"@hold/place #{id}={minor.ToString(CultureInfo.InvariantCulture)}";
            string fp = (forPrincipal ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(fp) && RxTreasuryForPrincipal.IsMatch(fp))
                cmd += $" for={fp}";
            string exp = (expiresToken ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(exp) && RxTreasuryExpiresToken.IsMatch(exp))
                cmd += $" expires={exp}";
            string cleanReason = Regex.Replace(reason ?? string.Empty, @"[\r\n]+", " ").Trim();
            if (cleanReason.Length > 80) cleanReason = cleanReason.Substring(0, 80);
            if (!string.IsNullOrEmpty(cleanReason))
                cmd += $" {cleanReason}";
            return cmd;
        }

        public static string FormatHoldReleaseCommand(string holdId)
        {
            string id = NormalizePositiveNumericId(holdId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@hold/release #{id}";
        }

        public static string FormatHoldCaptureCommand(string holdId, string toAccountId, decimal credits)
        {
            string id = NormalizePositiveNumericId(holdId);
            string to = NormalizePositiveNumericId(toAccountId);
            long minor = CreditsToMinorInt(credits);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(to) || minor <= 0L)
                return string.Empty;
            return $"@hold/capture #{id}=#{to} {minor.ToString(CultureInfo.InvariantCulture)}";
        }

        public static string FormatObligationListCommand() => "@obligation/list";

        public static string FormatObligationActionCommand(string obligationId, string action)
        {
            string id = NormalizePositiveNumericId(obligationId);
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(id)) return string.Empty;
            if (act != "show" && act != "cancel" && act != "advance" && act != "reinstate")
                return string.Empty;
            return $"@obligation/{act} #{id}";
        }

        public static string FormatContractListCommand() => "@contract/list";

        /// <summary>`@contract/show` numbers the conditions from 0.</summary>
        public static string FormatContractActionCommand(string contractId, string action, int conditionIndex = -1)
        {
            string id = NormalizePositiveNumericId(contractId);
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(id)) return string.Empty;
            if (act == "agree_settle") return $"@contract/agree #{id}=settle";
            if (act == "agree_refund") return $"@contract/agree #{id}=refund";
            if (act == "attest")
                return conditionIndex >= 0 ? $"@contract/attest #{id}={conditionIndex.ToString(CultureInfo.InvariantCulture)}" : string.Empty;
            if (act != "show" && act != "accept" && act != "dispute" && act != "cancel")
                return string.Empty;
            return $"@contract/{act} #{id}";
        }

        public static bool IsTreasuryGovernanceLine(string rawLine)
        {
            string s = TacSimEconomyPanels.StripRichTags(rawLine).Trim();
            if (string.IsNullOrEmpty(s)) return false;
            return RxTreasuryAccountRow.IsMatch(s) ||
                   RxTreasuryApprovalRow.IsMatch(s) ||
                   RxTreasuryHoldRow.IsMatch(s) ||
                   RxTreasuryObligationRow.IsMatch(s) ||
                   RxTreasuryContractRow.IsMatch(s) ||
                   RxTreasuryCut.IsMatch(s) ||
                   RxTreasuryEmptyOrNotice.IsMatch(s);
        }

        public static ParsedTreasuryGovernanceDesk ParseTreasuryGovernanceLines(IReadOnlyList<string> rawLines)
        {
            var desk = new ParsedTreasuryGovernanceDesk();
            if (rawLines == null || rawLines.Count == 0) return desk;

            var acctMap = new Dictionary<string, ParsedTreasuryAccountRow>(StringComparer.Ordinal);
            var acctOrder = new List<string>();
            var apprMap = new Dictionary<string, ParsedTreasuryApprovalRow>(StringComparer.Ordinal);
            var apprOrder = new List<string>();
            var holdMap = new Dictionary<string, ParsedTreasuryHoldRow>(StringComparer.Ordinal);
            var holdOrder = new List<string>();
            var oblMap = new Dictionary<string, ParsedTreasuryObligationRow>(StringComparer.Ordinal);
            var oblOrder = new List<string>();
            var conMap = new Dictionary<string, ParsedTreasuryContractRow>(StringComparer.Ordinal);
            var conOrder = new List<string>();
            var notices = new List<string>();
            string list = string.Empty;
            // The first row after another line starts a new answer, which can be whole.
            void Row(string of)
            {
                if (list != of) desk.NotShown.Remove(of);
                list = of;
            }

            for (int i = 0; i < rawLines.Count; i++)
            {
                string block = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(block)) continue;
                string[] parts = block.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int p = 0; p < parts.Length; p++)
                {
                    string s = parts[p].Trim();
                    if (string.IsNullOrEmpty(s)) continue;

                    var cut = RxTreasuryCut.Match(s);
                    if (cut.Success)
                    {
                        if (list.Length > 0) desk.NotShown[list] = cut.Groups[1].Value;
                        list = string.Empty;
                        continue;
                    }

                    if (string.Equals(s, "No accounts.", StringComparison.OrdinalIgnoreCase))
                    {
                        acctMap.Clear();
                        acctOrder.Clear();
                        notices.Add(s);
                        continue;
                    }
                    if (string.Equals(s, "No approval requests await you.", StringComparison.OrdinalIgnoreCase))
                    {
                        apprMap.Clear();
                        apprOrder.Clear();
                        notices.Add(s);
                        continue;
                    }
                    if (string.Equals(s, "No holds.", StringComparison.OrdinalIgnoreCase))
                    {
                        holdMap.Clear();
                        holdOrder.Clear();
                        notices.Add(s);
                        continue;
                    }
                    if (string.Equals(s, "No obligations.", StringComparison.OrdinalIgnoreCase))
                    {
                        oblMap.Clear();
                        oblOrder.Clear();
                        notices.Add(s);
                        continue;
                    }
                    if (string.Equals(s, "No contracts.", StringComparison.OrdinalIgnoreCase))
                    {
                        conMap.Clear();
                        conOrder.Clear();
                        notices.Add(s);
                        continue;
                    }

                    var mAcct = RxTreasuryAccountRow.Match(s);
                    if (mAcct.Success)
                    {
                        Row("accounts");
                        string id = mAcct.Groups[1].Value;
                        if (!acctMap.ContainsKey(id)) acctOrder.Add(id);
                        acctMap[id] = new ParsedTreasuryAccountRow
                        {
                            Id = id,
                            Name = mAcct.Groups[2].Value.Trim(),
                            Instrument = mAcct.Groups[3].Value.Trim(),
                            BalanceText = mAcct.Groups[4].Value.Trim(),
                            Status = mAcct.Groups[5].Value.Trim(),
                            HasApprovalRule = mAcct.Groups[6].Success,
                            ShowCommand = $"@account/show #{id}",
                            HistoryCommand = $"@econ/history #{id}",
                            HoldsCommand = $"@hold/list account=#{id}"
                        };
                        continue;
                    }

                    var mAppr = RxTreasuryApprovalRow.Match(s);
                    if (mAppr.Success)
                    {
                        Row("approvals");
                        string id = mAppr.Groups[1].Value;
                        bool isYours = s.IndexOf("(yours)", StringComparison.OrdinalIgnoreCase) >= 0;
                        bool alreadyApproved = s.IndexOf("[approved]", StringComparison.OrdinalIgnoreCase) >= 0;
                        int.TryParse(mAppr.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count);
                        if (!apprMap.ContainsKey(id)) apprOrder.Add(id);
                        apprMap[id] = new ParsedTreasuryApprovalRow
                        {
                            Id = id,
                            Requester = mAppr.Groups[2].Value.Trim(),
                            ApprovalCount = count,
                            AccountsText = RxTreasuryApprovalTagStrip.Replace(mAppr.Groups[4].Value, string.Empty).Trim(),
                            IsYours = isYours,
                            AlreadyApproved = alreadyApproved,
                            CanDecide = !isYours && !alreadyApproved,
                            ApproveCommand = $"@econ/approve #{id}",
                            DenyCommand = $"@econ/deny #{id}"
                        };
                        continue;
                    }

                    var mHold = RxTreasuryHoldRow.Match(s);
                    if (mHold.Success)
                    {
                        Row("holds");
                        string id = mHold.Groups[1].Value;
                        string status = mHold.Groups[4].Value.Trim().ToLowerInvariant();
                        if (!holdMap.ContainsKey(id)) holdOrder.Add(id);
                        holdMap[id] = new ParsedTreasuryHoldRow
                        {
                            Id = id,
                            AccountText = mHold.Groups[2].Value.Trim(),
                            AmountText = mHold.Groups[3].Value.Trim(),
                            Status = status,
                            IsActive = status == "held",
                            ShowCommand = $"@hold/show #{id}",
                            ReleaseCommand = $"@hold/release #{id}"
                        };
                        continue;
                    }

                    var mObl = RxTreasuryObligationRow.Match(s);
                    if (mObl.Success)
                    {
                        Row("obligations");
                        string id = mObl.Groups[1].Value;
                        string status = mObl.Groups[5].Value.Trim();
                        if (!oblMap.ContainsKey(id)) oblOrder.Add(id);
                        oblMap[id] = new ParsedTreasuryObligationRow
                        {
                            Id = id,
                            DebitAccount = mObl.Groups[2].Value.Trim(),
                            CreditAccount = mObl.Groups[3].Value.Trim(),
                            AmountText = mObl.Groups[4].Value.Trim(),
                            Status = status,
                            IsDelinquent = status.IndexOf("delinquent", StringComparison.OrdinalIgnoreCase) >= 0,
                            ShowCommand = $"@obligation/show #{id}",
                            AdvanceCommand = $"@obligation/advance #{id}",
                            ReinstateCommand = $"@obligation/reinstate #{id}",
                            CancelCommand = $"@obligation/cancel #{id}"
                        };
                        continue;
                    }

                    var mCon = RxTreasuryContractRow.Match(s);
                    if (mCon.Success)
                    {
                        Row("contracts");
                        string id = mCon.Groups[1].Value;
                        int? partyCount = null;
                        if (mCon.Groups[4].Success && int.TryParse(mCon.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pc))
                            partyCount = pc;
                        if (!conMap.ContainsKey(id)) conOrder.Add(id);
                        conMap[id] = new ParsedTreasuryContractRow
                        {
                            Id = id,
                            Name = mCon.Groups[2].Value.Trim(),
                            State = mCon.Groups[3].Value.Trim(),
                            PartyCount = partyCount,
                            IsNotice = !partyCount.HasValue,
                            ShowCommand = $"@contract/show #{id}",
                            AcceptCommand = $"@contract/accept #{id}",
                            DisputeCommand = $"@contract/dispute #{id}",
                            AgreeSettleCommand = $"@contract/agree #{id}=settle",
                            AgreeRefundCommand = $"@contract/agree #{id}=refund",
                            CancelCommand = $"@contract/cancel #{id}"
                        };
                        continue;
                    }

                    if (RxTreasuryEmptyOrNotice.IsMatch(s))
                        notices.Add(s);
                }
            }

            for (int i = 0; i < acctOrder.Count; i++) desk.Accounts.Add(acctMap[acctOrder[i]]);
            for (int i = 0; i < apprOrder.Count; i++) desk.Approvals.Add(apprMap[apprOrder[i]]);
            for (int i = 0; i < holdOrder.Count; i++) desk.Holds.Add(holdMap[holdOrder[i]]);
            for (int i = 0; i < oblOrder.Count; i++) desk.Obligations.Add(oblMap[oblOrder[i]]);
            for (int i = 0; i < conOrder.Count; i++) desk.Contracts.Add(conMap[conOrder[i]]);
            int startNotice = Math.Max(0, notices.Count - 6);
            for (int i = startNotice; i < notices.Count; i++) desk.StatusNotices.Add(notices[i]);
            desk.LatestNotice = notices.Count > 0 ? notices[notices.Count - 1] : string.Empty;
            desk.HasData = desk.Accounts.Count > 0 ||
                           desk.Approvals.Count > 0 ||
                           desk.Holds.Count > 0 ||
                           desk.Obligations.Count > 0 ||
                           desk.Contracts.Count > 0 ||
                           !string.IsNullOrEmpty(desk.LatestNotice);
            return desk;
        }

        // ── Wave OF: Fleet Asset Title/Custody, Vaults & Hull Unit-Grants Console ──

        public static readonly (string id, string label)[] UnitGrantCapabilities =
        {
            ("operate_crew", "Operate Crew"),
            ("deploy", "Deploy Unit"),
            ("command_assigned_ai", "Command AI"),
            ("recover_load", "Recover/Load"),
            ("maintain_refit", "Maintain/Refit"),
            ("transfer_abandon_title", "Transfer Title")
        };

        private static readonly Regex RxSafePrincipalToken = new Regex(
            @"^(?:#[1-9]\d*|org:[A-Za-z0-9_.-]+|sys:[A-Za-z0-9_.-]+|[A-Za-z][A-Za-z0-9_.-]{0,47})$",
            RegexOptions.Compiled);

        private static readonly Regex RxFleetVaultRow = new Regex(
            @"^#(\d+)\s+(.+?)\s+[—-]\s+owner\s+(.+?)\s+\[([^\]]+)\]$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFleetAssetRow = new Regex(
            @"^#(\d+)\s+(.+?)\s+[—-]\s+(?!owner\s+)(.+?)\s+\[([^\]]+)\](\s+FROZEN)?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFleetAssetShowHead = new Regex(
            @"^asset\s+#(\d+)\s+[—-]\s+title\s+(.+?)\s+\[([^\]]+)\]$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFleetAssetAssigned = new Regex(
            @"^assigned\s+to\s+(.+?)\s+\(([^)]*)\)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFleetAssetEnc = new Regex(
            @"^encumbrances:\s*(\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFleetAssetStolen = new Regex(
            @"^REPORTED\s+STOLEN\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFleetAssetMore = new Regex(
            @"^\(more\s+[—-]\s+@asset/list\s+after=#(\d+)\)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFleetVaultShowHead = new Regex(
            @"^vault\s+#(\d+)\s+""([^""]+)""\s+[—-]\s+owner\s+(.+?)\s+\[([^\]]+)\]$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFleetVaultBacking = new Regex(
            @"^backing\s+#(\d+)\s+\((.+)\)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFleetVaultHolds = new Regex(
            @"^holds\s+#(\d+)\s+\((.+)\)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFleetGrantMore = new Regex(
            @"^More:\s+@unitgrant/list\s+(\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFleetCustodyNotice = new Regex(
            @"^(?:No assets\.|No vaults\.|No visible unit grants\.|Unit permission is (?:currently allowed|unavailable)\.|Title transferred\b|Assigned\b|Unassigned\b|Maintenance payer\b|Reported stolen\b|Written off\b|Deposited\b|Withdrawn\b|Vault #\d+|Asset #\d+|Created vault #\d+|unassigned|empty|\(\d+\s+more\)|contents unavailable)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static string NormalizePrincipalToken(string raw)
        {
            string s = (raw ?? string.Empty).Trim();
            return RxSafePrincipalToken.IsMatch(s) ? s : string.Empty;
        }

        private static string NormalizeUnitCapability(string raw)
        {
            string clean = (raw ?? string.Empty).Trim().ToLowerInvariant();
            if (clean.StartsWith("unit.", StringComparison.Ordinal))
                clean = clean.Substring("unit.".Length);
            for (int i = 0; i < UnitGrantCapabilities.Length; i++)
            {
                if (UnitGrantCapabilities[i].id == clean)
                    return clean;
            }
            return string.Empty;
        }

        public static string FormatAssetListCommand(string owner = null, string scope = null, string afterId = null)
        {
            var parts = new List<string>(4) { "@asset/list" };
            string o = NormalizePrincipalToken(owner);
            if (!string.IsNullOrEmpty(o)) parts.Add($"owner={o}");
            string sc = NormalizePositiveNumericId(scope);
            if (!string.IsNullOrEmpty(sc)) parts.Add($"scope={sc}");
            string af = NormalizePositiveNumericId(afterId);
            if (!string.IsNullOrEmpty(af)) parts.Add($"after=#{af}");
            return string.Join(" ", parts);
        }

        public static string FormatAssetShowCommand(string objId)
        {
            string id = NormalizePositiveNumericId(objId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@asset/show #{id}";
        }

        public static string FormatAssetTransferCommand(string objId, string principal, string scopeId = null)
        {
            string id = NormalizePositiveNumericId(objId);
            string to = NormalizePrincipalToken(principal);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(to)) return string.Empty;
            string sc = NormalizePositiveNumericId(scopeId);
            return string.IsNullOrEmpty(sc) ? $"@asset/transfer #{id}={to}" : $"@asset/transfer #{id}={to} scope={sc}";
        }

        public static string FormatAssetAssignCommand(string objId, string principal, string purpose = null, long untilUnix = 0L)
        {
            string id = NormalizePositiveNumericId(objId);
            string to = NormalizePrincipalToken(principal);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(to)) return string.Empty;
            string cmd = $"@asset/assign #{id}={to}";
            string cleanPurpose = Regex.Replace(purpose ?? string.Empty, @"[\r\n]+", " ").Trim();
            if (cleanPurpose.Length > 64) cleanPurpose = cleanPurpose.Substring(0, 64);
            if (!string.IsNullOrEmpty(cleanPurpose)) cmd += $" {cleanPurpose}";
            if (untilUnix > 0L) cmd += $" until={untilUnix.ToString(CultureInfo.InvariantCulture)}";
            return cmd;
        }

        public static string FormatAssetUnassignCommand(string objId)
        {
            string id = NormalizePositiveNumericId(objId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@asset/unassign #{id}";
        }

        public static string FormatAssetMaintenanceCommand(string objId, string accountIdOrNone)
        {
            string id = NormalizePositiveNumericId(objId);
            if (string.IsNullOrEmpty(id)) return string.Empty;
            string raw = (accountIdOrNone ?? string.Empty).Trim();
            if (string.Equals(raw, "none", StringComparison.OrdinalIgnoreCase))
                return $"@asset/maintenance #{id}=none";
            string acct = NormalizePositiveNumericId(raw);
            return string.IsNullOrEmpty(acct) ? string.Empty : $"@asset/maintenance #{id}=#{acct}";
        }

        public static string FormatAssetStolenCommand(string objId, string visibility, string reason = null)
        {
            string id = NormalizePositiveNumericId(objId);
            string vis = (visibility ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(id) || (vis != "public" && vis != "restricted" && vis != "covert"))
                return string.Empty;
            string cleanReason = Regex.Replace(reason ?? string.Empty, @"[\r\n]+", " ").Trim();
            if (cleanReason.Length > 80) cleanReason = cleanReason.Substring(0, 80);
            return string.IsNullOrEmpty(cleanReason)
                ? $"@asset/stolen #{id}={vis}"
                : $"@asset/stolen #{id}={vis} {cleanReason}";
        }

        public static string FormatAssetReleaseCommand(string objId, int encumbranceIndex)
        {
            string id = NormalizePositiveNumericId(objId);
            if (string.IsNullOrEmpty(id) || encumbranceIndex <= 0) return string.Empty;
            return $"@asset/release #{id}={encumbranceIndex.ToString(CultureInfo.InvariantCulture)}";
        }

        public static string FormatAssetWriteoffCommand(string objId, string reason)
        {
            string id = NormalizePositiveNumericId(objId);
            string cleanReason = Regex.Replace(reason ?? string.Empty, @"[\r\n]+", " ").Trim();
            if (cleanReason.Length > 80) cleanReason = cleanReason.Substring(0, 80);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(cleanReason)) return string.Empty;
            return $"@asset/writeoff #{id}={cleanReason}";
        }

        public static string FormatVaultListCommand() => "@vault/list";

        public static string FormatVaultShowCommand(string vaultId)
        {
            string id = NormalizePositiveNumericId(vaultId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@vault/show #{id}";
        }

        public static string FormatVaultDepositCommand(string objId, string vaultId)
        {
            string obj = NormalizePositiveNumericId(objId);
            string v = NormalizePositiveNumericId(vaultId);
            if (string.IsNullOrEmpty(obj) || string.IsNullOrEmpty(v)) return string.Empty;
            return $"@vault/deposit #{obj}=#{v}";
        }

        public static string FormatVaultWithdrawCommand(string objId, string vaultId, bool toHere = false)
        {
            string obj = NormalizePositiveNumericId(objId);
            string v = NormalizePositiveNumericId(vaultId);
            if (string.IsNullOrEmpty(obj) || string.IsNullOrEmpty(v)) return string.Empty;
            return toHere ? $"@vault/withdraw #{obj}=#{v} to=here" : $"@vault/withdraw #{obj}=#{v}";
        }

        public static string FormatVaultCloseCommand(string vaultId)
        {
            string v = NormalizePositiveNumericId(vaultId);
            return string.IsNullOrEmpty(v) ? string.Empty : $"@vault/close #{v}";
        }

        public static string FormatUnitGrantListCommand(string afterId = null)
        {
            string after = NormalizePositiveNumericId(afterId);
            return string.IsNullOrEmpty(after) ? "@unitgrant/list" : $"@unitgrant/list {after}";
        }

        public static string FormatUnitGrantCheckCommand(string unitId, string capability, bool delegateFlag = false)
        {
            string unit = NormalizePositiveNumericId(unitId);
            string cap = NormalizeUnitCapability(capability);
            if (string.IsNullOrEmpty(unit) || string.IsNullOrEmpty(cap)) return string.Empty;
            return delegateFlag ? $"@unitgrant/check #{unit}={cap} delegate" : $"@unitgrant/check #{unit}={cap}";
        }

        public static string FormatUnitGrantIssueCommand(
            string unitId,
            string granteeCharId,
            string capability,
            bool delegateFlag = false,
            long untilUnix = 0L,
            string parentGrantId = null,
            bool returnOnly = false)
        {
            string unit = NormalizePositiveNumericId(unitId);
            string grantee = NormalizePositiveNumericId(granteeCharId);
            string cap = NormalizeUnitCapability(capability);
            if (string.IsNullOrEmpty(unit) || string.IsNullOrEmpty(grantee) || string.IsNullOrEmpty(cap))
                return string.Empty;
            var parts = new List<string>(6) { $"@unitgrant/issue #{unit}=#{grantee}", cap };
            if (delegateFlag) parts.Add("delegate");
            if (untilUnix > 0L) parts.Add($"until={untilUnix.ToString(CultureInfo.InvariantCulture)}");
            string parent = NormalizePositiveNumericId(parentGrantId);
            if (!string.IsNullOrEmpty(parent)) parts.Add($"parent={parent}");
            if (returnOnly) parts.Add("return-only");
            return string.Join(" ", parts);
        }

        public static string FormatUnitGrantRevokeCommand(string grantId)
        {
            string id = NormalizePositiveNumericId(grantId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@unitgrant/revoke {id}";
        }

        private static bool IsUnitGrantJsonLine(string s)
        {
            return s.Length > 12 &&
                   s[0] == '{' &&
                   s[s.Length - 1] == '}' &&
                   s.IndexOf("\"capability\"", StringComparison.Ordinal) >= 0 &&
                   s.IndexOf("\"grantor\"", StringComparison.Ordinal) >= 0 &&
                   s.IndexOf("\"grantee\"", StringComparison.Ordinal) >= 0;
        }

        private static ParsedUnitGrantRow TryParseUnitGrantJson(string s)
        {
            if (!IsUnitGrantJsonLine(s)) return null;
            try
            {
                var node = TacSim.Core.JsonNode.Parse(s);
                if (node == null) return null;
                long idVal = node["id"]?.AsLong(0L) ?? 0L;
                string cap = node["capability"]?.AsString(string.Empty) ?? string.Empty;
                if (idVal <= 0L || string.IsNullOrEmpty(cap)) return null;
                string id = idVal.ToString(CultureInfo.InvariantCulture);
                long grantorId = node["grantor"]?.AsLong(0L) ?? 0L;
                string grantor = grantorId > 0L ? $"#{grantorId.ToString(CultureInfo.InvariantCulture)}" : "?";

                string granteeLabel = "Unknown";
                var gNode = node["grantee"];
                if (gNode != null)
                {
                    if (gNode["Character"] != null)
                    {
                        granteeLabel = $"#{gNode["Character"].AsLong(0L).ToString(CultureInfo.InvariantCulture)}";
                    }
                    else if (gNode["Organization"] != null)
                    {
                        var orgN = gNode["Organization"];
                        granteeLabel = $"org:{orgN["organization"]?.AsLong(0L).ToString(CultureInfo.InvariantCulture) ?? "?"} (scope {orgN["scope"]?.AsLong(0L).ToString(CultureInfo.InvariantCulture) ?? "?"})";
                    }
                    else if (gNode["CurrentLeader"] != null)
                    {
                        granteeLabel = $"Mission #{gNode["CurrentLeader"]["mission"]?.AsLong(0L).ToString(CultureInfo.InvariantCulture) ?? "?"} Leader";
                    }
                }

                string scopeLabel = "Scope";
                var scNode = node["scope"];
                if (scNode != null)
                {
                    var unitsArr = scNode["Units"]?["units"]?.AsArray();
                    if (unitsArr != null && unitsArr.Count > 0)
                    {
                        var unitIds = new List<string>(unitsArr.Count);
                        for (int i = 0; i < unitsArr.Count; i++)
                            unitIds.Add($"#{unitsArr[i].AsLong(0L).ToString(CultureInfo.InvariantCulture)}");
                        scopeLabel = string.Join(", ", unitIds);
                    }
                    else if (scNode["OrganizationControlled"] != null)
                    {
                        scopeLabel = $"org-controlled:{scNode["OrganizationControlled"]["organization"]?.AsLong(0L).ToString(CultureInfo.InvariantCulture) ?? "?"}";
                    }
                }

                string status = (node["status"]?.AsString("active") ?? "active").ToLowerInvariant();
                bool delegable = node["delegable"]?.AsBool(false) ?? false;
                bool returnOnly = string.Equals(node["recovery"]?.AsString(string.Empty), "return_only", StringComparison.OrdinalIgnoreCase);
                long validUntil = node["valid_until"]?.AsLong(0L) ?? 0L;
                return new ParsedUnitGrantRow
                {
                    Id = id,
                    Grantor = grantor,
                    GranteeLabel = granteeLabel,
                    Capability = cap,
                    ScopeLabel = scopeLabel,
                    Delegable = delegable,
                    ReturnOnly = returnOnly,
                    ValidUntil = validUntil > 0L ? validUntil : (long?)null,
                    Status = status,
                    IsActive = status == "active",
                    RevokeCommand = $"@unitgrant/revoke {id}"
                };
            }
            catch
            {
                return null;
            }
        }

        public static bool IsFleetCustodyLine(string rawLine)
        {
            string s = TacSimEconomyPanels.StripRichTags(rawLine).Trim();
            if (string.IsNullOrEmpty(s)) return false;
            return IsUnitGrantJsonLine(s) ||
                   RxFleetVaultRow.IsMatch(s) ||
                   RxFleetAssetRow.IsMatch(s) ||
                   RxFleetAssetShowHead.IsMatch(s) ||
                   RxFleetAssetAssigned.IsMatch(s) ||
                   RxFleetAssetEnc.IsMatch(s) ||
                   RxFleetAssetStolen.IsMatch(s) ||
                   RxFleetAssetMore.IsMatch(s) ||
                   RxFleetVaultShowHead.IsMatch(s) ||
                   RxFleetVaultBacking.IsMatch(s) ||
                   RxFleetVaultHolds.IsMatch(s) ||
                   RxFleetGrantMore.IsMatch(s) ||
                   RxFleetCustodyNotice.IsMatch(s);
        }

        public static ParsedFleetCustodyDesk ParseFleetCustodyLines(IReadOnlyList<string> rawLines)
        {
            var desk = new ParsedFleetCustodyDesk();
            if (rawLines == null || rawLines.Count == 0) return desk;

            var assetMap = new Dictionary<string, ParsedFleetAssetRow>(StringComparer.Ordinal);
            var assetOrder = new List<string>();
            var vaultMap = new Dictionary<string, ParsedFleetVaultRow>(StringComparer.Ordinal);
            var vaultOrder = new List<string>();
            var grantMap = new Dictionary<string, ParsedUnitGrantRow>(StringComparer.Ordinal);
            var grantOrder = new List<string>();

            for (int i = 0; i < rawLines.Count; i++)
            {
                string block = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(block)) continue;
                string[] parts = block.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int p = 0; p < parts.Length; p++)
                {
                    string s = parts[p].Trim();
                    if (string.IsNullOrEmpty(s)) continue;

                    if (string.Equals(s, "No assets.", StringComparison.OrdinalIgnoreCase))
                    {
                        assetMap.Clear();
                        assetOrder.Clear();
                        desk.AssetsRead = true;
                        desk.AssetsNextAfter = string.Empty;
                        desk.LatestNotice = s;
                        continue;
                    }
                    if (string.Equals(s, "No vaults.", StringComparison.OrdinalIgnoreCase))
                    {
                        vaultMap.Clear();
                        vaultOrder.Clear();
                        desk.LatestNotice = s;
                        continue;
                    }
                    if (string.Equals(s, "No visible unit grants.", StringComparison.OrdinalIgnoreCase))
                    {
                        grantMap.Clear();
                        grantOrder.Clear();
                        desk.GrantsNextAfter = string.Empty;
                        desk.LatestNotice = s;
                        continue;
                    }
                    if (string.Equals(s, "Unit permission is currently allowed.", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(s, "Unit permission is unavailable.", StringComparison.OrdinalIgnoreCase))
                    {
                        desk.PermissionCheckNotice = s;
                        desk.LatestNotice = s;
                        continue;
                    }

                    var grant = TryParseUnitGrantJson(s);
                    if (grant != null)
                    {
                        if (!grantMap.ContainsKey(grant.Id)) grantOrder.Add(grant.Id);
                        grantMap[grant.Id] = grant;
                        continue;
                    }

                    var mGrantMore = RxFleetGrantMore.Match(s);
                    if (mGrantMore.Success)
                    {
                        desk.GrantsNextAfter = mGrantMore.Groups[1].Value;
                        continue;
                    }

                    var mAssetMore = RxFleetAssetMore.Match(s);
                    if (mAssetMore.Success)
                    {
                        desk.AssetsNextAfter = mAssetMore.Groups[1].Value;
                        continue;
                    }

                    var mVaultHead = RxFleetVaultShowHead.Match(s);
                    if (mVaultHead.Success)
                    {
                        desk.VaultDetail = new ParsedFleetVaultDetail
                        {
                            Id = mVaultHead.Groups[1].Value,
                            Name = mVaultHead.Groups[2].Value.Trim(),
                            Owner = mVaultHead.Groups[3].Value.Trim(),
                            Status = mVaultHead.Groups[4].Value.Trim()
                        };
                        continue;
                    }
                    if (desk.VaultDetail != null)
                    {
                        var mBack = RxFleetVaultBacking.Match(s);
                        if (mBack.Success)
                        {
                            desk.VaultDetail.BackingText = $"#{mBack.Groups[1].Value} ({mBack.Groups[2].Value.Trim()})";
                            continue;
                        }
                        var mHolds = RxFleetVaultHolds.Match(s);
                        if (mHolds.Success)
                        {
                            string oid = mHolds.Groups[1].Value;
                            desk.VaultDetail.HeldObjects.Add(new ParsedFleetVaultHeldObject
                            {
                                Id = oid,
                                Name = mHolds.Groups[2].Value.Trim(),
                                WithdrawCommand = $"@vault/withdraw #{oid}=#{desk.VaultDetail.Id}",
                                WithdrawHereCommand = $"@vault/withdraw #{oid}=#{desk.VaultDetail.Id} to=here"
                            });
                            continue;
                        }
                        if (string.Equals(s, "empty", StringComparison.OrdinalIgnoreCase))
                        {
                            desk.VaultDetail.IsEmpty = true;
                            continue;
                        }
                    }

                    var mAssetHead = RxFleetAssetShowHead.Match(s);
                    if (mAssetHead.Success)
                    {
                        desk.AssetDetail = new ParsedFleetAssetDetail
                        {
                            Id = mAssetHead.Groups[1].Value,
                            TitleOwner = mAssetHead.Groups[2].Value.Trim(),
                            Lifecycle = mAssetHead.Groups[3].Value.Trim(),
                            AssignmentText = "Unassigned"
                        };
                        continue;
                    }
                    if (desk.AssetDetail != null)
                    {
                        var mAssign = RxFleetAssetAssigned.Match(s);
                        if (mAssign.Success)
                        {
                            string purpose = mAssign.Groups[2].Value.Trim();
                            desk.AssetDetail.AssignmentText = string.IsNullOrEmpty(purpose)
                                ? mAssign.Groups[1].Value.Trim()
                                : $"{mAssign.Groups[1].Value.Trim()} ({purpose})";
                            continue;
                        }
                        if (string.Equals(s, "unassigned", StringComparison.OrdinalIgnoreCase))
                        {
                            desk.AssetDetail.AssignmentText = "Unassigned";
                            continue;
                        }
                        var mEnc = RxFleetAssetEnc.Match(s);
                        if (mEnc.Success && int.TryParse(mEnc.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int encCount))
                        {
                            desk.AssetDetail.EncumbranceCount = encCount;
                            continue;
                        }
                        var mStolen = RxFleetAssetStolen.Match(s);
                        if (mStolen.Success)
                        {
                            desk.AssetDetail.StolenText = mStolen.Groups[1].Value.Trim();
                            continue;
                        }
                    }

                    var mVaultRow = RxFleetVaultRow.Match(s);
                    if (mVaultRow.Success)
                    {
                        string id = mVaultRow.Groups[1].Value;
                        string status = mVaultRow.Groups[4].Value.Trim();
                        if (!vaultMap.ContainsKey(id)) vaultOrder.Add(id);
                        vaultMap[id] = new ParsedFleetVaultRow
                        {
                            Id = id,
                            Name = mVaultRow.Groups[2].Value.Trim(),
                            Owner = mVaultRow.Groups[3].Value.Trim(),
                            Status = status,
                            IsActive = status.IndexOf("active", StringComparison.OrdinalIgnoreCase) >= 0,
                            ShowCommand = $"@vault/show #{id}",
                            CloseCommand = $"@vault/close #{id}"
                        };
                        continue;
                    }

                    var mAssetRow = RxFleetAssetRow.Match(s);
                    if (mAssetRow.Success)
                    {
                        string id = mAssetRow.Groups[1].Value;
                        if (!assetMap.ContainsKey(id)) assetOrder.Add(id);
                        assetMap[id] = new ParsedFleetAssetRow
                        {
                            Id = id,
                            Name = mAssetRow.Groups[2].Value.Trim(),
                            Owner = mAssetRow.Groups[3].Value.Trim(),
                            Lifecycle = mAssetRow.Groups[4].Value.Trim(),
                            Frozen = mAssetRow.Groups[5].Success,
                            ShowCommand = $"@asset/show #{id}",
                            UnassignCommand = $"@asset/unassign #{id}"
                        };
                        continue;
                    }

                    if (RxFleetCustodyNotice.IsMatch(s))
                        desk.LatestNotice = s;
                }
            }

            for (int i = 0; i < assetOrder.Count; i++) desk.Assets.Add(assetMap[assetOrder[i]]);
            desk.AssetsRead |= desk.Assets.Count > 0;
            for (int i = 0; i < vaultOrder.Count; i++) desk.Vaults.Add(vaultMap[vaultOrder[i]]);
            for (int i = 0; i < grantOrder.Count; i++) desk.UnitGrants.Add(grantMap[grantOrder[i]]);
            desk.HasData = desk.Assets.Count > 0 ||
                           desk.Vaults.Count > 0 ||
                           desk.UnitGrants.Count > 0 ||
                           desk.AssetDetail != null ||
                           desk.VaultDetail != null ||
                           !string.IsNullOrEmpty(desk.PermissionCheckNotice) ||
                           !string.IsNullOrEmpty(desk.LatestNotice);
            return desk;
        }

        // ── Wave OI: Wreck Stranded-Lot Salvage Recovery, Inv Reservations/Pool Ledger & Ship-Mind Berth Sealing ──

        private static readonly Regex RxInvLotId = new Regex(
            @"^(?:lot#)?([0-9a-f]{16})$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSafeOrgSlug = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9_.-]{0,47}$",
            RegexOptions.Compiled);

        private static readonly Regex RxWreckSite = new Regex(
            @"^Wreck\s+#(\d+)\s+\(in\s+#(\d+)\):\s+endpoint\s+(\d+)\s+[—-]\s+@salvage/recover\s+(\d+/\d+)/<lot>=<endpoint>$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxWreckTrunc = new Regex(
            @"^\(more than \d+ recoverable sites;.*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxInvShowHead = new Regex(
            @"^(?:vault#)?(\d+)\s+[—-]\s+([A-Za-z][A-Za-z0-9_\s-]{0,32})$",
            RegexOptions.Compiled);

        private static readonly Regex RxInvQuarantine = new Regex(
            @"^QUARANTINED:\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxInvPoolRow = new Regex(
            @"^([A-Za-z0-9_.:-]+)\s+[—-]\s+(\d+)\s+held\s+reservation\(s\)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxInvResHead = new Regex(
            @"^Reservations\s+at\s+([^:]+):$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxInvResRow = new Regex(
            @"^([A-Za-z0-9_.:-]+)\s+([\d,]+)\s+[×x]\s+([0-9a-f]+)\s+[—-]\s+([A-Za-z0-9_]+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxInvContShow = new Regex(
            @"continue\s+with\s+@inv/show\s+\d+\s+after=([^\s]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxInvContRes = new Regex(
            @"continue\s+with\s+@inv/reservations\s+\d+\s+after=([^\s]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxShipMindAboard = new Regex(
            @"^(.+?)\s+is\s+sealed\s+aboard\s+the\s+(.+?)\s+under\s+license\s+(\d+),\s+at\s+Class\s+(I{1,3})\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxShipMindSealed = new Regex(
            @"^The\s+Registry\s+admits\s+the\s+claim:\s+(.+?)\s+is\s+sealed\s+aboard\s+the\s+(.+?)\s+at\s+Class\s+(I{1,3})\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxShipMindAdmitting = new Regex(
            @"^The\s+Registry\s+is\s+admitting\s+license\s+(\d+)'s\s+claim\s+on\s+the\s+(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxShipMindNone = new Regex(
            @"^No\s+mind\s+is\s+sealed\s+aboard\s+the\s+(.+?)\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxShipMindUnsealed = new Regex(
            @"^The\s+mind\s+aboard\s+the\s+(.+?)\s+is\s+unsealed",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxShipMindClosing = new Regex(
            @"^The\s+claim\s+on\s+the\s+mind\s+last\s+sealed\s+aboard\s+the\s+(.+?)\s+is\s+closing\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxShipMindUnfit = new Regex(
            @"^(.+?)\s+was\s+sealed\s+aboard\s+the\s+(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxShipMindNoCore = new Regex(
            @"^The\s+(.+?)\s+carries\s+no\s+core;",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxShipMindRefused = new Regex(
            @"^The\s+Registry\s+(?:did|would)\s+not\s+admit\s+",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxShipMindHoldsHer = new Regex(
            @"^The\s+(.+?)\s+is\s+held\s+as\s+she\s+is\s+while\s+a\s+mind\s+is\s+sealed\s+aboard:",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxWreckLedgerNotice = new Regex(
            @"^(?:\(nothing to recover\)|\(nothing pooled here\)|\(none\)|Seal license \d+ aboard|Unseal the mind aboard|The .+ has no mind sealed aboard|Minds cannot be sealed aboard)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string NormalizeInventoryLotId(string raw)
        {
            var m = RxInvLotId.Match((raw ?? string.Empty).Trim());
            return m.Success ? $"lot#{m.Groups[1].Value.ToLowerInvariant()}" : string.Empty;
        }

        public static string FormatInvSalvageStatusCommand(string wreckId = null)
        {
            string id = NormalizePositiveNumericId(wreckId);
            return string.IsNullOrEmpty(id) ? "@salvage/status" : $"@salvage/status #{id}";
        }

        public static string FormatInvSalvageRecoverCommand(string wreckId, string fromEndpointId, string lotId, string toEndpointId)
        {
            string wreck = NormalizePositiveNumericId(wreckId);
            string fromEp = NormalizePositiveNumericId(fromEndpointId);
            string lot = NormalizeInventoryLotId(lotId);
            string toEp = NormalizePositiveNumericId(toEndpointId);
            if (string.IsNullOrEmpty(wreck) || string.IsNullOrEmpty(fromEp) || string.IsNullOrEmpty(lot) || string.IsNullOrEmpty(toEp) || fromEp == toEp)
                return string.Empty;
            return $"@salvage/recover {wreck}/{fromEp}/{lot}={toEp}";
        }

        public static string FormatInvShowCommand(string endpointId, string afterCursor = null)
        {
            string ep = NormalizePositiveNumericId(endpointId);
            if (string.IsNullOrEmpty(ep)) return string.Empty;
            string cur = Regex.Replace((afterCursor ?? string.Empty).Trim(), @"\s+", string.Empty);
            return string.IsNullOrEmpty(cur) ? $"@inv/show {ep}" : $"@inv/show {ep} after={cur}";
        }

        public static string FormatInvReservationsCommand(string endpointId, string afterCursor = null)
        {
            string ep = NormalizePositiveNumericId(endpointId);
            if (string.IsNullOrEmpty(ep)) return string.Empty;
            string cur = Regex.Replace((afterCursor ?? string.Empty).Trim(), @"\s+", string.Empty);
            return string.IsNullOrEmpty(cur) ? $"@inv/reservations {ep}" : $"@inv/reservations {ep} after={cur}";
        }

        public static string FormatShipMindStatusCommand() => "+ship/mind";

        public static string FormatShipMindSealCommand(string licenseId, string orgName = null, bool confirm = false)
        {
            string lic = NormalizePositiveNumericId(licenseId);
            if (string.IsNullOrEmpty(lic)) return string.Empty;
            var parts = new List<string>(3) { $"+ship/mind filed:{lic}" };
            string org = (orgName ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(org) && RxSafeOrgSlug.IsMatch(org))
                parts.Add($"org={org}");
            if (confirm) parts.Add("go");
            return string.Join(" ", parts);
        }

        public static string FormatShipMindUnsealCommand(bool confirm = false) =>
            confirm ? "+ship/mind off go" : "+ship/mind off";

        public static ParsedWreckAndLedgerDesk ParseWreckAndLedgerLines(IReadOnlyList<string> rawLines)
        {
            var desk = new ParsedWreckAndLedgerDesk();
            if (rawLines == null || rawLines.Count == 0) return desk;

            var wreckMap = new Dictionary<string, ParsedWreckSalvageSite>(StringComparer.Ordinal);
            var wreckOrder = new List<string>();

            for (int i = 0; i < rawLines.Count; i++)
            {
                string block = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(block)) continue;
                string[] parts = block.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int p = 0; p < parts.Length; p++)
                {
                    string s = parts[p].Trim();
                    if (string.IsNullOrEmpty(s)) continue;

                    if (string.Equals(s, "(nothing to recover)", StringComparison.OrdinalIgnoreCase))
                    {
                        wreckMap.Clear();
                        wreckOrder.Clear();
                        desk.WreckTruncatedNotice = string.Empty;
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mWreck = RxWreckSite.Match(s);
                    if (mWreck.Success)
                    {
                        string token = mWreck.Groups[4].Value;
                        if (!wreckMap.ContainsKey(token)) wreckOrder.Add(token);
                        wreckMap[token] = new ParsedWreckSalvageSite
                        {
                            WreckId = mWreck.Groups[1].Value,
                            SiteId = mWreck.Groups[2].Value,
                            EndpointId = mWreck.Groups[3].Value,
                            SiteToken = token,
                            ListLotsCommand = $"@inv/lots {mWreck.Groups[3].Value}"
                        };
                        continue;
                    }

                    if (RxWreckTrunc.IsMatch(s))
                    {
                        desk.WreckTruncatedNotice = s;
                        continue;
                    }

                    var mResHead = RxInvResHead.Match(s);
                    if (mResHead.Success)
                    {
                        desk.ReservationsHeader = mResHead.Groups[1].Value.Trim();
                        desk.Reservations.Clear();
                        desk.ReservationsNextAfter = string.Empty;
                        desk.ReservationsEmpty = false;
                        continue;
                    }
                    var mResRow = RxInvResRow.Match(s);
                    if (mResRow.Success)
                    {
                        desk.Reservations.Add(new ParsedInvReservationRow
                        {
                            Commodity = mResRow.Groups[1].Value,
                            Amount = mResRow.Groups[2].Value,
                            ReservationHex = mResRow.Groups[3].Value,
                            State = mResRow.Groups[4].Value
                        });
                        continue;
                    }
                    var mContRes = RxInvContRes.Match(s);
                    if (mContRes.Success)
                    {
                        desk.ReservationsNextAfter = mContRes.Groups[1].Value;
                        continue;
                    }

                    var mPoolHead = RxInvShowHead.Match(s);
                    if (mPoolHead.Success && s.IndexOf("held reservation", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        desk.EndpointHeader = $"Vault #{mPoolHead.Groups[1].Value} — {mPoolHead.Groups[2].Value.Trim()}";
                        desk.QuarantineReason = string.Empty;
                        desk.PoolRows.Clear();
                        desk.PoolNextAfter = string.Empty;
                        desk.PoolEmpty = false;
                        continue;
                    }
                    var mQuar = RxInvQuarantine.Match(s);
                    if (mQuar.Success)
                    {
                        desk.QuarantineReason = mQuar.Groups[1].Value.Trim();
                        continue;
                    }
                    var mPoolRow = RxInvPoolRow.Match(s);
                    if (mPoolRow.Success)
                    {
                        int.TryParse(mPoolRow.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int holds);
                        desk.PoolRows.Add(new ParsedInvPoolCommodityRow
                        {
                            Commodity = mPoolRow.Groups[1].Value,
                            HeldReservations = holds
                        });
                        continue;
                    }
                    if (string.Equals(s, "(nothing pooled here)", StringComparison.OrdinalIgnoreCase))
                    {
                        desk.PoolEmpty = true;
                        continue;
                    }
                    if (string.Equals(s, "(none)", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(desk.ReservationsHeader))
                    {
                        desk.ReservationsEmpty = true;
                        continue;
                    }
                    var mContShow = RxInvContShow.Match(s);
                    if (mContShow.Success)
                    {
                        desk.PoolNextAfter = mContShow.Groups[1].Value;
                        continue;
                    }

                    var mAboard = RxShipMindAboard.Match(s);
                    if (mAboard.Success)
                    {
                        desk.ShipMind.State = "sealed";
                        desk.ShipMind.MindName = mAboard.Groups[1].Value.Trim();
                        desk.ShipMind.HullName = mAboard.Groups[2].Value.Trim();
                        desk.ShipMind.LicenseId = mAboard.Groups[3].Value;
                        desk.ShipMind.CoreClass = mAboard.Groups[4].Value.ToUpperInvariant();
                        desk.ShipMind.RefitBlocked = true;
                        desk.ShipMind.SummaryText = $"{desk.ShipMind.MindName} (Lic #{desk.ShipMind.LicenseId}, Class {desk.ShipMind.CoreClass}) sealed aboard {desk.ShipMind.HullName}";
                        continue;
                    }
                    var mSealed = RxShipMindSealed.Match(s);
                    if (mSealed.Success)
                    {
                        desk.ShipMind.State = "sealed";
                        desk.ShipMind.MindName = mSealed.Groups[1].Value.Trim();
                        desk.ShipMind.HullName = mSealed.Groups[2].Value.Trim();
                        desk.ShipMind.CoreClass = mSealed.Groups[3].Value.ToUpperInvariant();
                        desk.ShipMind.RefitBlocked = true;
                        desk.ShipMind.SummaryText = $"{desk.ShipMind.MindName} (Class {desk.ShipMind.CoreClass}) sealed aboard {desk.ShipMind.HullName}";
                        continue;
                    }
                    var mAdmit = RxShipMindAdmitting.Match(s);
                    if (mAdmit.Success)
                    {
                        desk.ShipMind.State = "admitting";
                        desk.ShipMind.LicenseId = mAdmit.Groups[1].Value;
                        desk.ShipMind.HullName = mAdmit.Groups[2].Value.Trim();
                        desk.ShipMind.RefitBlocked = true;
                        desk.ShipMind.SummaryText = $"Admitting license #{desk.ShipMind.LicenseId} aboard {desk.ShipMind.HullName}";
                        continue;
                    }
                    var mNone = RxShipMindNone.Match(s);
                    if (mNone.Success)
                    {
                        desk.ShipMind.State = "none";
                        desk.ShipMind.MindName = string.Empty;
                        desk.ShipMind.HullName = mNone.Groups[1].Value.Trim();
                        desk.ShipMind.LicenseId = string.Empty;
                        desk.ShipMind.CoreClass = string.Empty;
                        desk.ShipMind.RefitBlocked = false;
                        desk.ShipMind.SummaryText = $"No mind sealed aboard {desk.ShipMind.HullName}";
                        continue;
                    }
                    var mUnsealed = RxShipMindUnsealed.Match(s);
                    if (mUnsealed.Success)
                    {
                        desk.ShipMind.State = "none";
                        desk.ShipMind.MindName = string.Empty;
                        desk.ShipMind.HullName = mUnsealed.Groups[1].Value.Trim();
                        desk.ShipMind.LicenseId = string.Empty;
                        desk.ShipMind.CoreClass = string.Empty;
                        desk.ShipMind.RefitBlocked = false;
                        desk.ShipMind.SummaryText = $"Unsealed mind aboard {desk.ShipMind.HullName}";
                        continue;
                    }
                    var mClosing = RxShipMindClosing.Match(s);
                    if (mClosing.Success)
                    {
                        desk.ShipMind.State = "closing";
                        desk.ShipMind.HullName = mClosing.Groups[1].Value.Trim();
                        desk.ShipMind.RefitBlocked = true;
                        desk.ShipMind.SummaryText = $"Mind claim closing aboard {desk.ShipMind.HullName}";
                        continue;
                    }
                    var mUnfit = RxShipMindUnfit.Match(s);
                    if (mUnfit.Success)
                    {
                        desk.ShipMind.State = "unfit";
                        desk.ShipMind.MindName = mUnfit.Groups[1].Value.Trim();
                        desk.ShipMind.HullName = mUnfit.Groups[2].Value.Trim();
                        desk.ShipMind.RefitBlocked = true;
                        desk.ShipMind.SummaryText = $"{desk.ShipMind.MindName} no longer fits {desk.ShipMind.HullName}";
                        continue;
                    }
                    var mNoCore = RxShipMindNoCore.Match(s);
                    if (mNoCore.Success)
                    {
                        desk.ShipMind.State = "no_core";
                        desk.ShipMind.HullName = mNoCore.Groups[1].Value.Trim();
                        desk.ShipMind.RefitBlocked = false;
                        desk.ShipMind.SummaryText = $"{desk.ShipMind.HullName} carries no governed core";
                        continue;
                    }
                    if (RxShipMindRefused.IsMatch(s))
                    {
                        desk.ShipMind.State = "refused";
                        desk.ShipMind.RefitBlocked = false;
                        desk.ShipMind.SummaryText = s;
                        desk.LatestNotice = s;
                        continue;
                    }
                    var mHolds = RxShipMindHoldsHer.Match(s);
                    if (mHolds.Success)
                    {
                        desk.ShipMind.State = "sealed";
                        desk.ShipMind.HullName = mHolds.Groups[1].Value.Trim();
                        desk.ShipMind.RefitBlocked = true;
                        desk.ShipMind.SummaryText = s;
                        desk.LatestNotice = s;
                        continue;
                    }

                    if (RxWreckLedgerNotice.IsMatch(s))
                        desk.LatestNotice = s;
                }
            }

            for (int i = 0; i < wreckOrder.Count; i++) desk.WreckSites.Add(wreckMap[wreckOrder[i]]);
            desk.HasData = desk.WreckSites.Count > 0 ||
                           !string.IsNullOrEmpty(desk.EndpointHeader) ||
                           !string.IsNullOrEmpty(desk.ReservationsHeader) ||
                           desk.ShipMind.State != "unknown" ||
                           !string.IsNullOrEmpty(desk.LatestNotice);
            return desk;
        }

        // ── Wave OJ: Ship & Rig Autonomy Posture, Mind-Guided Launch, Rig Cab Boarding, Permissions & Captives ──

        private static readonly Regex RxSafeTokenWord = new Regex(
            @"^[A-Za-z0-9._-]+$",
            RegexOptions.Compiled);

        private static readonly Regex RxSafeStationName = new Regex(
            @"^[A-Za-z0-9_.-]{1,32}$",
            RegexOptions.Compiled);

        private static readonly Regex RxSafeCaptiveName = new Regex(
            @"^[A-Za-z0-9._ -]{1,48}$",
            RegexOptions.Compiled);

        private static readonly Regex RxAutonomyRigHold = new Regex(
            @"^Rig\s+(\d+)\s+(holds|now holds|already holds)\s+(RETURN|GUARD|HOLD)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxAutonomyRigRelayed = new Regex(
            @"^Your order reaches Rig\s+(\d+)\s+over the relay:\s+it now holds\s+(RETURN|GUARD|HOLD)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxAutonomyRigJammed = new Regex(
            @"^Your order does not reach Rig\s+(\d+):\s+the relay to it is jammed\.\s+It still holds\s+(RETURN|GUARD|HOLD)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxAutonomyShipHold = new Regex(
            @"^(.+?)\s+(holds|now holds|already holds)\s+(RETURN|GUARD|HOLD)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxAutonomyShipStatusLine = new Regex(
            @"^Posture:\s+(RETURN|GUARD|HOLD)\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxAutonomyRigLoan = new Regex(
            @"^Rig\s+(\d+)\s+loan\s+(\d+):\s+([A-Za-z0-9_./-]+)\s+(allowed now|inactive);\s+(delegable within this lease|no onward delegation)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxAutonomyRigLoanOffer = new Regex(
            @"^Occator offers rig\s+(\d+)\s+operational loans\b.*?\+tv/(\d+)/permissions\s+go$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxAutonomyRigCab = new Regex(
            @"^You are at rig\s+(\d+)'s\s+([A-Za-z0-9_.-]+)\s+console\.\s+Choose\s+\+focus\s+#(\d+)/([A-Za-z0-9_.-]+)\s+then\s+@station/handoff\s+#(\d+)/([A-Za-z0-9_.-]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxAutonomyBayAccess = new Regex(
            @"^(?:Carrier #\d+ internal bay access:|Control release requested\.|You step into the vehicle bay and give back your rig billet\.)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxAutonomyCaptiveRow = new Regex(
            @"^(.+?)\s+\(#(\d+)\):\s+held aboard the\s+(.+?),\s+(fit|injured|incapacitated),\s+for\s+(\d+)\s+IC h\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxAutonomyNoCaptives = new Regex(
            @"^You hold nobody aboard\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxAutonomyReleased = new Regex(
            @"^You release\s+(.+?)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxAutonomyNotice = new Regex(
            @"^(?:A posture is an order|A posture is RETURN|A crew sets its rig's posture|Your order does not reach|You hold nobody aboard|You release |.+? has no way off this ground|The recorded equipment agreement is unchanged|The existing equipment loan needs lender review|Current OperateCrew permission is required|Stand in the carrier's actual vehicle bay|Use \+tv/|You are not inside that rig|The unit still has an open flight|Release the existing helm billet|Board your carrier first|Carrier has no vehicle bay|Vehicle bay access unavailable|Control release requested|You step into the vehicle bay|Carrier #\d+ internal bay access:)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string NormalizeAutonomyPostureWord(string raw)
        {
            string s = (raw ?? string.Empty).Trim().ToLowerInvariant();
            return (s == "return" || s == "guard" || s == "hold") ? s : string.Empty;
        }

        public static string FormatShipPostureCommand(string posture = null)
        {
            string w = NormalizeAutonomyPostureWord(posture);
            return string.IsNullOrEmpty(w) ? "+ship/posture" : $"+ship/posture {w}";
        }

        public static string FormatTvPostureCommand(int slot, string posture = null)
        {
            if (slot < 1 || slot > 4) return string.Empty;
            string w = NormalizeAutonomyPostureWord(posture);
            return string.IsNullOrEmpty(w) ? $"+tv/{slot} posture" : $"+tv/{slot} posture {w}";
        }

        public static string FormatTvLaunchMindCommand(int slot, string mindSpec, string orgName = null, bool commit = false)
        {
            if (slot < 1 || slot > 4) return string.Empty;
            string rawMind = (mindSpec ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(rawMind) || rawMind.IndexOfAny(new[] { ' ', '\t', '\r', '\n', '=' }) >= 0)
                return string.Empty;

            string mindToken;
            int colon = rawMind.IndexOf(':');
            if (colon > 0)
            {
                string prefix = rawMind.Substring(0, colon).ToLowerInvariant();
                string val = rawMind.Substring(colon + 1);
                if ((prefix != "filed" && prefix != "draft") || string.IsNullOrEmpty(val) || !RxSafeTokenWord.IsMatch(val))
                    return string.Empty;
                mindToken = $"{prefix}:{val}";
            }
            else if (Regex.IsMatch(rawMind, @"^\d+$"))
            {
                mindToken = $"filed:{rawMind}";
            }
            else if (RxSafeTokenWord.IsMatch(rawMind))
            {
                mindToken = $"draft:{rawMind}";
            }
            else
            {
                return string.Empty;
            }

            string org = (orgName ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(org) && (!RxSafeOrgSlug.IsMatch(org) || org.IndexOf('=') >= 0))
                return string.Empty;

            string cmd = $"+tv/{slot}/launch mind={mindToken}";
            if (!string.IsNullOrEmpty(org)) cmd += $" org={org}";
            if (commit) cmd += " go";
            return cmd;
        }

        public static string FormatTvPermissionsCommand(int slot, bool commit = false)
        {
            if (slot < 1 || slot > 4) return string.Empty;
            return commit ? $"+tv/{slot}/permissions go" : $"+tv/{slot}/permissions";
        }

        public static string FormatTvBayAccessCommand(bool enterBay)
            => enterBay ? "+tv/bay in" : "+tv/bay out";

        public static string FormatTvBoardCommand(int slot)
            => (slot >= 1 && slot <= 4) ? $"+tv/{slot} board" : string.Empty;

        public static string FormatTvLeaveCommand(int slot)
            => (slot >= 1 && slot <= 4) ? $"+tv/{slot} leave" : string.Empty;

        public static string FormatShipCaptivesCommand() => "+ship/captives";

        public static string FormatShipReleaseCaptiveCommand(string target)
        {
            string clean = (target ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean) || clean.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                return string.Empty;
            string digits = clean.TrimStart('#');
            if (!string.IsNullOrEmpty(digits) && Regex.IsMatch(digits, @"^\d+$"))
                return $"+ship/release #{digits}";
            if (!RxSafeCaptiveName.IsMatch(clean)) return string.Empty;
            return $"+ship/release {clean}";
        }

        /// <summary>
        /// A command on one station of a unit, by the unit's number: alone, or after its name as `+stations` prints it.
        /// From inside a cab or a bridge the name matches nothing in the room, so the server finds the unit by number
        /// alone (53a B-080).
        /// </summary>
        private static string FormatStationCommand(string verb, string unit, string station)
        {
            var number = Regex.Match((unit ?? string.Empty).Trim(), @"^#?(\d+)$|\(#(\d+)\)$");
            string st = (station ?? string.Empty).Trim();
            if (!number.Success || !RxSafeStationName.IsMatch(st)) return string.Empty;
            return $"{verb} #{number.Groups[1].Value}{number.Groups[2].Value}/{st}";
        }

        public static string FormatStationFocusCommand(string unit, string station) => FormatStationCommand("+focus", unit, station);

        public static string FormatStationHandoffCommand(string unit, string station) => FormatStationCommand("@station/handoff", unit, station);

        /// <summary>The posture a rig holds, from any answer of the server to `+tv/&lt;n&gt; posture` that names it.</summary>
        public static bool TryReadRigPosture(string line, out int slot, out string posture)
        {
            slot = 0;
            posture = string.Empty;
            var m = RxAutonomyRigHold.Match(line);
            if (!m.Success) m = RxAutonomyRigRelayed.Match(line);
            if (!m.Success) m = RxAutonomyRigJammed.Match(line);
            if (!m.Success) return false;
            posture = m.Groups[m.Groups.Count - 1].Value.ToUpperInvariant();
            return int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out slot);
        }

        public static ParsedAutonomyAndCaptivesDesk ParseAutonomyAndCaptivesLines(IEnumerable<string> lines)
        {
            var desk = new ParsedAutonomyAndCaptivesDesk();
            if (lines == null) return desk;

            var rigPostureMap = new Dictionary<int, ParsedRigPostureRow>();
            var rigLoanMap = new Dictionary<string, ParsedRigLoanRow>(StringComparer.Ordinal);
            var captiveMap = new Dictionary<string, ParsedShipCaptiveRow>(StringComparer.Ordinal);

            foreach (string rawLine in lines)
            {
                if (string.IsNullOrWhiteSpace(rawLine)) continue;
                string[] parts = rawLine.Replace("\r", string.Empty).Split('\n');
                for (int p = 0; p < parts.Length; p++)
                {
                    string s = TacSimEconomyPanels.StripRichTags(parts[p]).Trim();
                    if (string.IsNullOrEmpty(s)) continue;

                    var mRigHold = RxAutonomyRigHold.Match(s);
                    if (mRigHold.Success && int.TryParse(mRigHold.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rhSlot))
                    {
                        string verb = mRigHold.Groups[2].Value.ToLowerInvariant();
                        rigPostureMap[rhSlot] = new ParsedRigPostureRow
                        {
                            Slot = rhSlot,
                            Posture = mRigHold.Groups[3].Value.ToUpperInvariant(),
                            Delivery = verb == "already holds" ? "kept" : "direct",
                            StatusText = s
                        };
                        continue;
                    }

                    var mRigRelayed = RxAutonomyRigRelayed.Match(s);
                    if (mRigRelayed.Success && int.TryParse(mRigRelayed.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rrSlot))
                    {
                        rigPostureMap[rrSlot] = new ParsedRigPostureRow
                        {
                            Slot = rrSlot,
                            Posture = mRigRelayed.Groups[2].Value.ToUpperInvariant(),
                            Delivery = "relayed",
                            StatusText = s
                        };
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mRigJammed = RxAutonomyRigJammed.Match(s);
                    if (mRigJammed.Success && int.TryParse(mRigJammed.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rjSlot))
                    {
                        rigPostureMap[rjSlot] = new ParsedRigPostureRow
                        {
                            Slot = rjSlot,
                            Posture = mRigJammed.Groups[2].Value.ToUpperInvariant(),
                            Delivery = "jammed",
                            StatusText = s
                        };
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mShipStatus = RxAutonomyShipStatusLine.Match(s);
                    if (mShipStatus.Success)
                    {
                        desk.ShipPosture = mShipStatus.Groups[1].Value.ToUpperInvariant();
                        desk.ShipPostureStatusText = s;
                        continue;
                    }

                    var mShipHold = RxAutonomyShipHold.Match(s);
                    if (mShipHold.Success && !Regex.IsMatch(mShipHold.Groups[1].Value.Trim(), @"^Rig\s+\d+$", RegexOptions.IgnoreCase))
                    {
                        desk.ShipUnitName = mShipHold.Groups[1].Value.Trim();
                        desk.ShipPosture = mShipHold.Groups[3].Value.ToUpperInvariant();
                        desk.ShipPostureStatusText = s;
                        continue;
                    }

                    var mLoan = RxAutonomyRigLoan.Match(s);
                    if (mLoan.Success && int.TryParse(mLoan.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int loanSlot))
                    {
                        string gid = mLoan.Groups[2].Value;
                        rigLoanMap[$"{loanSlot}:{gid}"] = new ParsedRigLoanRow
                        {
                            Slot = loanSlot,
                            GrantId = gid,
                            Capability = mLoan.Groups[3].Value,
                            Allowed = string.Equals(mLoan.Groups[4].Value, "allowed now", StringComparison.OrdinalIgnoreCase),
                            Delegable = mLoan.Groups[5].Value.StartsWith("delegable", StringComparison.OrdinalIgnoreCase),
                            RawLine = s
                        };
                        if (desk.PendingLoanOffer != null && desk.PendingLoanOffer.Slot == loanSlot)
                            desk.PendingLoanOffer = null;
                        continue;
                    }

                    var mLoanOffer = RxAutonomyRigLoanOffer.Match(s);
                    if (mLoanOffer.Success && int.TryParse(mLoanOffer.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int offerSlot))
                    {
                        desk.PendingLoanOffer = new ParsedPendingRigLoanOffer
                        {
                            Slot = offerSlot,
                            AcceptCommand = $"+tv/{offerSlot}/permissions go",
                            Text = s
                        };
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mCab = RxAutonomyRigCab.Match(s);
                    if (mCab.Success && int.TryParse(mCab.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cabSlot))
                    {
                        string uid = mCab.Groups[3].Value;
                        string st = mCab.Groups[4].Value;
                        desk.ActiveCabConsole = new ParsedRigCabConsole
                        {
                            Slot = cabSlot,
                            Station = st,
                            UnitId = uid,
                            FocusCommand = $"+focus #{uid}/{st}",
                            HandoffCommand = $"@station/handoff #{uid}/{st}"
                        };
                        desk.BayAccessNotice = s;
                        continue;
                    }

                    if (RxAutonomyBayAccess.IsMatch(s))
                    {
                        desk.BayAccessNotice = s;
                        if (s.StartsWith("You step into the vehicle bay and give back your rig billet.", StringComparison.OrdinalIgnoreCase))
                            desk.ActiveCabConsole = null;
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mCap = RxAutonomyCaptiveRow.Match(s);
                    if (mCap.Success)
                    {
                        string cid = mCap.Groups[2].Value;
                        int.TryParse(mCap.Groups[5].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hrs);
                        desk.CaptivesEmpty = false;
                        captiveMap[cid] = new ParsedShipCaptiveRow
                        {
                            Name = mCap.Groups[1].Value.Trim(),
                            Id = cid,
                            Carrier = mCap.Groups[3].Value.Trim(),
                            Condition = mCap.Groups[4].Value.ToLowerInvariant(),
                            HoursHeld = hrs,
                            ReleaseCommand = $"+ship/release #{cid}"
                        };
                        continue;
                    }

                    if (RxAutonomyNoCaptives.IsMatch(s))
                    {
                        captiveMap.Clear();
                        desk.CaptivesEmpty = true;
                        continue;
                    }

                    var mRel = RxAutonomyReleased.Match(s);
                    if (mRel.Success)
                    {
                        string relName = mRel.Groups[1].Value.Trim();
                        string removeKey = null;
                        foreach (var kv in captiveMap)
                        {
                            if (string.Equals(kv.Value.Name, relName, StringComparison.OrdinalIgnoreCase))
                            {
                                removeKey = kv.Key;
                                break;
                            }
                        }
                        if (removeKey != null) captiveMap.Remove(removeKey);
                        desk.LatestNotice = s;
                        continue;
                    }

                    if (RxAutonomyNotice.IsMatch(s))
                        desk.LatestNotice = s;
                }
            }

            var rpList = new List<ParsedRigPostureRow>(rigPostureMap.Values);
            rpList.Sort((a, b) => a.Slot.CompareTo(b.Slot));
            desk.RigPostures.AddRange(rpList);

            var rlList = new List<ParsedRigLoanRow>(rigLoanMap.Values);
            rlList.Sort((a, b) =>
            {
                int c = a.Slot.CompareTo(b.Slot);
                return c != 0 ? c : string.Compare(a.GrantId, b.GrantId, StringComparison.Ordinal);
            });
            desk.RigLoans.AddRange(rlList);

            var capList = new List<ParsedShipCaptiveRow>(captiveMap.Values);
            capList.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.Ordinal));
            desk.Captives.AddRange(capList);

            desk.HasData = !string.IsNullOrEmpty(desk.ShipPosture) ||
                           desk.RigPostures.Count > 0 ||
                           desk.RigLoans.Count > 0 ||
                           desk.PendingLoanOffer != null ||
                           desk.ActiveCabConsole != null ||
                           !string.IsNullOrEmpty(desk.BayAccessNotice) ||
                           desk.Captives.Count > 0 ||
                           desk.CaptivesEmpty ||
                           !string.IsNullOrEmpty(desk.LatestNotice);
            return desk;
        }

        // ── Wave OK: The corridor atlas, the world clock and the rules packs are only read, and the tab shows the server's words ──

        public static readonly string[] ShippedCorridorPresetIds = new[]
        {
            "ceres_stickney",
            "ceres_stickney_direct",
            "stickney_ceres",
            "ceres_aitken",
            "aitken_voltaire",
            "aitken_ligeia",
            "stickney_isidis",
            "ceres_rheasilvia",
            "ceres_commons",
            "ceres_occator"
        };

        private static readonly Regex RxCorridorRouteId = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9_.:@-]{0,63}$",
            RegexOptions.Compiled);

        public static string FormatCorridorShowCommand(string routeId)
        {
            string clean = (routeId ?? string.Empty).Trim();
            return RxCorridorRouteId.IsMatch(clean) ? $"@corridor/show {clean}" : string.Empty;
        }

        public static string FormatCorridorRulesCommand(string routeId)
        {
            string clean = (routeId ?? string.Empty).Trim();
            return RxCorridorRouteId.IsMatch(clean) ? $"@corridor/rules {clean}" : string.Empty;
        }

        public static string FormatCorridorDomainCommand(string routeId)
        {
            string clean = (routeId ?? string.Empty).Trim();
            return RxCorridorRouteId.IsMatch(clean) ? $"@corridor/domain {clean}" : string.Empty;
        }

        public static string FormatWorldTimeShowCommand() => "@tacsim/time show";

        public static string FormatRulesPackListCommand() => "@tacsim/pack list";

        public static string FormatRulesPackShowCommand(string packRef, string cursor = null)
        {
            string clean = (packRef ?? string.Empty).Trim();
            if (!RxCorridorRouteId.IsMatch(clean)) return string.Empty;
            string cur = (cursor ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(cur) && !RxCorridorRouteId.IsMatch(cur)) return string.Empty;
            return string.IsNullOrEmpty(cur) ? $"@tacsim/pack show {clean}" : $"@tacsim/pack show {clean} {cur}";
        }

        // ── Wave OL: Mind License Marketplace, Renewals, Peer Resale, Charter Trading & Counter Publishing ──

        private static readonly Regex RxMindListingCode = new Regex(
            @"^[A-Za-z0-9]{8}$",
            RegexOptions.Compiled);

        public static string FormatMindsNextCommand(string cursorCode)
        {
            string code = (cursorCode ?? string.Empty).Trim();
            return RxMindListingCode.IsMatch(code) ? $"+minds/next {code}" : string.Empty;
        }

        // ── Wave OM: Station Control ──

        private static readonly Regex RxStationBilletRow = new Regex(
            @"^(.+?)\s+[—-]\s+`([^`]+)`\s+\(([^)]+)\)(\s+\[FOCUSED\])?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxStationDriving = new Regex(
            @"^You are (?:directing .+? at|driving)\s+`([^`]+)`\s+on\s+(.+?)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxStationNotice = new Regex(
            @"^(?:You hold no billets\.|You are driving no station\.)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string FormatStationsListCommand() => "+stations";
        public static string FormatStationShowCommand() => "@station/show";

        public static string FormatStationReleaseCommand(string unit, string station) => FormatStationCommand("@station/release", unit, station);

        public static string FormatStationCancelCommand(string unit, string station) => FormatStationCommand("@station/cancel", unit, station);

        public static ParsedStationDesk ParseStationLines(IEnumerable<string> lines)
        {
            var desk = new ParsedStationDesk();
            if (lines == null) return desk;

            var billetMap = new Dictionary<string, ParsedStationBilletRow>(StringComparer.Ordinal);
            var billetOrder = new List<string>();

            foreach (string rawLine in lines)
            {
                if (string.IsNullOrWhiteSpace(rawLine)) continue;
                string[] parts = rawLine.Replace("\r", string.Empty).Split('\n');
                for (int p = 0; p < parts.Length; p++)
                {
                    string s = TacSimEconomyPanels.StripRichTags(parts[p]).Trim();
                    if (string.IsNullOrEmpty(s)) continue;

                    if (string.Equals(s, "You hold no billets.", StringComparison.OrdinalIgnoreCase))
                    {
                        billetMap.Clear();
                        billetOrder.Clear();
                        desk.BilletsEmpty = true;
                        continue;
                    }

                    if (string.Equals(s, "You are driving no station.", StringComparison.OrdinalIgnoreCase))
                    {
                        desk.DrivingStatusText = s;
                        desk.DrivingUnit = string.Empty;
                        desk.DrivingStation = string.Empty;
                        continue;
                    }

                    var mDrv = RxStationDriving.Match(s);
                    if (mDrv.Success)
                    {
                        desk.DrivingStatusText = s;
                        desk.DrivingStation = mDrv.Groups[1].Value.Trim();
                        desk.DrivingUnit = s.StartsWith("You are directing ", StringComparison.OrdinalIgnoreCase)
                            ? string.Empty
                            : mDrv.Groups[2].Value.Trim();
                        continue;
                    }

                    var mBil = RxStationBilletRow.Match(s);
                    if (mBil.Success)
                    {
                        desk.BilletsEmpty = false;
                        string uLbl = mBil.Groups[1].Value.Trim();
                        string st = mBil.Groups[2].Value.Trim();
                        string role = mBil.Groups[3].Value.Trim();
                        // A crew member's seat that the player directs is listed too. It is left with `+seat/leave`.
                        bool ownBillet = !role.StartsWith("seat: ", StringComparison.OrdinalIgnoreCase);
                        string key = $"{uLbl}:{st}";
                        if (!billetMap.ContainsKey(key)) billetOrder.Add(key);
                        billetMap[key] = new ParsedStationBilletRow
                        {
                            UnitLabel = uLbl,
                            Station = st,
                            Role = role,
                            Focused = mBil.Groups[4].Success && !string.IsNullOrEmpty(mBil.Groups[4].Value),
                            FocusCommand = ownBillet ? FormatStationFocusCommand(uLbl, st) : string.Empty,
                            ReleaseCommand = ownBillet ? FormatStationReleaseCommand(uLbl, st) : string.Empty,
                            CancelCommand = ownBillet ? FormatStationCancelCommand(uLbl, st) : string.Empty
                        };
                        continue;
                    }

                    if (RxStationNotice.IsMatch(s))
                        desk.LatestNotice = s;
                }
            }

            for (int i = 0; i < billetOrder.Count; i++) desk.Billets.Add(billetMap[billetOrder[i]]);

            desk.HasData = desk.Billets.Count > 0 ||
                           desk.BilletsEmpty ||
                           !string.IsNullOrEmpty(desk.DrivingStatusText) ||
                           !string.IsNullOrEmpty(desk.LatestNotice);
            return desk;
        }

        // -------------------------------------------------------------------
        // Wave ON: Carrier Journeys (@journey/*) & Mind Workshop / Proving / Doctrine (@mind/*)
        // -------------------------------------------------------------------

        public static readonly string[] MindDoctrinePresets = new[]
        {
            "Line", "Sentry", "Sniper", "Skirmisher", "Hunter", "Rearguard"
        };

        public static readonly string[] MindProvingScenarios = new[]
        {
            "DUEL", "MUSTER", "HOLD"
        };

        private static string CleanSingleLineToken(string raw, int maxLen = 80)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = Regex.Replace(raw, @"[\r\n\t]+", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length > maxLen ? s.Substring(0, maxLen) : s;
        }

        private static string CleanPositiveIntStr(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            return Regex.IsMatch(s, @"^[1-9]\d*$") ? s : string.Empty;
        }

        private static string QuoteMindProveRef(string raw)
        {
            string clean = CleanSingleLineToken(raw, 120);
            if (string.IsNullOrEmpty(clean)) return string.Empty;
            if (Regex.IsMatch(clean, @"[\s""\\]"))
                return "\"" + clean.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            return clean;
        }

        public static string FormatJourneyListCommand() => "@journey";

        public static string FormatJourneyShowCommand(string carrier)
        {
            string c = CleanSingleLineToken(carrier, 64);
            if (string.IsNullOrEmpty(c) || c.IndexOf('=') >= 0) return string.Empty;
            return $"@journey/show {c}";
        }

        /// <summary>An authored route goes by its id alone; the server takes a place list only from staff, for a route of their own.</summary>
        public static string FormatJourneyPlanCommand(string carrier, string routeId, string legsSpec)
        {
            string c = CleanSingleLineToken(carrier, 64);
            string r = CleanSingleLineToken(routeId, 64);
            string l = CleanSingleLineToken(legsSpec, 160);
            if (string.IsNullOrEmpty(c) || string.IsNullOrEmpty(r)) return string.Empty;
            if (c.IndexOf('=') >= 0 || Regex.IsMatch(r, @"\s")) return string.Empty;
            return $"@journey/plan {c}={r} {l}".TrimEnd();
        }

        public static string FormatMindDoctrineCommand(string preset = "")
        {
            string p = CleanSingleLineToken(preset, 24);
            for (int i = 0; i < MindDoctrinePresets.Length; i++)
            {
                if (string.Equals(MindDoctrinePresets[i], p, StringComparison.OrdinalIgnoreCase))
                    return $"@mind/doctrine {MindDoctrinePresets[i]}";
            }
            return "@mind/doctrine";
        }

        public static string FormatMindProveCommand(
            string candidate,
            string opponent,
            int games = 30,
            string scenario = "MUSTER",
            int teamSize = 1,
            string seed = "")
        {
            string left = QuoteMindProveRef(candidate);
            string right = QuoteMindProveRef(opponent);
            if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right)) return string.Empty;
            int g = Math.Max(10, Math.Min(100, games));
            if (g % 2 != 0) g = Math.Min(100, g + 1);
            string scen = "MUSTER";
            string sClean = CleanSingleLineToken(scenario, 16).ToUpperInvariant();
            for (int i = 0; i < MindProvingScenarios.Length; i++)
            {
                if (MindProvingScenarios[i] == sClean) { scen = MindProvingScenarios[i]; break; }
            }
            int sz = Math.Max(1, Math.Min(6, teamSize));
            string seedStr = (seed ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(seedStr))
            {
                if (!Regex.IsMatch(seedStr, @"^\d{1,20}$")) return string.Empty;
                return $"@mind/prove {left} VS {right} {g} {scen} {sz}v{sz} SEED {seedStr}";
            }
            return $"@mind/prove {left} VS {right} {g} {scen} {sz}v{sz}";
        }

        public static string FormatMindCancelCommand(string runId)
        {
            string id = CleanPositiveIntStr(runId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@mind/cancel {id}";
        }

        public static string FormatMindForgetCommand(string runId)
        {
            string id = CleanPositiveIntStr(runId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@mind/forget {id}";
        }

        private static readonly Regex RxJourneyListRow = new Regex(
            @"^#(\d+)\s+(.+?)\s+on\s+`([^`]+)`\s+[—-]\s+(.+?),\s+leg\s+(\d+)/(\d+)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxJourneyDetailHead = new Regex(
            @"^(Carrier|Planned)\s+journey\s+#(\d+)\s+for\s+(.+?)\s+on\s+route\s+`([^`]+)`\s+[—-]\s+(.+?),\s+leg\s+(\d+)/(\d+)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxJourneyLegRow = new Regex(
            @"^(\*)?\s*leg\s+(\d+)\s*(?:→|->)\s*(.+?)\s+\((\d+)s,\s+IC\s+([^)]+)\)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxJourneyDest = new Regex(
            @"^destination:\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxJourneyAnomaly = new Regex(
            @"^ANOMALY:\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxJourneyCommitHint = new Regex(
            @"^Nothing was written\.\s+(@journey/depart\s+#\d+=\S.+?)\s+commits it\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxJourneyDepartReceipt = new Regex(
            @"^.+?\s+departs on journey\s+#\d+:\s+\d+\s+leg\(s\),\s+\d+\s+record\(s\)\s+aboard,\s+due at IC\s+.+\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        public static ParsedJourneyDesk ParseJourneyLines(IEnumerable<string> lines)
        {
            var desk = new ParsedJourneyDesk();
            if (lines == null) return desk;

            var journeyMap = new Dictionary<string, ParsedCarrierJourneyRow>(StringComparer.Ordinal);
            var journeyOrder = new List<string>();

            foreach (string rawLine in lines)
            {
                if (string.IsNullOrWhiteSpace(rawLine)) continue;
                string stripped = TacSimEconomyPanels.StripRichTags(rawLine);
                string[] sublines = stripped.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int si = 0; si < sublines.Length; si++)
                {
                    string s = sublines[si].Trim();
                    if (string.IsNullOrEmpty(s)) continue;

                    if (string.Equals(s, "No carrier journeys.", StringComparison.OrdinalIgnoreCase))
                    {
                        journeyMap.Clear();
                        journeyOrder.Clear();
                        desk.JourneysEmpty = true;
                        desk.LatestNotice = s;
                        continue;
                    }
                    if (string.Equals(s, "No journey.", StringComparison.OrdinalIgnoreCase))
                    {
                        desk.JourneyDetail = null;
                        desk.LatestNotice = s;
                        continue;
                    }
                    if (string.Equals(s, "Carrier journeys:", StringComparison.OrdinalIgnoreCase))
                    {
                        journeyMap.Clear();
                        journeyOrder.Clear();
                        desk.JourneysEmpty = false;
                        continue;
                    }

                    var mJRow = RxJourneyListRow.Match(s);
                    if (mJRow.Success)
                    {
                        desk.JourneysEmpty = false;
                        string id = mJRow.Groups[1].Value;
                        string carrier = mJRow.Groups[2].Value.Trim();
                        int.TryParse(mJRow.Groups[5].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cur);
                        int.TryParse(mJRow.Groups[6].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int tot);
                        if (!journeyMap.ContainsKey(id)) journeyOrder.Add(id);
                        journeyMap[id] = new ParsedCarrierJourneyRow
                        {
                            Id = id,
                            Carrier = carrier,
                            RouteId = mJRow.Groups[3].Value.Trim(),
                            State = mJRow.Groups[4].Value.Trim(),
                            Cursor = cur,
                            TotalLegs = tot,
                            ShowCommand = $"@journey/show {carrier}"
                        };
                        continue;
                    }

                    var mJDet = RxJourneyDetailHead.Match(s);
                    if (mJDet.Success)
                    {
                        int.TryParse(mJDet.Groups[6].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cur);
                        int.TryParse(mJDet.Groups[7].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int tot);
                        desk.JourneyDetail = new ParsedCarrierJourneyDetail
                        {
                            IsPlanned = string.Equals(mJDet.Groups[1].Value, "Planned", StringComparison.OrdinalIgnoreCase),
                            Id = mJDet.Groups[2].Value,
                            Carrier = mJDet.Groups[3].Value.Trim(),
                            RouteId = mJDet.Groups[4].Value.Trim(),
                            State = mJDet.Groups[5].Value.Trim(),
                            Cursor = cur,
                            TotalLegs = tot
                        };
                        continue;
                    }

                    var mJLeg = RxJourneyLegRow.Match(s);
                    if (mJLeg.Success && desk.JourneyDetail != null)
                    {
                        int.TryParse(mJLeg.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx);
                        int.TryParse(mJLeg.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int secs);
                        desk.JourneyDetail.Legs.Add(new ParsedCarrierJourneyLeg
                        {
                            Completed = mJLeg.Groups[1].Success && !string.IsNullOrEmpty(mJLeg.Groups[1].Value),
                            Index = idx > 0 ? idx : desk.JourneyDetail.Legs.Count + 1,
                            Place = mJLeg.Groups[3].Value.Trim(),
                            Secs = secs,
                            DueIc = mJLeg.Groups[5].Value.Trim()
                        });
                        continue;
                    }

                    var mJDest = RxJourneyDest.Match(s);
                    if (mJDest.Success && desk.JourneyDetail != null)
                    {
                        desk.JourneyDetail.Destination = mJDest.Groups[1].Value.Trim();
                        continue;
                    }

                    var mJAnom = RxJourneyAnomaly.Match(s);
                    if (mJAnom.Success && desk.JourneyDetail != null)
                    {
                        desk.JourneyDetail.Anomaly = mJAnom.Groups[1].Value.Trim();
                        continue;
                    }

                    var mJCommit = RxJourneyCommitHint.Match(s);
                    if (mJCommit.Success)
                    {
                        if (desk.JourneyDetail != null)
                            desk.JourneyDetail.CommitDepartCommand = mJCommit.Groups[1].Value.Trim();
                        desk.LatestNotice = s;
                        continue;
                    }

                    if (RxJourneyDepartReceipt.IsMatch(s))
                    {
                        desk.LatestNotice = s;
                        if (desk.JourneyDetail != null && desk.JourneyDetail.IsPlanned)
                            desk.JourneyDetail.CommitDepartCommand = string.Empty;
                        continue;
                    }

                }
            }

            for (int i = 0; i < journeyOrder.Count; i++) desk.Journeys.Add(journeyMap[journeyOrder[i]]);

            desk.HasData = desk.Journeys.Count > 0 ||
                           desk.JourneysEmpty ||
                           desk.JourneyDetail != null ||
                           !string.IsNullOrEmpty(desk.LatestNotice);
            return desk;
        }

        // -------------------------------------------------------------------
        // A report of a sensor contact (+order/report), for the World window
        // -------------------------------------------------------------------

        public static string FormatOrderReportCommand(string recipient, string contactIdPrefix)
        {
            string rcpt = CleanSingleLineToken(recipient, 64);
            string cid = (contactIdPrefix ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(rcpt) || rcpt.IndexOf('=') >= 0 || !Regex.IsMatch(cid, @"^[0-9a-f]{4,32}$"))
                return string.Empty;
            return $"+order/report {rcpt}={cid}";
        }

        // -------------------------------------------------------------------
        // Wave OP: Declared Operations (@op/*)
        // -------------------------------------------------------------------

        public static readonly string[] OperationTermFields = new[]
        {
            "objective", "objective.kind", "target", "targets",
            "stake.front", "stake.outcome", "stakes",
            "bond", "bond.forfeit", "side", "sides",
            "defender", "defenders", "visibility", "notice", "window"
        };

        private static string NormalizeOperationId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim().ToLowerInvariant();
            if (s.StartsWith("op", StringComparison.Ordinal)) s = s.Substring(2);
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            return Regex.IsMatch(s, @"^[1-9]\d*$") ? $"op{s}" : string.Empty;
        }

        public static string FormatOpListCommand() => "@op/list";

        public static string FormatOpShowCommand(string opId, string verbosity = "full")
        {
            string op = NormalizeOperationId(opId);
            if (string.IsNullOrEmpty(op)) return string.Empty;
            string v = (verbosity ?? "full").Trim().ToLowerInvariant();
            if (v == "brief") return $"@op/brief {op}";
            if (v == "normal") return $"@op/show {op}";
            return $"@op/full {op}";
        }

        public static string FormatOpDeclareCommand(string objectiveSummary)
        {
            string obj = CleanSingleLineToken(objectiveSummary, 160);
            if (string.IsNullOrEmpty(obj) || obj.IndexOf('=') >= 0) return string.Empty;
            return $"@op/declare {obj}";
        }

        public static string FormatOpTermsCommand(string opId, string field, string value)
        {
            string op = NormalizeOperationId(opId);
            string f = (field ?? string.Empty).Trim().ToLowerInvariant();
            string val = CleanSingleLineToken(value, 160);
            if (string.IsNullOrEmpty(op) || string.IsNullOrEmpty(val)) return string.Empty;
            if (Array.IndexOf(OperationTermFields, f) < 0) return string.Empty;
            return $"@op/terms {op}/{f}={val}";
        }

        public static string FormatOpActivateCommand(string opId)
        {
            string op = NormalizeOperationId(opId);
            return string.IsNullOrEmpty(op) ? string.Empty : $"@op/activate {op}";
        }

        public static string FormatOpJoinCommand(string opId, string unitId)
        {
            string op = NormalizeOperationId(opId);
            string u = CleanPositiveIntStr(unitId);
            if (string.IsNullOrEmpty(op) || string.IsNullOrEmpty(u)) return string.Empty;
            return $"@op/join {op}=#{u}";
        }

        public static string FormatOpWithdrawCommand(string opId, string unitId)
        {
            string op = NormalizeOperationId(opId);
            string u = CleanPositiveIntStr(unitId);
            if (string.IsNullOrEmpty(op) || string.IsNullOrEmpty(u)) return string.Empty;
            return $"@op/withdraw {op}=#{u}";
        }

        public static string FormatOpConcedeFailureCommand(string opId)
        {
            string op = NormalizeOperationId(opId);
            return string.IsNullOrEmpty(op) ? string.Empty : $"@op/resolve {op}=failure";
        }

        private static readonly Regex RxOpHeadRow = new Regex(
            @"^Operation\s+(op\d+)(?:\s+declared by\s+(\S+))?:\s+window\s+(-?\d+)-(-?\d+),\s+notice\s+(-?\d+)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxOpDeclaredReceipt = new Regex(
            @"^Operation\s+(op\d+)\s+declared\.\s+Set its terms with\s+`@op/terms\s+op\d+/<field>=<value>`\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxOpStateRow = new Regex(@"^State:\s+(.+?)\.$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxOpObjectiveRow = new Regex(@"^Objective:\s+(.+?)\.$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxOpParticipantsRow = new Regex(@"^Participants:\s+(.+?)\.$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxOpLegalTargetsRow = new Regex(@"^Legal targets:\s+(.+?)\.$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxOpStakesRow = new Regex(@"^Stakes:\s+(\d+)\.$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxOpBondRow = new Regex(@"^Bond:\s+(.+?)\.$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxOpResolvingRow = new Regex(@"^Resolving:\s+(.+?)\.$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxCampaignForcesOpsNotice = new Regex(
            @"^(?:No operations are declared\.|No such operation\.|Operation op\d+:\s+.+\.|Operation op\d+ activated;|Operation op\d+ is resolving as |Notice runs from now:|Those terms froze when the operation was activated|That operation is already activated\.|That operation is already resolved\.|That operation has not been activated yet|That operation is no longer taking units\.|That account cannot fund the bond|That unit is not committed to it\.|#\d+ is already committed|Permission denied\.)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static ParsedCampaignForcesAndOpsDesk ParseCampaignForcesAndOpsLines(IEnumerable<string> lines)
        {
            var desk = new ParsedCampaignForcesAndOpsDesk();
            if (lines == null) return desk;

            var opMap = new Dictionary<string, ParsedCampaignOperationRow>(StringComparer.OrdinalIgnoreCase);
            var opOrder = new List<string>();
            ParsedCampaignOperationRow activeOp = null;

            foreach (string rawLine in lines)
            {
                if (string.IsNullOrWhiteSpace(rawLine)) continue;
                string stripped = TacSimEconomyPanels.StripRichTags(rawLine);
                string[] sublines = stripped.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int si = 0; si < sublines.Length; si++)
                {
                    string s = sublines[si].Trim();
                    if (string.IsNullOrEmpty(s)) continue;

                    if (string.Equals(s, "No operations are declared.", StringComparison.OrdinalIgnoreCase))
                    {
                        opMap.Clear();
                        opOrder.Clear();
                        desk.OperationsEmpty = true;
                        activeOp = null;
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mOpHead = RxOpHeadRow.Match(s);
                    if (mOpHead.Success)
                    {
                        desk.OperationsEmpty = false;
                        string id = mOpHead.Groups[1].Value.ToLowerInvariant();
                        opMap.TryGetValue(id, out var existing);
                        if (existing == null) opOrder.Add(id);
                        string st = existing != null ? existing.State : string.Empty;
                        var row = new ParsedCampaignOperationRow
                        {
                            Id = id,
                            DeclaredBy = mOpHead.Groups[2].Success ? mOpHead.Groups[2].Value : (existing != null ? existing.DeclaredBy : string.Empty),
                            WindowOpen = mOpHead.Groups[3].Value,
                            WindowClose = mOpHead.Groups[4].Value,
                            NoticeAt = mOpHead.Groups[5].Value,
                            NoticeOnly = false,
                            State = st,
                            Objective = existing != null ? existing.Objective : string.Empty,
                            ParticipantsText = existing != null ? existing.ParticipantsText : string.Empty,
                            LegalTargetsText = existing != null ? existing.LegalTargetsText : string.Empty,
                            StakesCount = existing != null ? existing.StakesCount : null,
                            BondText = existing != null ? existing.BondText : string.Empty,
                            ResolvingText = existing != null ? existing.ResolvingText : string.Empty,
                            ShowFullCommand = $"@op/full {id}",
                            ActivateCommand = !string.IsNullOrEmpty(st) && Regex.IsMatch(st, @"^declared\b", RegexOptions.IgnoreCase) ? $"@op/activate {id}" : string.Empty,
                            ConcedeCommand = !string.IsNullOrEmpty(st) && Regex.IsMatch(st, @"^(?:activated|running)\b", RegexOptions.IgnoreCase) ? $"@op/resolve {id}=failure" : string.Empty
                        };
                        opMap[id] = row;
                        activeOp = row;
                        continue;
                    }

                    var mOpDecl = RxOpDeclaredReceipt.Match(s);
                    if (mOpDecl.Success)
                    {
                        desk.LatestDeclaredOpId = mOpDecl.Groups[1].Value.ToLowerInvariant();
                        desk.LatestNotice = s;
                        continue;
                    }

                    if (string.Equals(s, "You are entitled to defend within that window. No further detail is disclosed.", StringComparison.OrdinalIgnoreCase) && activeOp != null)
                    {
                        activeOp.NoticeOnly = true;
                        continue;
                    }

                    var mOpState = RxOpStateRow.Match(s);
                    if (mOpState.Success && activeOp != null)
                    {
                        string st = mOpState.Groups[1].Value.Trim();
                        activeOp.State = st;
                        activeOp.ActivateCommand = Regex.IsMatch(st, @"^declared\b", RegexOptions.IgnoreCase) ? $"@op/activate {activeOp.Id}" : string.Empty;
                        activeOp.ConcedeCommand = Regex.IsMatch(st, @"^(?:activated|running)\b", RegexOptions.IgnoreCase) ? $"@op/resolve {activeOp.Id}=failure" : string.Empty;
                        continue;
                    }

                    var mOpObj = RxOpObjectiveRow.Match(s);
                    if (mOpObj.Success && activeOp != null) { activeOp.Objective = mOpObj.Groups[1].Value.Trim(); continue; }
                    var mOpPart = RxOpParticipantsRow.Match(s);
                    if (mOpPart.Success && activeOp != null) { activeOp.ParticipantsText = mOpPart.Groups[1].Value.Trim(); continue; }
                    var mOpTgt = RxOpLegalTargetsRow.Match(s);
                    if (mOpTgt.Success && activeOp != null) { activeOp.LegalTargetsText = mOpTgt.Groups[1].Value.Trim(); continue; }
                    var mOpStakes = RxOpStakesRow.Match(s);
                    if (mOpStakes.Success && activeOp != null && int.TryParse(mOpStakes.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int stCnt))
                    {
                        activeOp.StakesCount = stCnt;
                        continue;
                    }
                    var mOpBond = RxOpBondRow.Match(s);
                    if (mOpBond.Success && activeOp != null) { activeOp.BondText = mOpBond.Groups[1].Value.Trim(); continue; }
                    var mOpRes = RxOpResolvingRow.Match(s);
                    if (mOpRes.Success && activeOp != null) { activeOp.ResolvingText = mOpRes.Groups[1].Value.Trim(); continue; }

                    if (RxCampaignForcesOpsNotice.IsMatch(s))
                        desk.LatestNotice = s;
                }
            }

            for (int i = 0; i < opOrder.Count; i++) desk.Operations.Add(opMap[opOrder[i]]);

            desk.HasData = desk.Operations.Count > 0 ||
                           desk.OperationsEmpty ||
                           !string.IsNullOrEmpty(desk.LatestDeclaredOpId) ||
                           !string.IsNullOrEmpty(desk.LatestNotice);
            return desk;
        }

        // -------------------------------------------------------------------
        // Wave OQ: Live Refining Profit Analyzer ("Smelt vs Sell Raw"),
        //          Corridor Hazard-Adjusted Trade Advisor, & Bay Triage Presets
        // -------------------------------------------------------------------

        public static readonly RefiningChainDef[] RefiningChains = Array.ConvertAll(
            new[] { "metals", "volatiles", "carbon_feedstock", "structural_alloys", "fittings" },
            id =>
            {
                var recipe = Ref.RecipeOf(id);
                return new RefiningChainDef(id, recipe.Label, recipe.Inputs, recipe.Output, recipe.OutputQty, recipe.WorkUnits);
            });

        private static readonly HashSet<string> CorridorVenueWordSet = new HashSet<string>(Ref.PortIds, StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, string> ShippedCorridorHazardHints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ceres_stickney", $"hazard {Ref.Int("routes", "ceres_stickney", "hazard")} / interdict {Ref.Int("routes", "ceres_stickney", "interdiction")}" },
            { "ceres_stickney_direct", "direct" },
            { "stickney_ceres", $"{Ref.Int("routes", "stickney_ceres", "legs")} legs" },
            { "ceres_aitken", "Ceres -> Luna" },
            { "aitken_voltaire", "Luna -> Deimos" },
            { "aitken_ligeia", "Luna -> Titan (outer)" },
            { "stickney_isidis", "Phobos -> Mars surface" },
            { "ceres_rheasilvia", "Ceres -> Vesta" },
            { "ceres_commons", "local extraction" },
            { "ceres_occator", "local extraction" }
        };

        private static string NormalizeGoodSlug(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            return Regex.Replace(raw.Trim().ToLowerInvariant(), @"[\s-]+", "_");
        }

        public static string FormatMinorCreditsCompact(long minor)
        {
            string sign = minor < 0 ? "-" : string.Empty;
            long abs = minor < 0 ? -minor : minor;
            long whole = abs / 100L;
            long frac = abs % 100L;
            return frac == 0L
                ? $"{sign}{whole.ToString("N0", CultureInfo.InvariantCulture)}cr"
                : $"{sign}{whole.ToString("N0", CultureInfo.InvariantCulture)}.{frac:00}cr";
        }

        private static void AddQuantities(Dictionary<string, int> map, IReadOnlyList<HoldCargoLot> lots)
        {
            if (lots == null) return;
            for (int i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                if (lot == null || lot.Quantity <= 0) continue;
                string slug = NormalizeGoodSlug(!string.IsNullOrEmpty(lot.GoodId) ? lot.GoodId : lot.Label);
                if (string.IsNullOrEmpty(slug)) continue;
                map.TryGetValue(slug, out int cur);
                map[slug] = cur + lot.Quantity;
            }
        }

        /// <summary>What the player owns, sealed lots included, in the hold and in the locker.</summary>
        private static Dictionary<string, int> CollectStowedQuantities(TacSimTradeAndShipState trade)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            AddQuantities(map, trade?.CargoLots);
            AddQuantities(map, trade?.SupplyLots);
            if (trade != null && trade.PortLockerOpen) AddQuantities(map, trade.PortLockerItems);
            return map;
        }

        /// <summary>The player's credits, or null while the server has sent no balance. Zero is a balance.</summary>
        private static long? KnownCreditsMinor(TacSimTradeAndShipState trade) =>
            trade != null && trade.HasCreditBalance ? (long?)Math.Max(0L, trade.CreditsMinor) : null;

        /// <summary>How many units the player can pay for: no limit only while the balance is unknown.</summary>
        private static int AffordableUnits(long? creditsMinor, long unitMinor) =>
            creditsMinor.HasValue && unitMinor > 0L
                ? (int)Math.Min(int.MaxValue, creditsMinor.Value / unitMinor)
                : int.MaxValue;

        /// <summary>
        /// The `@inv/move` of up to <paramref name="wantQty"/> of a good from the locker to the hold docked
        /// here, or empty when none of it can move.
        /// </summary>
        private static string LockerToHoldCommand(TacSimTradeAndShipState trade, string goodSlug, int wantQty, out int qty)
        {
            qty = 0;
            if (trade == null || !trade.IsShipDockedHere || !trade.PortLockerOpen) return string.Empty;
            string target = NormalizeGoodSlug(goodSlug);
            for (int i = 0; i < trade.PortLockerItems.Count; i++)
            {
                var lot = trade.PortLockerItems[i];
                if (lot == null || NormalizeGoodSlug(lot.GoodId) != target) continue;
                qty = Math.Min(wantQty, lot.MovableQuantity);
                if (trade.HoldMassLimitKg > 0L && lot.UnitMassKg > 0)
                    qty = (int)Math.Min(qty, Math.Max(0L, trade.HoldMassLimitKg - trade.HoldMassKg) / lot.UnitMassKg);
                if (trade.HoldVolumeLimitL > 0L && lot.UnitVolumeL > 0)
                    qty = (int)Math.Min(qty, Math.Max(0L, trade.HoldVolumeLimitL - trade.HoldVolumeL) / lot.UnitVolumeL);
                return TacSimTradeAndShipState.FormatVaultMoveCommand(trade.PortLockerVaultId, trade.ShipHoldVaultId, lot.GoodId, qty);
            }
            return string.Empty;
        }

        private struct LocalSale
        {
            /// <summary>From the hold docked here.</summary>
            public int SellQty;
            public string SellCommand;
            /// <summary>From the locker by name, into what the hold leaves of a player's own bid.</summary>
            public int LockerSellQty;
            public string SellLockerCommand;
            /// <summary>To the hold, for a port house's bid: it takes no goods from a locker.</summary>
            public int LoadQty;
            public string LoadCommand;
        }

        /// <summary>
        /// What the player can sell of a good into <paramref name="bid"/> now, and where the server takes it from.
        /// </summary>
        private static LocalSale PlanLocalSale(TacSimTradeAndShipState trade, string goodSlug, MarketListingRow bid)
        {
            var sale = new LocalSale { SellCommand = string.Empty, SellLockerCommand = string.Empty, LoadCommand = string.Empty };
            if (trade == null || bid == null || bid.ListingId == 0UL) return sale;
            int Sellable(IEnumerable<HoldCargoLot> lots) =>
                TacSimTradeAndShipState.UnitsOf(lots, goodSlug, lot => lot.SellableQuantity);
            int wanted = Math.Max(0, bid.Quantity);
            if (trade.IsShipDockedHere) sale.SellQty = Math.Min(Sellable(trade.HoldStock), wanted);
            if (sale.SellQty > 0)
                sale.SellCommand = TacSimTradeAndShipState.FormatOneClickSellCommand(bid.ListingId, sale.SellQty, sellAll: false);
            int left = wanted - sale.SellQty;
            if (!bid.IsPersonal)
            {
                sale.LoadCommand = LockerToHoldCommand(trade, goodSlug, left, out sale.LoadQty);
            }
            else if (trade.PortLockerVaultId > 0UL)
            {
                sale.LockerSellQty = Math.Min(Sellable(trade.LockerStock), left);
                if (sale.LockerSellQty > 0)
                    sale.SellLockerCommand = TacSimTradeAndShipState.FormatOneClickSellCommand(bid.ListingId, sale.LockerSellQty, sellAll: false, fromVaultId: trade.PortLockerVaultId);
            }
            return sale;
        }

        /// <summary>The funded bids for a good at this port, best price first.</summary>
        private static List<PricedUnits> LocalBidLevels(TacSimTradeAndShipState trade, string goodSlug)
        {
            var levels = new List<PricedUnits>();
            if (trade?.Listings == null) return levels;
            string target = NormalizeGoodSlug(goodSlug);
            for (int i = 0; i < trade.Listings.Count; i++)
            {
                var row = trade.Listings[i];
                if (row == null || !row.IsWantedBid || !row.IsFunded || row.UnitPriceMinor <= 0L) continue;
                if (NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName) != target) continue;
                levels.Add(new PricedUnits(row.UnitPriceMinor, row.Quantity));
            }
            levels.Sort((a, b) => b.UnitMinor.CompareTo(a.UnitMinor));
            return levels;
        }

        /// <summary>
        /// What <paramref name="qty"/> units fetch at the one port that pays the most for them, no more at a
        /// price than are wanted at it: the bids of this port, or another port's best bid from the bulletin.
        /// </summary>
        private static bool TryBestSaleForGood(
            TacSimTradeAndShipState trade,
            string goodSlug,
            int qty,
            out long valueMinor,
            out long unitMinor,
            out string portName)
        {
            long bestValue = -1L;
            long bestUnit = 0L;
            string bestPort = "Local";
            void Consider(string port, IReadOnlyList<PricedUnits> levels)
            {
                if (levels.Count == 0) return;
                long value = PricedUnits.PriceFromBook(levels, qty, out _);
                if (value <= bestValue) return;
                bestValue = value;
                bestUnit = levels[0].UnitMinor;
                bestPort = port;
            }
            Consider(HereName(trade), LocalBidLevels(trade, goodSlug));
            string target = NormalizeGoodSlug(goodSlug);
            if (trade?.BulletinByGood != null)
            {
                foreach (var kv in trade.BulletinByGood)
                {
                    if (NormalizeGoodSlug(kv.Key) != target || kv.Value == null) continue;
                    for (int i = 0; i < kv.Value.Count; i++)
                    {
                        var q = kv.Value[i];
                        if (q == null || !q.BestBidMinor.HasValue || q.BestBidMinor.Value <= 0L) continue;
                        Consider(
                            !string.IsNullOrEmpty(q.PortName) ? q.PortName : (!string.IsNullOrEmpty(q.PortId) ? q.PortId : q.Venue),
                            new[] { new PricedUnits(q.BestBidMinor.Value, q.BidQuantity) });
                    }
                }
            }
            valueMinor = Math.Max(0L, bestValue);
            unitMinor = bestUnit;
            portName = bestPort;
            return bestUnit > 0L;
        }

        private static long BestSaleValueMinor(TacSimTradeAndShipState trade, string goodSlug, int qty) =>
            TryBestSaleForGood(trade, goodSlug, qty, out long value, out _, out _) ? value : 0L;

        private static bool TryBestBidUnit(TacSimTradeAndShipState trade, string goodSlug, out long unitMinor) =>
            TryBestSaleForGood(trade, goodSlug, 1, out _, out unitMinor, out _);

        private static readonly int PartBuybackCap = Ref.PostedBid("ceres", "tacsim.part.weapon.cannon_105").Cap;

        /// <summary>
        /// What this port pays for a batch of parts now, into the bids that it can still pay. A bid that is
        /// filled or unfunded stays on the board and buys nothing. The list bid stands in only for a part
        /// with no bid on the board that has been read.
        /// </summary>
        private static long PortPartSaleMinor(
            TacSimTradeAndShipState trade,
            string partId,
            long listBidMinor,
            int outputQty,
            out long unitMinor,
            out int sellableQty,
            out bool bidHere)
        {
            long postedMinor = 0L;
            if (trade?.Listings != null)
            {
                foreach (var row in trade.Listings)
                {
                    if (row != null && row.IsWantedBid && NormalizeGoodSlug(row.GoodCode) == NormalizeGoodSlug(partId))
                        postedMinor = Math.Max(postedMinor, row.UnitPriceMinor);
                }
            }
            var levels = LocalBidLevels(trade, partId);
            bidHere = postedMinor > 0L;
            if (!bidHere) levels.Add(new PricedUnits(listBidMinor, PartBuybackCap));
            unitMinor = levels.Count > 0 ? levels[0].UnitMinor : postedMinor;
            return PricedUnits.PriceFromBook(levels, outputQty, out sellableQty);
        }

        /// <summary>
        /// What an estimate from market prices leaves out. Only the server has a works's fee and a hull's whole bill:
        /// `+works/quote` and `+yard/quote` give them.
        /// </summary>
        public const string BeforeWorksFee = TacSimTradeAndShipState.BeforeWorksFee;
        public const string BulkMaterialsOnly = "bulk materials only, without the hull's parts and the yard fee";

        public static List<RefiningMarginRow> AnalyzeRefiningMargins(TacSimTradeAndShipState trade)
        {
            var stowed = CollectStowedQuantities(trade);
            var rows = new List<RefiningMarginRow>(RefiningChains.Length);
            for (int c = 0; c < RefiningChains.Length; c++)
            {
                var chain = RefiningChains[c];
                int stowedBatches = int.MaxValue;
                long sellRawTotal = 0L;
                bool hasAllRawBids = true;
                long buyInputTotal = 0L;
                bool hasAllAsks = true;
                var inParts = new string[chain.Inputs.Length];

                for (int i = 0; i < chain.Inputs.Length; i++)
                {
                    string g = chain.Inputs[i].Good;
                    int req = chain.Inputs[i].Qty;
                    inParts[i] = $"{req} {g}";
                    stowed.TryGetValue(g, out int have);
                    stowedBatches = Math.Min(stowedBatches, have / Math.Max(1, req));

                    if (TryBestSaleForGood(trade, g, req, out long rawValue, out _, out _))
                        sellRawTotal += rawValue;
                    else
                        hasAllRawBids = false;

                    buyInputTotal += PricedUnits.PriceFromBook(AsksHere(trade, g), req, out int forSale);
                    if (forSale < req) hasAllAsks = false;
                }
                if (stowedBatches == int.MaxValue) stowedBatches = 0;

                long? outputValue = null;
                string bestOutPort = string.Empty;
                if (TryBestSaleForGood(trade, chain.OutputGood, chain.OutputQty, out long outValue, out _, out string outPort))
                {
                    outputValue = outValue;
                    bestOutPort = outPort;
                }

                long? sellRaw = hasAllRawBids ? (long?)sellRawTotal : null;
                long? buyInput = hasAllAsks ? (long?)buyInputTotal : null;
                long? smeltDelta = (outputValue.HasValue && sellRaw.HasValue) ? (long?)(outputValue.Value - sellRaw.Value) : null;
                long? buyDelta = (outputValue.HasValue && buyInput.HasValue) ? (long?)(outputValue.Value - buyInput.Value) : null;
                long? perWu = smeltDelta.HasValue ? (long?)TacSimTradeAndShipState.RoundHalfUp((double)smeltDelta.Value / Math.Max(1, chain.WorkUnits)) : null;

                string verdict = "no_quote";
                if (smeltDelta.HasValue) verdict = smeltDelta.Value > 0L ? "ask_fee" : "sell_raw";
                else if (buyDelta.HasValue) verdict = buyDelta.Value > 0L ? "ask_fee" : "sell_raw";

                int recBatches = Math.Max(1, stowedBatches);
                rows.Add(new RefiningMarginRow
                {
                    RecipeId = chain.Id,
                    Label = chain.Label,
                    InputsSummary = string.Join(" + ", inParts),
                    OutputSummary = $"{chain.OutputQty} {chain.OutputGood}",
                    WorkUnits = chain.WorkUnits,
                    StowedBatches = stowedBatches,
                    SellRawValueMinor = sellRaw,
                    BuyInputCostMinor = buyInput,
                    OutputValueMinor = outputValue,
                    BestOutputPort = bestOutPort,
                    SmeltVsRawDeltaMinor = smeltDelta,
                    BuyAndSmeltDeltaMinor = buyDelta,
                    ValuePerWorkUnitMinor = perWu,
                    Verdict = verdict,
                    RecommendedBatches = recBatches,
                    QuoteCommand = $"+works/quote {chain.Id} {recBatches}"
                });
            }

            rows.Sort((a, b) =>
            {
                int aReady = (a.StowedBatches > 0 && a.Verdict == "ask_fee") ? 1 : 0;
                int bReady = (b.StowedBatches > 0 && b.Verdict == "ask_fee") ? 1 : 0;
                if (aReady != bReady) return bReady.CompareTo(aReady);
                long aDelta = a.SmeltVsRawDeltaMinor ?? a.BuyAndSmeltDeltaMinor ?? long.MinValue;
                long bDelta = b.SmeltVsRawDeltaMinor ?? b.BuyAndSmeltDeltaMinor ?? long.MinValue;
                return bDelta.CompareTo(aDelta);
            });
            return rows;
        }

        public static long CreditsTextMinor(string costText)
        {
            if (string.IsNullOrWhiteSpace(costText)) return 0L;
            string s = costText.Trim().ToLowerInvariant();
            if (s == "no fee" || s == "free") return 0L;
            var m = Regex.Match(s, @"([0-9][0-9,]*(?:\.[0-9]{1,2})?)");
            if (!m.Success) return 0L;
            string cleaned = m.Groups[1].Value.Replace(",", string.Empty);
            if (decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal val) && val > 0m)
                return (long)Math.Round(val * 100m, MidpointRounding.AwayFromZero);
            return 0L;
        }

        private static string FormatBayMinutes(int mins)
        {
            int m = Math.Max(0, mins);
            return $"{m / 60}h{(m % 60):00}";
        }

        private static string NormalizeCorridorHubId(string raw)
        {
            string venue = TacSimTradeAndShipState.VenueNamed(raw, out _);
            return venue.Length > 0 ? venue : Regex.Replace((raw ?? string.Empty).Trim().ToLowerInvariant(), @"[^a-z0-9_]", string.Empty);
        }

        /// <summary>
        /// `+ship/plan` to the first of `wanted` that the port here clears a ship for, or nothing when it clears for none
        /// of them. The server plans no other passage (53a B-063).
        /// </summary>
        private static string PlanTo(TacSimTradeAndShipState trade, params string[] wanted)
        {
            for (int i = 0; trade != null && i < wanted.Length; i++)
            {
                if (trade.ClearsFor(wanted[i])) return $"+ship/plan {wanted[i]}";
            }
            return string.Empty;
        }

        private static string[] CorridorEndpointAliases(string hub)
        {
            if (hub == "luna") return new[] { "aitken", "luna" };
            if (hub == "deimos") return new[] { "voltaire", "deimos" };
            if (hub == "titan") return new[] { "ligeia", "titan" };
            return new[] { hub };
        }

        private static (string CorridorId, string RiskTier, string HazardHint) ResolveCorridorRisk(string originHub, string destHub)
        {
            if (string.IsNullOrEmpty(originHub) || string.IsNullOrEmpty(destHub) || originHub == destHub)
                return (string.Empty, "low", "local lane");
            string[] oList = CorridorEndpointAliases(originHub);
            string[] dList = CorridorEndpointAliases(destHub);
            for (int oi = 0; oi < oList.Length; oi++)
            {
                for (int di = 0; di < dList.Length; di++)
                {
                    string key = $"{oList[oi]}_{dList[di]}";
                    if (ShippedCorridorHazardHints.TryGetValue(key, out string hint))
                    {
                        bool isHigh = Regex.IsMatch(hint, @"hazard\s*[4-9]|interdict\s*[3-9]|pirate|contested", RegexOptions.IgnoreCase);
                        bool isMod = Regex.IsMatch(hint, @"2 legs|hazard\s*[23]|interdict\s*[12]|outer|titan|deimos", RegexOptions.IgnoreCase) || destHub == "titan";
                        return (key, isHigh ? "high" : (isMod ? "moderate" : "low"), hint);
                    }
                }
            }
            bool isOuter = destHub == "titan" || originHub == "titan";
            return (string.Empty, isOuter ? "moderate" : "low", isOuter ? "long-haul outer corridor" : "standard transit");
        }

        public static List<CorridorTradeOpportunity> RankCorridorTradeOpportunities(TacSimTradeAndShipState trade, int maxRows = 6)
        {
            var opps = new List<CorridorTradeOpportunity>();
            if (trade == null || trade.Listings == null || trade.Listings.Count == 0 || trade.BulletinByGood == null)
                return opps;

            string originHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(trade.ShipDockedPort) ? trade.ShipDockedPort : trade.ActiveVenue);
            string originPort = HereName(trade, "Current Port");
            long? creditsMinor = KnownCreditsMinor(trade);
            var hold = HoldRoom(trade);

            var bestAskByGood = new Dictionary<string, (long AskMinor, int Qty, string Label)>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < trade.Listings.Count; i++)
            {
                var row = trade.Listings[i];
                if (row == null || row.IsWantedBid || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                string slug = NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName);
                if (string.IsNullOrEmpty(slug)) continue;
                if (!bestAskByGood.TryGetValue(slug, out var cur) || row.UnitPriceMinor < cur.AskMinor)
                    bestAskByGood[slug] = (row.UnitPriceMinor, row.Quantity, !string.IsNullOrEmpty(row.ItemName) ? row.ItemName : slug.Replace("_", " "));
            }

            foreach (var kv in bestAskByGood)
            {
                string slug = kv.Key;
                var ask = kv.Value;
                if (!trade.BulletinByGood.TryGetValue(slug, out var quotes) || quotes == null) continue;
                for (int qi = 0; qi < quotes.Count; qi++)
                {
                    var q = quotes[qi];
                    if (q == null || q.IsCurrentPort || !q.BestBidMinor.HasValue || q.BestBidMinor.Value <= ask.AskMinor) continue;
                    long unitMargin = q.BestBidMinor.Value - ask.AskMinor;
                    string destHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(q.PortId) ? q.PortId : (!string.IsNullOrEmpty(q.Venue) ? q.Venue : q.PortName));
                    int recQty = ClampCircuitLegQuantity(
                        trade, slug, ask.AskMinor, Math.Min(ask.Qty, q.BidQuantity), hold.FreeKg, hold.FreeL, creditsMinor).Qty;
                    if (recQty <= 0) continue;
                    long tripProfit = unitMargin * recQty;
                    int roiPct = TacSimTradeAndShipState.RoundHalfUpInt((unitMargin * 100.0) / Math.Max(1L, ask.AskMinor));
                    var risk = ResolveCorridorRisk(originHub, destHub);

                    opps.Add(new CorridorTradeOpportunity
                    {
                        GoodId = slug,
                        ItemLabel = ask.Label,
                        OriginPort = originPort,
                        DestPortId = !string.IsNullOrEmpty(destHub) ? destHub : q.PortId,
                        DestPortName = !string.IsNullOrEmpty(q.PortName) ? q.PortName : (!string.IsNullOrEmpty(q.PortId) ? q.PortId : q.Venue),
                        CorridorId = risk.CorridorId,
                        RiskTier = risk.RiskTier,
                        HazardHint = risk.HazardHint,
                        LocalAskMinor = ask.AskMinor,
                        RemoteBidMinor = q.BestBidMinor.Value,
                        UnitMarginMinor = unitMargin,
                        RecommendedQty = recQty,
                        TripProfitMinor = tripProfit,
                        RoiPct = roiPct,
                        InspectCorridorCommand = !string.IsNullOrEmpty(risk.CorridorId) ? $"@corridor/rules {risk.CorridorId}" : string.Empty,
                        PlotRouteCommand = PlanTo(trade, destHub)
                    });
                }
            }

            opps.Sort((a, b) =>
            {
                int cmp = b.TripProfitMinor.CompareTo(a.TripProfitMinor);
                return cmp != 0 ? cmp : b.RoiPct.CompareTo(a.RoiPct);
            });
            int limit = Math.Max(1, maxRows);
            if (opps.Count > limit) opps.RemoveRange(limit, opps.Count - limit);
            return opps;
        }

        // ── Wave OR: Multi-Stage Ore Haul Refining Pipeline & Shipyard/Refit BOM Procurement Planner ──

        /// <summary>Packed volume in liters per tonne, of each good that is sold by the tonne.</summary>
        public static readonly IReadOnlyDictionary<string, int> GoodPackedVolumeLitersPerTonne = ListPackedVolumes();

        private static Dictionary<string, int> ListPackedVolumes()
        {
            var volumes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var good in Ref.At("goods").AsObject())
                if (good.Value["unit"].AsString() == "t") volumes[good.Key] = good.Value["volume_l"].AsInt();
            return volumes;
        }

        private sealed class OrePipelineStageSpec
        {
            public readonly string RecipeId;
            public readonly string Label;
            public readonly int InQty;
            public readonly string AuxGood;
            public readonly int AuxQtyPerBatch;
            public readonly string OutGood;
            public readonly int OutQty;
            public readonly int WorkUnits;

            public OrePipelineStageSpec(string recipeId, string label, int inQty, string outGood, int outQty, int workUnits, string auxGood = null, int auxQtyPerBatch = 0)
            {
                RecipeId = recipeId;
                Label = label;
                InQty = inQty;
                OutGood = outGood;
                OutQty = outQty;
                WorkUnits = workUnits;
                AuxGood = auxGood;
                AuxQtyPerBatch = auxQtyPerBatch;
            }
        }

        private sealed class OrePipelineSpec
        {
            public readonly string Id;
            public readonly string Label;
            public readonly string SourceGood;
            public readonly int PreviewQty;
            public readonly OrePipelineStageSpec Stage1;
            public readonly OrePipelineStageSpec Stage2;

            public OrePipelineSpec(string id, string label, string sourceGood, int previewQty, OrePipelineStageSpec stage1, OrePipelineStageSpec stage2 = null)
            {
                Id = id;
                Label = label;
                SourceGood = sourceGood;
                PreviewQty = previewQty;
                Stage1 = stage1;
                Stage2 = stage2;
            }
        }

        private static OrePipelineStageSpec PipelineStage(string recipeId)
        {
            var recipe = Ref.RecipeOf(recipeId);
            var aux = recipe.Inputs.Length > 1 ? recipe.Inputs[1] : (Good: null, Qty: 0);
            return new OrePipelineStageSpec(
                recipeId, recipe.Label, recipe.Inputs[0].Qty, recipe.Output, recipe.OutputQty, recipe.WorkUnits, aux.Good, aux.Qty);
        }

        private static readonly OrePipelineSpec[] OrePipelineSpecs =
        {
            new OrePipelineSpec("metal_ore_chain", "Metal Ore -> Concentrate -> Structural Alloys", "metal_ore", 50, PipelineStage("metals"), PipelineStage("structural_alloys")),
            new OrePipelineSpec("ice_ore_chain", "Ice Ore -> Volatiles", "ice_ore", 20, PipelineStage("volatiles")),
            new OrePipelineSpec("carbon_ore_chain", "Carbon Ore -> Pressed Carbon Feedstock", "carbon_ore", 10, PipelineStage("carbon_feedstock")),
            new OrePipelineSpec("metals_fittings_chain", "Refined Metals -> Structural Alloys -> Yard Fittings", "metals", 25, PipelineStage("structural_alloys"), PipelineStage("fittings"))
        };

        private static int UnitVolumeLiters(string goodSlug)
        {
            string key = NormalizeGoodSlug(goodSlug);
            return GoodPackedVolumeLitersPerTonne.TryGetValue(key, out int v) ? v : 1000;
        }

        public static List<OreHaulPipelineRow> BuildOreHaulPipelinePlan(TacSimTradeAndShipState trade)
        {
            var stowed = CollectStowedQuantities(trade);
            var rows = new List<OreHaulPipelineRow>(OrePipelineSpecs.Length);

            for (int i = 0; i < OrePipelineSpecs.Length; i++)
            {
                var spec = OrePipelineSpecs[i];
                stowed.TryGetValue(spec.SourceGood, out int stowedQty);
                bool isPreview = stowedQty < spec.Stage1.InQty;
                int evaluatedQty = isPreview ? spec.PreviewQty : stowedQty;
                int s1Batches = Math.Max(1, evaluatedQty / Math.Max(1, spec.Stage1.InQty));
                int s1Consumed = s1Batches * spec.Stage1.InQty;
                int s1OutQty = s1Batches * spec.Stage1.OutQty;
                int s1Wu = s1Batches * spec.Stage1.WorkUnits;
                int s1Remainder = Math.Max(0, evaluatedQty - s1Consumed);

                bool hasRawBid = TryBestSaleForGood(trade, spec.SourceGood, evaluatedQty, out long rawSale, out _, out _);
                bool hasS1Bid = TryBestSaleForGood(trade, spec.Stage1.OutGood, s1OutQty, out long s1Sale, out _, out _);
                long s1RemainderSale = BestSaleValueMinor(trade, spec.SourceGood, s1Remainder);

                long? sellRaw = hasRawBid ? (long?)rawSale : null;
                long? s1Value = (hasS1Bid && (s1Remainder == 0 || hasRawBid)) ? (long?)(s1Sale + s1RemainderSale) : null;
                long? s1Delta = (s1Value.HasValue && sellRaw.HasValue) ? (long?)(s1Value.Value - sellRaw.Value) : null;
                int s1MassSaved = s1Consumed - s1OutQty;
                int s1VolSaved = s1Consumed * UnitVolumeLiters(spec.SourceGood) - s1OutQty * UnitVolumeLiters(spec.Stage1.OutGood);

                string s2RecipeId = string.Empty;
                string s2Label = string.Empty;
                int s2Batches = 0;
                string s2OutGood = string.Empty;
                int s2OutQty = 0;
                int s2TotalWu = s1Wu;
                string s2AuxNote = string.Empty;
                long? s2Value = null;
                long? s2Delta = null;
                int s2MassSaved = s1MassSaved;
                int s2VolSaved = s1VolSaved;
                string s2QuoteCmd = string.Empty;

                if (spec.Stage2 != null)
                {
                    s2RecipeId = spec.Stage2.RecipeId;
                    s2Label = spec.Stage2.Label;
                    s2OutGood = spec.Stage2.OutGood;
                    s2Batches = s1OutQty / Math.Max(1, spec.Stage2.InQty);
                    if (s2Batches > 0)
                    {
                        int s2ConsumedS1 = s2Batches * spec.Stage2.InQty;
                        int s2LeftoverS1 = s1OutQty - s2ConsumedS1;
                        s2OutQty = s2Batches * spec.Stage2.OutQty;
                        s2TotalWu = s1Wu + s2Batches * spec.Stage2.WorkUnits;
                        s2QuoteCmd = $"+works/quote {spec.Stage2.RecipeId} {s2Batches}";

                        long auxCost = 0L;
                        bool auxPriceKnown = true;
                        int auxMass = 0;
                        int auxVol = 0;
                        if (!string.IsNullOrEmpty(spec.Stage2.AuxGood) && spec.Stage2.AuxQtyPerBatch > 0)
                        {
                            int auxNeeded = s2Batches * spec.Stage2.AuxQtyPerBatch;
                            auxMass = auxNeeded;
                            auxVol = auxNeeded * UnitVolumeLiters(spec.Stage2.AuxGood);
                            stowed.TryGetValue(spec.Stage2.AuxGood, out int stowedAux);
                            s2AuxNote = $"+ {auxNeeded} {spec.Stage2.AuxGood} ({Math.Min(stowedAux, auxNeeded)}/{auxNeeded} stowed)";
                            long? auxNeedCost = CostOfAnyNeed(trade, spec.Stage2.AuxGood, auxNeeded);
                            auxCost = auxNeedCost ?? 0L;
                            auxPriceKnown = auxNeedCost.HasValue;
                        }

                        bool hasS2Bid = TryBestSaleForGood(trade, spec.Stage2.OutGood, s2OutQty, out long s2Sale, out _, out _);
                        if (hasS2Bid && auxPriceKnown && (s2LeftoverS1 == 0 || hasS1Bid) && (s1Remainder == 0 || hasRawBid))
                        {
                            s2Value = s2Sale + BestSaleValueMinor(trade, spec.Stage1.OutGood, s2LeftoverS1) + s1RemainderSale - auxCost;
                            if (sellRaw.HasValue) s2Delta = s2Value.Value - sellRaw.Value;
                        }

                        s2MassSaved = s1Consumed + auxMass - (s2OutQty + s2LeftoverS1);
                        s2VolSaved = s1Consumed * UnitVolumeLiters(spec.SourceGood) + auxVol
                                     - (s2OutQty * UnitVolumeLiters(spec.Stage2.OutGood) + s2LeftoverS1 * UnitVolumeLiters(spec.Stage1.OutGood));
                    }
                }

                string bestStage = "no_quote";
                long bestVal = long.MinValue;
                if (sellRaw.HasValue)
                {
                    bestStage = "raw";
                    bestVal = sellRaw.Value;
                }
                if (s1Value.HasValue && s1Value.Value > bestVal)
                {
                    bestStage = "stage1";
                    bestVal = s1Value.Value;
                }
                if (s2Value.HasValue && s2Value.Value > bestVal)
                {
                    bestStage = "stage2";
                    bestVal = s2Value.Value;
                }

                string bestStageLabel = bestStage == "stage2"
                    ? $"Stage 2, {BeforeWorksFee}"
                    : bestStage == "stage1"
                        ? $"Stage 1, {BeforeWorksFee}"
                        : bestStage == "raw"
                            ? "Sell Raw"
                            : "No Quote";

                rows.Add(new OreHaulPipelineRow
                {
                    Id = spec.Id,
                    Label = spec.Label,
                    SourceGood = spec.SourceGood,
                    StowedQty = stowedQty,
                    EvaluatedQty = evaluatedQty,
                    IsPreview = isPreview,
                    SellRawValueMinor = sellRaw,
                    Stage1RecipeId = spec.Stage1.RecipeId,
                    Stage1Label = spec.Stage1.Label,
                    Stage1Batches = s1Batches,
                    Stage1OutputGood = spec.Stage1.OutGood,
                    Stage1OutputQty = s1OutQty,
                    Stage1WorkUnits = s1Wu,
                    Stage1ValueMinor = s1Value,
                    Stage1DeltaVsRawMinor = s1Delta,
                    Stage1MassSavedTonnes = s1MassSaved,
                    Stage1VolumeSavedLiters = s1VolSaved,
                    Stage1QuoteCommand = $"+works/quote {spec.Stage1.RecipeId} {s1Batches}",
                    Stage2RecipeId = s2RecipeId,
                    Stage2Label = s2Label,
                    Stage2Batches = s2Batches,
                    Stage2OutputGood = s2OutGood,
                    Stage2OutputQty = s2OutQty,
                    Stage2TotalWorkUnits = s2TotalWu,
                    Stage2AuxInputNote = s2AuxNote,
                    Stage2ValueMinor = s2Value,
                    Stage2DeltaVsRawMinor = s2Delta,
                    Stage2MassSavedTonnes = s2MassSaved,
                    Stage2VolumeSavedLiters = s2VolSaved,
                    Stage2QuoteCommand = s2QuoteCmd,
                    BestStage = bestStage,
                    BestStageLabel = bestStageLabel
                });
            }

            rows.Sort((a, b) =>
            {
                int aLive = a.IsPreview ? 0 : 1;
                int bLive = b.IsPreview ? 0 : 1;
                if (aLive != bLive) return bLive.CompareTo(aLive);
                long aBest = Math.Max(a.Stage2DeltaVsRawMinor ?? long.MinValue, a.Stage1DeltaVsRawMinor ?? long.MinValue);
                long bBest = Math.Max(b.Stage2DeltaVsRawMinor ?? long.MinValue, b.Stage1DeltaVsRawMinor ?? long.MinValue);
                return bBest.CompareTo(aBest);
            });
            return rows;
        }

        private static readonly Regex RxBomIngredientToken = new Regex(
            @"^(\d+)\s+([A-Za-z0-9_.-]+)$",
            RegexOptions.Compiled);

        public static List<ParsedRecipeBomIngredient> ParseRecipeInputsSummary(string inputsSummary)
        {
            var result = new List<ParsedRecipeBomIngredient>();
            if (string.IsNullOrWhiteSpace(inputsSummary)) return result;
            string[] parts = inputsSummary.Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                var m = RxBomIngredientToken.Match(parts[i].Trim());
                if (!m.Success) continue;
                if (!int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int qty) || qty <= 0)
                    continue;
                string slug = NormalizeGoodSlug(m.Groups[2].Value);
                if (string.IsNullOrEmpty(slug)) continue;
                bool merged = false;
                for (int k = 0; k < result.Count; k++)
                {
                    if (string.Equals(result[k].GoodId, slug, StringComparison.OrdinalIgnoreCase))
                    {
                        result[k].QtyPerBatch += qty;
                        merged = true;
                        break;
                    }
                }
                if (!merged) result.Add(new ParsedRecipeBomIngredient { GoodId = slug, QtyPerBatch = qty });
            }
            return result;
        }

        private static IndustryCatalogEntry FindIndustryCatalogRecipe(string recipeId)
        {
            string id = (recipeId ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < YardCatalog.Length; i++)
                if (string.Equals(YardCatalog[i].Id, id, StringComparison.OrdinalIgnoreCase)) return YardCatalog[i];
            for (int i = 0; i < WorksCatalog.Length; i++)
                if (string.Equals(WorksCatalog[i].Id, id, StringComparison.OrdinalIgnoreCase)) return WorksCatalog[i];
            return null;
        }

        public static RecipeProcurementPlan BuildRecipeProcurementPlan(TacSimTradeAndShipState trade, string recipeId, int batches = 1)
        {
            var recipe = FindIndustryCatalogRecipe(recipeId);
            if (recipe == null) return null;
            int safeBatches = recipe.IsYard ? 1 : Math.Max(1, Math.Min(99, batches));
            var parsedInputs = ParseRecipeInputsSummary(recipe.InputsSummary);
            var stowed = CollectStowedQuantities(trade);
            long creditsMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;

            var plan = new RecipeProcurementPlan
            {
                RecipeId = recipe.Id,
                Label = recipe.Label,
                Category = recipe.Category,
                IsYard = recipe.IsYard,
                HeavyYardOnly = recipe.HeavyYardOnly,
                Batches = safeBatches,
                TotalWorkUnits = recipe.WorkUnits * safeBatches,
                OutputSummary = recipe.OutputSummary,
                CreditsMinor = creditsMinor,
                QuoteRecipeCommand = recipe.IsYard
                    ? $"+yard/quote {recipe.Id}"
                    : (safeBatches > 1 ? $"+works/quote {recipe.Id} {safeBatches}" : $"+works/quote {recipe.Id}")
            };

            int totalReq = 0;
            int totalCov = 0;
            bool allStowed = true;
            bool allLocal = true;
            bool costKnown = true;
            long costSum = 0L;

            for (int i = 0; i < parsedInputs.Count; i++)
            {
                var ing = parsedInputs[i];
                int reqQty = ing.QtyPerBatch * safeBatches;
                stowed.TryGetValue(ing.GoodId, out int haveQty);
                int covQty = Math.Min(reqQty, haveQty);
                int shortfallQty = Math.Max(0, reqQty - haveQty);
                totalReq += reqQty;
                totalCov += covQty;
                if (shortfallQty > 0) allStowed = false;

                var matchingAsks = new List<MarketListingRow>();
                if (trade?.Listings != null)
                {
                    for (int li = 0; li < trade.Listings.Count; li++)
                    {
                        var row = trade.Listings[li];
                        if (row == null || row.IsWantedBid || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                        if (NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName) == ing.GoodId)
                            matchingAsks.Add(row);
                    }
                }
                matchingAsks.Sort((a, b) => a.UnitPriceMinor.CompareTo(b.UnitPriceMinor));

                int localAvail = 0;
                for (int ai = 0; ai < matchingAsks.Count; ai++) localAvail += matchingAsks[ai].Quantity;
                MarketListingRow bestAsk = matchingAsks.Count > 0 ? matchingAsks[0] : null;
                bool fullySupplied = shortfallQty == 0 || localAvail >= shortfallQty;
                if (!fullySupplied) allLocal = false;

                long? estBuyCost = CostOfAnyNeed(trade, ing.GoodId, shortfallQty);
                if (!estBuyCost.HasValue) costKnown = false;
                else costSum += estBuyCost.Value;

                ulong? bestListingId = (bestAsk != null && bestAsk.ListingId > 0UL) ? (ulong?)bestAsk.ListingId : null;
                int quoteShortQty = (shortfallQty > 0 && bestAsk != null) ? Math.Max(1, Math.Min(shortfallQty, bestAsk.Quantity)) : 0;
                string mktQuoteCmd = (bestListingId.HasValue && quoteShortQty > 0)
                    ? $"+market/quote {bestListingId.Value}={quoteShortQty}"
                    : string.Empty;

                plan.Ingredients.Add(new RecipeProcurementIngredient
                {
                    GoodId = ing.GoodId,
                    RequiredQty = reqQty,
                    StowedQty = haveQty,
                    ShortfallQty = shortfallQty,
                    BestAskListingId = bestListingId,
                    LocalAvailableQty = localAvail,
                    FullySuppliedLocally = fullySupplied,
                    EstimatedBuyCostMinor = estBuyCost,
                    QuoteShortfallQty = quoteShortQty,
                    MarketQuoteCommand = mktQuoteCmd
                });
            }

            plan.TotalRequiredUnits = totalReq;
            plan.TotalCoveredUnits = totalCov;
            plan.ReadinessPct = totalReq > 0 ? Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt(totalCov * 100.0 / totalReq)) : 100;
            plan.AllStowed = allStowed;
            plan.AllLocallyBuyable = allLocal;
            plan.EstimatedShortfallCostMinor = costKnown ? (long?)costSum : null;
            plan.CreditShortfallMinor = plan.EstimatedShortfallCostMinor.HasValue
                ? Math.Max(0L, plan.EstimatedShortfallCostMinor.Value - creditsMinor)
                : 0L;
            plan.Affordable = plan.EstimatedShortfallCostMinor.HasValue && plan.CreditShortfallMinor == 0L;
            string stockHere = plan.Ingredients.Exists(ing => ing.ShortfallQty > 0 && ing.LocalAvailableQty > 0)
                ? "Partial local stock, the rest"
                : (string.IsNullOrEmpty(trade?.ActiveVenue) ? "Exchange not read," : "None sold here,");
            plan.SoldHere = allLocal ? string.Empty : $"{stockHere} priced from the bulletin and the catalog";
            return plan;
        }

        public static List<RecipeProcurementPlan> RankProcurementReadyRecipes(TacSimTradeAndShipState trade, string scope = "all", int maxRows = 6)
        {
            string s = (scope ?? "all").Trim().ToLowerInvariant();
            var pool = new List<IndustryCatalogEntry>();
            if (s == "all" || s == "yard") pool.AddRange(YardCatalog);
            if (s != "yard")
            {
                for (int i = 0; i < WorksCatalog.Length; i++)
                {
                    var r = WorksCatalog[i];
                    if (s == "all")
                    {
                        if (r.Category != IndustryCatalogCategory.Refining) pool.Add(r);
                    }
                    else if ((s == "parts" && r.Category == IndustryCatalogCategory.Parts)
                          || (s == "modules" && r.Category == IndustryCatalogCategory.Modules)
                          || (s == "munitions" && r.Category == IndustryCatalogCategory.Munitions))
                    {
                        pool.Add(r);
                    }
                }
            }

            var plans = new List<RecipeProcurementPlan>(pool.Count);
            for (int i = 0; i < pool.Count; i++)
            {
                var p = BuildRecipeProcurementPlan(trade, pool[i].Id, 1);
                if (p != null) plans.Add(p);
            }

            plans.Sort((a, b) =>
            {
                if (a.AllStowed != b.AllStowed) return a.AllStowed ? -1 : 1;
                int rCmp = b.ReadinessPct.CompareTo(a.ReadinessPct);
                if (rCmp != 0) return rCmp;
                int aBuy = (a.AllLocallyBuyable && a.Affordable) ? 1 : 0;
                int bBuy = (b.AllLocallyBuyable && b.Affordable) ? 1 : 0;
                if (aBuy != bBuy) return bBuy.CompareTo(aBuy);
                return a.TotalWorkUnits.CompareTo(b.TotalWorkUnits);
            });

            int limit = Math.Max(1, maxRows);
            if (plans.Count > limit) plans.RemoveRange(limit, plans.Count - limit);
            return plans;
        }

        // ── Wave OS: Volume-Aware Round-Trip Trade Circuit Planner & Co-op Charter Buyout Forecaster ──

        /// <summary>
        /// Said of each price gap that a planner shows. The server prints the days, the fuel and the stores of one passage in
        /// answer to `+ship/plan`, and sends none with the board, so a loop has no profit yet (53a B-105).
        /// </summary>
        public const string PassageNotKnown =
            "The days, the fuel and the stores of the passage are not known here, so this is no profit yet. +ship/plan prints them for each leg.";

        /// <summary>
        /// The whole hold and the part of it that is free, by mass and by volume. A Dray's hold stands in for a ship whose
        /// limits are not read, and there is none with no ship (53a B-276).
        /// </summary>
        private static (long MaxKg, long MaxL, long FreeKg, long FreeL) HoldRoom(TacSimTradeAndShipState trade)
        {
            long drayKg = Ref.Hull("dray", "cargo_kg");
            long drayL = Ref.Hull("dray", "cargo_l");
            if (trade == null) return (drayKg, drayL, drayKg, drayL);
            if (trade.HasNoShip) return (0L, 0L, 0L, 0L);
            long maxKg = trade.HoldMassLimitKg > 0L
                ? trade.HoldMassLimitKg
                : (trade.HoldMassLimitTonnes > 0 ? trade.HoldMassLimitTonnes * 1000L : drayKg);
            long usedKg = trade.HoldMassKg > 0L ? trade.HoldMassKg : trade.HoldMassTonnes * 1000L;
            long maxL = trade.HoldVolumeLimitL > 0L
                ? trade.HoldVolumeLimitL
                : (trade.HoldVolumeLimitM3 > 0f ? TacSimTradeAndShipState.RoundHalfUp(trade.HoldVolumeLimitM3 * 1000f) : drayL);
            long usedL = trade.HoldVolumeL > 0L ? trade.HoldVolumeL : TacSimTradeAndShipState.RoundHalfUp(trade.HoldVolumeM3 * 1000f);
            return (maxKg, maxL, Math.Max(0L, maxKg - usedKg), Math.Max(0L, maxL - usedL));
        }

        private static (int Qty, string Reason, int VolL) ClampCircuitLegQuantity(
            TacSimTradeAndShipState trade,
            string goodSlug,
            long buyUnitMinor,
            int bookCapQty,
            long freeKg,
            long freeL,
            long? creditsMinor)
        {
            var spec = GoodSize(trade, goodSlug);
            if (spec.massKg <= 0.0 || spec.volumeL <= 0.0) return (0, "volume", 0);
            int byMass = (int)Math.Min(int.MaxValue, Math.Max(0L, freeKg) / spec.massKg);
            int byVol = (int)Math.Min(int.MaxValue, Math.Max(0L, freeL) / spec.volumeL);
            int byCredits = AffordableUnits(creditsMinor, buyUnitMinor);

            int qty = Math.Max(0, bookCapQty);
            string reason = "book";
            if (byMass < qty) { qty = byMass; reason = "mass"; }
            if (byVol < qty) { qty = byVol; reason = "volume"; }
            if (byCredits < qty) { qty = byCredits; reason = "credits"; }
            return (qty, reason, (int)spec.volumeL);
        }

        public static List<RoundTripCircuitRow> BuildRoundTripCircuitPlan(
            TacSimTradeAndShipState trade,
            ParsedCoopStatement coop = null,
            int maxRows = 5)
        {
            var circuits = new List<RoundTripCircuitRow>();
            if (trade?.Listings == null || trade.Listings.Count == 0 || trade.BulletinByGood == null || trade.BulletinByGood.Count == 0)
                return circuits;

            string originHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(trade.ActiveVenue) ? trade.ActiveVenue : trade.ShipDockedPort);
            string originPortName = HereName(trade, "Current Port");
            long? creditsMinor = KnownCreditsMinor(trade);
            var hold = HoldRoom(trade);
            int activeSharePermille = (coop != null && coop.HasStatement && coop.CharterStatus == "in_force" && coop.SharePermille > 0)
                ? coop.SharePermille
                : 0;

            var localAsksByGood = new Dictionary<string, (long AskMinor, int Qty, string Label, ulong ListingId)>(StringComparer.OrdinalIgnoreCase);
            var originBidByGood = new Dictionary<string, (long BidMinor, int Qty, string Label)>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < trade.Listings.Count; i++)
            {
                var row = trade.Listings[i];
                if (row == null || row.UnitPriceMinor <= 0L) continue;
                string slug = NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName);
                if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions") continue;
                string label = !string.IsNullOrEmpty(row.ItemName) ? row.ItemName : slug.Replace('_', ' ');
                if (!row.IsWantedBid)
                {
                    if (row.Quantity <= 0) continue;
                    if (!localAsksByGood.TryGetValue(slug, out var prev) || row.UnitPriceMinor < prev.AskMinor)
                        localAsksByGood[slug] = (row.UnitPriceMinor, row.Quantity, label, row.ListingId);
                }
                else if (row.IsFunded)
                {
                    if (!originBidByGood.TryGetValue(slug, out var prev) || row.UnitPriceMinor > prev.BidMinor)
                        originBidByGood[slug] = (row.UnitPriceMinor, row.Quantity, label);
                }
            }

            foreach (var kv in trade.BulletinByGood)
            {
                string slug = NormalizeGoodSlug(kv.Key);
                if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions" || kv.Value == null) continue;
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    var q = kv.Value[i];
                    if (q == null || !q.BestBidMinor.HasValue || q.BestBidMinor.Value <= 0L) continue;
                    string qHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(q.PortId) ? q.PortId : (!string.IsNullOrEmpty(q.Venue) ? q.Venue : q.PortName));
                    if (!q.IsCurrentPort && qHub != originHub) continue;
                    if (!originBidByGood.TryGetValue(slug, out var prev) || q.BestBidMinor.Value > prev.BidMinor)
                        originBidByGood[slug] = (q.BestBidMinor.Value, q.BidQuantity, slug.Replace('_', ' '));
                }
            }

            var bestOutboundByDest = new Dictionary<string, (string DestPortName, RoundTripCircuitLeg Leg)>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in localAsksByGood)
            {
                string slug = kv.Key;
                var ask = kv.Value;
                if (!trade.BulletinByGood.TryGetValue(slug, out var quotes) || quotes == null) continue;
                for (int i = 0; i < quotes.Count; i++)
                {
                    var q = quotes[i];
                    if (q == null || q.IsCurrentPort || !q.BestBidMinor.HasValue || q.BestBidMinor.Value <= ask.AskMinor) continue;
                    string destHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(q.PortId) ? q.PortId : (!string.IsNullOrEmpty(q.Venue) ? q.Venue : q.PortName));
                    if (string.IsNullOrEmpty(destHub) || destHub == originHub) continue;
                    string destName = !string.IsNullOrEmpty(q.PortName) ? q.PortName : (!string.IsNullOrEmpty(q.PortId) ? q.PortId : q.Venue);
                    long unitMargin = q.BestBidMinor.Value - ask.AskMinor;
                    int bookCap = Math.Min(ask.Qty, q.BidQuantity);
                    var clamped = ClampCircuitLegQuantity(trade, slug, ask.AskMinor, bookCap, hold.FreeKg, hold.FreeL, creditsMinor);
                    if (clamped.Qty <= 0) continue;
                    long legProfit = unitMargin * clamped.Qty;
                    var leg = new RoundTripCircuitLeg
                    {
                        GoodId = slug,
                        ItemLabel = ask.Label,
                        BuyPortName = originPortName,
                        SellPortName = destName,
                        BuyUnitMinor = ask.AskMinor,
                        SellUnitMinor = q.BestBidMinor.Value,
                        UnitMarginMinor = unitMargin,
                        RecommendedQty = clamped.Qty,
                        LimitReason = clamped.Reason,
                        VolumePerUnitL = clamped.VolL,
                        LegGrossProfitMinor = legProfit,
                        BuyListingId = ask.ListingId > 0UL ? (ulong?)ask.ListingId : null,
                        MarketQuoteCommand = ask.ListingId > 0UL ? $"+market/quote {ask.ListingId}={clamped.Qty}" : string.Empty
                    };
                    if (!bestOutboundByDest.TryGetValue(destHub, out var prev) || leg.LegGrossProfitMinor > prev.Leg.LegGrossProfitMinor)
                        bestOutboundByDest[destHub] = (destName, leg);
                }
            }

            foreach (var kv in bestOutboundByDest)
            {
                string destHub = kv.Key;
                string destName = kv.Value.DestPortName;
                var outLeg = kv.Value.Leg;
                long? destCashMinor = creditsMinor + outLeg.LegGrossProfitMinor;

                RoundTripCircuitLeg bestBackhaul = null;
                foreach (var bkv in trade.BulletinByGood)
                {
                    string slug = NormalizeGoodSlug(bkv.Key);
                    if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions" || bkv.Value == null) continue;
                    if (!originBidByGood.TryGetValue(slug, out var originBid)) continue;
                    for (int i = 0; i < bkv.Value.Count; i++)
                    {
                        var q = bkv.Value[i];
                        if (q == null || !q.BestAskMinor.HasValue || q.BestAskMinor.Value <= 0L) continue;
                        string qHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(q.PortId) ? q.PortId : (!string.IsNullOrEmpty(q.Venue) ? q.Venue : q.PortName));
                        if (qHub != destHub || originBid.BidMinor <= q.BestAskMinor.Value) continue;
                        long unitMargin = originBid.BidMinor - q.BestAskMinor.Value;
                        int bookCap = Math.Min(q.AskQuantity, originBid.Qty);
                        var clamped = ClampCircuitLegQuantity(trade, slug, q.BestAskMinor.Value, bookCap, hold.MaxKg, hold.MaxL, destCashMinor);
                        if (clamped.Qty <= 0) continue;
                        long legProfit = unitMargin * clamped.Qty;
                        if (bestBackhaul == null || legProfit > bestBackhaul.LegGrossProfitMinor)
                        {
                            bestBackhaul = new RoundTripCircuitLeg
                            {
                                GoodId = slug,
                                ItemLabel = originBid.Label,
                                BuyPortName = destName,
                                SellPortName = originPortName,
                                BuyUnitMinor = q.BestAskMinor.Value,
                                SellUnitMinor = originBid.BidMinor,
                                UnitMarginMinor = unitMargin,
                                RecommendedQty = clamped.Qty,
                                LimitReason = clamped.Reason,
                                VolumePerUnitL = clamped.VolL,
                                LegGrossProfitMinor = legProfit
                            };
                        }
                    }
                }

                long grossLoop = outLeg.LegGrossProfitMinor + (bestBackhaul != null ? bestBackhaul.LegGrossProfitMinor : 0L);
                long coopDed = (activeSharePermille > 0 && grossLoop > 0L) ? (grossLoop * activeSharePermille) / 1000L : 0L;
                var risk = ResolveCorridorRisk(originHub, destHub);

                circuits.Add(new RoundTripCircuitRow
                {
                    Id = $"{originHub}_{destHub}",
                    OriginPortId = !string.IsNullOrEmpty(originHub) ? originHub : "local",
                    OriginPortName = originPortName,
                    DestPortId = destHub,
                    DestPortName = destName,
                    CorridorId = risk.CorridorId,
                    RiskTier = risk.RiskTier,
                    HazardHint = risk.HazardHint,
                    Outbound = outLeg,
                    Backhaul = bestBackhaul,
                    GrossLoopProfitMinor = grossLoop,
                    CoopSharePermille = activeSharePermille,
                    CoopShareDeductionMinor = coopDed,
                    PlotRouteCommand = PlanTo(trade, destHub),
                    InspectCorridorCommand = !string.IsNullOrEmpty(risk.CorridorId) ? $"@corridor/rules {risk.CorridorId}" : string.Empty
                });
            }

            circuits.Sort((a, b) => b.GrossLoopProfitMinor.CompareTo(a.GrossLoopProfitMinor));
            int limit = Math.Max(1, maxRows);
            if (circuits.Count > limit) circuits.RemoveRange(limit, circuits.Count - limit);
            return circuits;
        }

        public static CoopBuyoutForecast BuildCoopBuyoutForecast(
            ParsedCoopStatement coop,
            TacSimTradeAndShipState trade)
        {
            bool hasCharter = coop != null && coop.HasStatement && !coop.NoCharter && coop.CharterStatus != "none";
            string status = coop != null ? coop.CharterStatus : "none";
            string statusLabel = coop != null ? coop.CharterStatusLabel : "No Charter";
            long buyoutMinor = coop != null ? Math.Max(0L, coop.BuyoutMinor) : 0L;
            long tradeCash = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;
            long stmtCash = (coop != null && coop.HasCashAccount) ? Math.Max(0L, coop.CashAvailableMinor) : 0L;
            long availCash = stmtCash > 0L ? Math.Max(stmtCash, tradeCash) : tradeCash;
            long shortfall = (hasCharter && status == "in_force" && buyoutMinor > 0L)
                ? Math.Max(0L, buyoutMinor - availCash)
                : 0L;
            int pct = (hasCharter && buyoutMinor > 0L)
                ? (status == "bought_out" ? 100 : Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt(Math.Min(availCash, buyoutMinor) * 100.0 / buyoutMinor)))
                : 0;
            bool ready = hasCharter && status == "in_force" && buyoutMinor > 0L && shortfall == 0L;

            return new CoopBuyoutForecast
            {
                HasCharter = hasCharter,
                CharterStatus = status,
                CharterStatusLabel = statusLabel,
                HullName = coop != null ? coop.HullName : string.Empty,
                Mark = coop != null ? coop.Mark : string.Empty,
                SharePermille = coop != null ? coop.SharePermille : 0,
                BuyoutMinor = buyoutMinor,
                AvailableCashMinor = availCash,
                RemainingShortfallMinor = shortfall,
                ProgressPct = pct,
                ReadyForBuyout = ready,
                StatementCommand = "+coop/statement",
                BuyoutCommand = ready ? "+coop/buyout" : string.Empty
            };
        }

        // ── Wave OT: Bay Refit Parts Sourcing Matrix & Salvage Strip-vs-Repair Advisor ──

        /// <summary>All the parts that a workshop fits.</summary>
        public static readonly ShippedRefitPartDef[] ShippedRefitParts = ListRefitParts();

        private static ShippedRefitPartDef[] ListRefitParts()
        {
            var parts = new List<ShippedRefitPartDef>();
            foreach (var recipe in Ref.RecipesOf("works"))
            {
                string[] words = recipe.Output.Split('.');
                if (words.Length != 4) continue;
                string family = words[2], name = words[3], label = Ref.Text("goods", recipe.Output, "label");
                parts.Add(new ShippedRefitPartDef(
                    recipe.Output, family == "core" ? $"core_{name}" : name, char.ToUpperInvariant(label[0]) + label.Substring(1), family,
                    recipe.Id, recipe.PartMassKg, recipe.PartVolumeL, recipe.PartPrice));
            }
            return parts.ToArray();
        }

        /// <summary>
        /// The slot of each part that the quote would replace, by part id, and in <paramref name="unnamed"/> the slots whose part
        /// the workshop does not name.
        /// </summary>
        public static Dictionary<string, string> BayPartsNeeded(TacSimBayFacts bay, out List<string> unnamed)
        {
            unnamed = new List<string>();
            var slots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var job in bay?.Jobs ?? new List<JsonNode>())
            {
                if (job["job"].Str("kind") != "replace") continue;
                string slot = TacSimBayDesk.Said(job, "target");
                string good = TacSimFeedWords.PlainRows(bay.Row["components"]).Find(part => part.Str("component") == slot)?["part"].Str("good");
                if (string.IsNullOrEmpty(good)) unnamed.Add(slot);
                else if (!slots.ContainsKey(good)) slots[good] = slot;
            }
            return slots;
        }

        public static List<BayRefitPartRow> BuildBayRefitPartsPlan(
            TacSimTradeAndShipState trade,
            TacSimBayFacts bay = null,
            int maxRows = 16)
        {
            var stowed = CollectStowedQuantities(trade);
            var neededPartIds = BayPartsNeeded(bay, out _);

            var rows = new List<BayRefitPartRow>(ShippedRefitParts.Length);
            for (int i = 0; i < ShippedRefitParts.Length; i++)
            {
                var def = ShippedRefitParts[i];
                string normPartId = NormalizeGoodSlug(def.PartId);
                string normShort = NormalizeGoodSlug(def.ShortSlug);
                stowed.TryGetValue(normPartId, out int q1);
                stowed.TryGetValue(normShort, out int q2);
                int stowedQty = q1 + q2;

                var matchingAsks = new List<MarketListingRow>();
                if (trade?.Listings != null)
                {
                    for (int li = 0; li < trade.Listings.Count; li++)
                    {
                        var row = trade.Listings[li];
                        if (row == null || row.IsWantedBid || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                        string slug = NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName);
                        if (slug == normPartId || slug == normShort) matchingAsks.Add(row);
                    }
                }
                matchingAsks.Sort((a, b) => a.UnitPriceMinor.CompareTo(b.UnitPriceMinor));
                MarketListingRow bestAsk = matchingAsks.Count > 0 ? matchingAsks[0] : null;
                ulong? askListingId = (bestAsk != null && bestAsk.ListingId > 0UL) ? (ulong?)bestAsk.ListingId : null;
                long? askUnitMinor = bestAsk != null ? (long?)bestAsk.UnitPriceMinor : null;
                int askQty = 0;
                for (int ai = 0; ai < matchingAsks.Count; ai++) askQty += matchingAsks[ai].Quantity;

                var bom = BuildRecipeProcurementPlan(trade, def.WorksRecipeId, 1);
                int worksWu = bom != null ? bom.TotalWorkUnits : 60;
                int worksReadyPct = bom != null ? bom.ReadinessPct : 0;
                // A works makes it only from inputs that can be had here.
                long? worksEstCost = bom != null && bom.AllLocallyBuyable ? bom.EstimatedShortfallCostMinor : null;

                string verdict = "unquoted";
                if (stowedQty > 0) verdict = "stowed";
                else if (askUnitMinor.HasValue && worksEstCost.HasValue)
                    verdict = worksEstCost.Value < askUnitMinor.Value ? "ask_fee" : "buy_local";
                else if (askUnitMinor.HasValue) verdict = "buy_local";
                else if (worksEstCost.HasValue || worksReadyPct == 100) verdict = "craft_only";

                string verdictLabel = verdict == "stowed"
                    ? "Stowed Ready"
                    : verdict == "ask_fee"
                        ? "Quote Works Fee"
                        : verdict == "buy_local"
                            ? "Buy Local"
                            : verdict == "craft_only"
                                ? "Craft at Works"
                                : "Check Works";

                bool needed = neededPartIds.TryGetValue(def.PartId, out string baySlot);
                string mktQuoteCmd = askListingId.HasValue ? $"+market/quote {askListingId.Value}=1" : string.Empty;

                rows.Add(new BayRefitPartRow
                {
                    PartId = def.PartId,
                    Label = def.Label,
                    Category = def.Category,
                    MassKg = def.MassKg,
                    VolumeL = def.VolumeL,
                    ReferenceMinor = def.ReferenceMinor,
                    StowedQty = stowedQty,
                    NeededByCurrentBay = needed,
                    MatchingBaySlot = baySlot ?? string.Empty,
                    LocalAskListingId = askListingId,
                    LocalAskUnitMinor = askUnitMinor,
                    LocalAskQty = askQty,
                    WorksRecipeId = def.WorksRecipeId,
                    WorksWorkUnits = worksWu,
                    WorksBomReadinessPct = worksReadyPct,
                    WorksEstimatedCostMinor = worksEstCost,
                    Verdict = verdict,
                    VerdictLabel = verdictLabel,
                    MarketQuoteCommand = mktQuoteCmd,
                    WorksQuoteCommand = $"+works/quote {def.WorksRecipeId}"
                });
            }

            rows.Sort((a, b) =>
            {
                if (a.NeededByCurrentBay != b.NeededByCurrentBay) return a.NeededByCurrentBay ? -1 : 1;
                int aSt = a.StowedQty > 0 ? 1 : 0;
                int bSt = b.StowedQty > 0 ? 1 : 0;
                if (aSt != bSt) return bSt.CompareTo(aSt);
                int aLoc = a.LocalAskUnitMinor.HasValue ? 1 : 0;
                int bLoc = b.LocalAskUnitMinor.HasValue ? 1 : 0;
                if (aLoc != bLoc) return bLoc.CompareTo(aLoc);
                int rCmp = b.WorksBomReadinessPct.CompareTo(a.WorksBomReadinessPct);
                return rCmp != 0 ? rCmp : a.WorksWorkUnits.CompareTo(b.WorksWorkUnits);
            });

            int limit = Math.Max(1, maxRows);
            if (rows.Count > limit) rows.RemoveRange(limit, rows.Count - limit);
            return rows;
        }

        // ── Wave OU: Mining Haul & Deposit Yield Advisor + Bay Ordnance & Munitions Restock Planner ──

        private static ShippedMiningOreDef MiningOre(string ore, string label)
        {
            var mill = Ref.MillOf(ore);
            return new ShippedMiningOreDef(
                ore, label, Ref.GoodVolumeL(ore), Ref.GoodPrice(ore),
                mill?.Id ?? string.Empty, mill?.Inputs[0].Qty ?? 0, mill?.Output ?? string.Empty, mill?.OutputQty ?? 0);
        }

        /// <summary>The four ores as they come out of the ground, and what each is milled into.</summary>
        public static readonly ShippedMiningOreDef[] ShippedMiningOres =
        {
            MiningOre("metal_ore", "Metal Ore"),
            MiningOre("ice_ore", "Ice Ore"),
            MiningOre("carbon_ore", "Carbon Ore"),
            MiningOre("strategic_ore", "Strategic Ore")
        };

        public static MiningYieldAdvisorPlan BuildMiningYieldAdvisor(
            TacSimTradeAndShipState trade,
            ParsedClaimsPortfolio miningClaims = null)
        {
            var stowed = CollectStowedQuantities(trade);
            var hold = HoldRoom(trade);
            int fullMassT = Math.Max(1, (int)(hold.MaxKg / 1000L));
            long fullVolL = hold.MaxL;

            var plan = new MiningYieldAdvisorPlan();
            long totalStowedVal = 0L;

            for (int i = 0; i < ShippedMiningOres.Length; i++)
            {
                var def = ShippedMiningOres[i];
                int byVolT = Math.Max(1, (int)(fullVolL / Math.Max(1, def.VolumeLPerTonne)));
                int maxFullT = Math.Max(1, Math.Min(fullMassT, byVolT));

                bool hasLiveBid = TryBestSaleForGood(trade, def.OreGood, maxFullT, out _, out long bidUnit, out string buyerPort);
                long effectiveBid = hasLiveBid ? bidUnit : def.ReferenceMinor;
                if (!hasLiveBid) buyerPort = "Reference";
                long RawValueMinor(int tonnes) =>
                    hasLiveBid ? BestSaleValueMinor(trade, def.OreGood, tonnes) : def.ReferenceMinor * tonnes;
                long rawHoldVal = RawValueMinor(maxFullT);

                stowed.TryGetValue(def.OreGood, out int stowedT);
                long stowedVal = RawValueMinor(stowedT);
                totalStowedVal += stowedVal;

                long? refHoldVal = null;
                string worksCmd = string.Empty;
                if (!string.IsNullOrEmpty(def.RefineRecipeId) && !string.IsNullOrEmpty(def.RefineOutGood) && def.RefineInQty > 0)
                {
                    int batches = maxFullT / def.RefineInQty;
                    if (TryBestSaleForGood(trade, def.RefineOutGood, batches * def.RefineOutQty, out long outSale, out _, out _))
                        refHoldVal = outSale + RawValueMinor(maxFullT - batches * def.RefineInQty);
                    int qBatches = Math.Max(1, stowedT / def.RefineInQty);
                    worksCmd = $"+works/quote {def.RefineRecipeId} {qBatches}";
                }

                plan.Ores.Add(new MiningOreYieldRow
                {
                    OreGood = def.OreGood,
                    Label = def.Label,
                    VolumeLPerTonne = def.VolumeLPerTonne,
                    LiveBidUnitMinor = effectiveBid,
                    IsLiveQuote = hasLiveBid,
                    BestBuyerPort = buyerPort,
                    MaxFullHoldTonnes = maxFullT,
                    FullHoldRawValueMinor = rawHoldVal,
                    FullHoldRefinedValueMinor = refHoldVal,
                    StowedTonnes = stowedT,
                    StowedRawValueMinor = stowedVal,
                    WorksQuoteCommand = worksCmd
                });
            }

            plan.Ores.Sort((a, b) => b.FullHoldRawValueMinor.CompareTo(a.FullHoldRawValueMinor));

            if (miningClaims?.Claims != null && miningClaims.Claims.Count > 0)
            {
                int renewCount = 0;
                int floorRem = 0;
                ParsedMiningClaim topClaim = null;
                for (int c = 0; c < miningClaims.Claims.Count; c++)
                {
                    var cl = miningClaims.Claims[c];
                    if (cl.CanRenew) renewCount++;
                    floorRem += Math.Max(0, cl.FloorT - cl.WorkedT);
                    if (topClaim == null) topClaim = cl;
                    else if (cl.CanRenew && !topClaim.CanRenew) topClaim = cl;
                    else if (cl.CanRenew == topClaim.CanRenew && cl.WorkedPct < topClaim.WorkedPct) topClaim = cl;
                }
                plan.ClaimsUrgency.TotalClaims = miningClaims.Claims.Count;
                plan.ClaimsUrgency.RenewalReadyCount = renewCount;
                plan.ClaimsUrgency.WorkFloorRemainingTonnes = floorRem;
                if (topClaim != null)
                {
                    plan.ClaimsUrgency.TopClaimSite = topClaim.Site;
                    plan.ClaimsUrgency.TopClaimBlock = topClaim.Block;
                    plan.ClaimsUrgency.TopClaimWorkedPct = topClaim.WorkedPct;
                    plan.ClaimsUrgency.TopClaimPlotCommand = PlanTo(trade, TacSimTradeAndShipState.VenueNamed(topClaim.Site, out _));
                    plan.ClaimsUrgency.TopClaimRenewCommand = topClaim.CanRenew ? topClaim.RenewCommand : string.Empty;
                }
            }

            if (plan.Ores.Count > 0)
            {
                plan.BestOreGood = plan.Ores[0].OreGood;
                plan.BestOreLabel = plan.Ores[0].Label;
                plan.BestFullHoldRevenueMinor = plan.Ores[0].FullHoldRawValueMinor;
            }
            plan.TotalStowedOreValueMinor = totalStowedVal;
            plan.RefreshClaimsCommand = "+claim/list";
            return plan;
        }

        private static ShippedMunitionDef Munition(string recipeId)
        {
            var recipe = Ref.RecipeOf(recipeId);
            string good = recipe.Output;
            return new ShippedMunitionDef(
                good, recipe.Label, Ref.Text("goods", good, "unit"), Ref.Int("goods", good, "rounds_per_unit"),
                Ref.GoodMassKg(good), Ref.GoodVolumeL(good), Ref.GoodPrice(good), recipeId, recipe.OutputQty);
        }

        /// <summary>The seven munitions goods.</summary>
        public static readonly ShippedMunitionDef[] ShippedMunitions =
        {
            Munition("ap_30"), Munition("ball_762"), Munition("he_105"), Munition("missile"),
            Munition("pd_box"), Munition("spinal_round"), Munition("torpedo")
        };

        public static MunitionsRestockPlan BuildMunitionsRestockPlan(
            TacSimTradeAndShipState trade,
            TacSimBayFacts bay = null)
        {
            var stowed = CollectStowedQuantities(trade);

            // What the jobs of the quote load, by good.
            var loads = new Dictionary<string, (int Rounds, int Units)>(StringComparer.OrdinalIgnoreCase);
            foreach (var job in bay?.Jobs ?? new List<JsonNode>())
            {
                var load = job["job"];
                if (load["good"].Kind != JsonKind.String || !load["rounds"].IsNumber || !load["units"].IsNumber) continue;
                string slug = NormalizeGoodSlug(load.Str("good"));
                loads.TryGetValue(slug, out var before);
                loads[slug] = (before.Rounds + load.Int("rounds"), before.Units + load.Int("units"));
            }

            var plan = new MunitionsRestockPlan();
            int totalShortUnits = 0;
            long totalBuyCost = 0L;

            for (int i = 0; i < ShippedMunitions.Length; i++)
            {
                var def = ShippedMunitions[i];
                loads.TryGetValue(def.GoodId, out var need);
                int missingRounds = need.Rounds, unitsNeeded = need.Units;
                stowed.TryGetValue(def.GoodId, out int stowedUnits);
                int shortfall = Math.Max(0, unitsNeeded - stowedUnits);
                totalShortUnits += shortfall;

                var matchingAsks = new List<MarketListingRow>();
                if (trade?.Listings != null)
                {
                    for (int li = 0; li < trade.Listings.Count; li++)
                    {
                        var row = trade.Listings[li];
                        if (row == null || row.IsWantedBid || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                        if (NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName) == def.GoodId)
                            matchingAsks.Add(row);
                    }
                }
                matchingAsks.Sort((a, b) => a.UnitPriceMinor.CompareTo(b.UnitPriceMinor));
                MarketListingRow bestAsk = matchingAsks.Count > 0 ? matchingAsks[0] : null;
                ulong? askListingId = (bestAsk != null && bestAsk.ListingId > 0UL) ? (ulong?)bestAsk.ListingId : null;
                long? askUnit = bestAsk != null ? (long?)bestAsk.UnitPriceMinor : null;
                int askQty = 0;
                for (int ai = 0; ai < matchingAsks.Count; ai++) askQty += matchingAsks[ai].Quantity;

                int targetQuoteQty = shortfall > 0 ? shortfall : 1;
                long buyShortCost = CostOfNeed(trade, def.GoodId, shortfall);
                totalBuyCost += buyShortCost;

                int batches = shortfall > 0
                    ? Math.Max(1, (shortfall + Math.Max(1, def.WorksOutputUnits) - 1) / Math.Max(1, def.WorksOutputUnits))
                    : 1;
                var bom = BuildRecipeProcurementPlan(trade, def.WorksRecipeId, batches);
                int worksWu = bom != null ? bom.TotalWorkUnits : 122 * batches;
                int worksReadyPct = bom != null ? bom.ReadinessPct : 0;
                long? worksEstCost = bom != null && bom.AllLocallyBuyable ? bom.EstimatedShortfallCostMinor : null;

                string verdict = "unquoted";
                if (unitsNeeded > 0 && shortfall == 0) verdict = "stowed";
                else if (askUnit.HasValue && worksEstCost.HasValue)
                {
                    long buyBatchEquiv = CostOfNeed(trade, def.GoodId, batches * def.WorksOutputUnits);
                    verdict = worksEstCost.Value < buyBatchEquiv ? "ask_fee" : "buy_local";
                }
                else if (askUnit.HasValue) verdict = "buy_local";
                else if (worksEstCost.HasValue || worksReadyPct == 100) verdict = "craft_only";

                string verdictLabel = verdict == "stowed"
                    ? "Stowed Ready"
                    : verdict == "ask_fee"
                        ? "Quote Works Fee"
                        : verdict == "buy_local"
                            ? "Buy Local"
                            : verdict == "craft_only"
                                ? "Craft at Works"
                                : "Check Works";

                int quoteQty = bestAsk != null ? Math.Max(1, Math.Min(targetQuoteQty, bestAsk.Quantity)) : 0;
                string mktQuoteCmd = (askListingId.HasValue && quoteQty > 0) ? $"+market/quote {askListingId.Value}={quoteQty}" : string.Empty;
                string worksQuoteCmd = batches > 1 ? $"+works/quote {def.WorksRecipeId} {batches}" : $"+works/quote {def.WorksRecipeId}";

                plan.Rows.Add(new MunitionsRestockRow
                {
                    GoodId = def.GoodId,
                    Label = def.Label,
                    LedgerUnit = def.LedgerUnit,
                    RoundsPerUnit = def.RoundsPerUnit,
                    MissingRoundsInBay = missingRounds,
                    UnitsNeededForBay = unitsNeeded,
                    StowedUnits = stowedUnits,
                    ShortfallUnits = shortfall,
                    LocalAskListingId = askListingId,
                    LocalAskUnitMinor = askUnit,
                    LocalAskQty = askQty,
                    BuyShortfallCostMinor = buyShortCost,
                    WorksRecipeId = def.WorksRecipeId,
                    WorksBatchesNeeded = batches,
                    WorksOutputUnitsTotal = batches * def.WorksOutputUnits,
                    WorksWorkUnits = worksWu,
                    WorksBomReadinessPct = worksReadyPct,
                    WorksEstimatedCostMinor = worksEstCost,
                    Verdict = verdict,
                    VerdictLabel = verdictLabel,
                    MarketQuoteCommand = mktQuoteCmd,
                    WorksQuoteCommand = worksQuoteCmd
                });
            }

            plan.Rows.Sort((a, b) =>
            {
                int aNeed = a.UnitsNeededForBay > 0 ? 1 : 0;
                int bNeed = b.UnitsNeededForBay > 0 ? 1 : 0;
                if (aNeed != bNeed) return bNeed.CompareTo(aNeed);
                int sCmp = b.ShortfallUnits.CompareTo(a.ShortfallUnits);
                if (sCmp != 0) return sCmp;
                int aLoc = a.LocalAskUnitMinor.HasValue ? 1 : 0;
                int bLoc = b.LocalAskUnitMinor.HasValue ? 1 : 0;
                return bLoc.CompareTo(aLoc);
            });

            plan.TotalShortfallUnits = totalShortUnits;
            plan.TotalEstimatedBuyCostMinor = totalBuyCost;
            return plan;
        }

        // ── Wave OV: Stowed Cargo Portfolio Liquidation & Cross-Port Arbitrage + Port Locker Rent Advisor ──

        /// <summary>What a cargo is best milled into: one good alone, but for alloys, whose fittings take some carbon ore too.</summary>
        private static Ref.Recipe PrimaryRefine(string good) => good == "structural_alloys" ? Ref.RecipeOf("fittings") : Ref.MillOf(good);

        public static CargoLiquidationPlan BuildCargoLiquidationPlan(TacSimTradeAndShipState trade)
        {
            var plan = new CargoLiquidationPlan();
            if (trade == null) return plan;

            string originHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(trade.ActiveVenue) ? trade.ActiveVenue : trade.ShipDockedPort);
            var holdMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var lockerMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var allGoods = new List<string>();
            var seenGoods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddMap(IReadOnlyList<HoldCargoLot> lots, Dictionary<string, int> dst)
            {
                if (lots == null) return;
                for (int i = 0; i < lots.Count; i++)
                {
                    var lot = lots[i];
                    if (lot == null || lot.Quantity <= 0) continue;
                    string slug = NormalizeGoodSlug(!string.IsNullOrEmpty(lot.GoodId) ? lot.GoodId : lot.Label);
                    if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions") continue;
                    dst.TryGetValue(slug, out int cur);
                    dst[slug] = cur + lot.Quantity;
                    if (seenGoods.Add(slug)) allGoods.Add(slug);
                }
            }

            AddMap(trade.CargoLots, holdMap);
            if (trade.PortLockerOpen) AddMap(trade.PortLockerItems, lockerMap);

            long totalLocal = 0L;
            long totalBest = 0L;

            for (int g = 0; g < allGoods.Count; g++)
            {
                string slug = allGoods[g];
                holdMap.TryGetValue(slug, out int holdQty);
                lockerMap.TryGetValue(slug, out int lockerQty);
                int totalQty = holdQty + lockerQty;
                if (totalQty <= 0) continue;

                MarketListingRow bestLocalBid = null;
                if (trade.Listings != null)
                {
                    for (int li = 0; li < trade.Listings.Count; li++)
                    {
                        var row = trade.Listings[li];
                        if (row == null || !row.IsWantedBid || !row.IsFunded || row.UnitPriceMinor <= 0L) continue;
                        if (NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName) != slug) continue;
                        if (bestLocalBid == null || row.UnitPriceMinor > bestLocalBid.UnitPriceMinor) bestLocalBid = row;
                    }
                }

                ulong? localListingId = (bestLocalBid != null && bestLocalBid.ListingId > 0UL) ? (ulong?)bestLocalBid.ListingId : null;
                long? localBidUnit = bestLocalBid != null ? (long?)bestLocalBid.UnitPriceMinor : null;
                int localBidQty = bestLocalBid != null ? Math.Max(0, bestLocalBid.Quantity) : 0;
                var sale = PlanLocalSale(trade, slug, bestLocalBid);
                long localVal = PricedUnits.PriceFromBook(LocalBidLevels(trade, slug), totalQty, out int localSold);

                string remotePortId = string.Empty;
                string remotePortName = string.Empty;
                long? remoteBidUnit = null;
                long? remoteVal = null;
                int remoteUnsold = 0;
                if (trade.BulletinByGood != null && trade.BulletinByGood.TryGetValue(slug, out var bQuotes) && bQuotes != null)
                {
                    for (int bi = 0; bi < bQuotes.Count; bi++)
                    {
                        var q = bQuotes[bi];
                        if (q == null || q.IsCurrentPort || !q.BestBidMinor.HasValue || q.BestBidMinor.Value <= 0L) continue;
                        long worth = new PricedUnits(q.BestBidMinor.Value, q.BidQuantity).Worth(totalQty);
                        if (worth > (remoteVal ?? 0L))
                        {
                            remoteVal = worth;
                            remoteUnsold = totalQty - Math.Min(totalQty, q.BidQuantity);
                            remoteBidUnit = q.BestBidMinor.Value;
                            remotePortId = NormalizeCorridorHubId(!string.IsNullOrEmpty(q.PortId) ? q.PortId : (!string.IsNullOrEmpty(q.Venue) ? q.Venue : q.PortName));
                            remotePortName = !string.IsNullOrEmpty(q.PortName) ? q.PortName : (!string.IsNullOrEmpty(q.PortId) ? q.PortId : q.Venue);
                        }
                    }
                }

                long? haulUplift = remoteVal.HasValue
                    ? (localBidUnit.HasValue ? (long?)(remoteVal.Value - localVal) : remoteVal)
                    : null;
                var risk = !string.IsNullOrEmpty(remotePortId)
                    ? ResolveCorridorRisk(originHub, remotePortId)
                    : (CorridorId: string.Empty, RiskTier: "low", HazardHint: "local lane");

                string refRecipe = string.Empty;
                int refBatches = 0;
                long? refVal = null;
                var refSpec = PrimaryRefine(slug);
                if (refSpec != null)
                {
                    refRecipe = refSpec.Id;
                    refBatches = totalQty / refSpec.Inputs[0].Qty;
                    if (refBatches > 0 && TryBestSaleForGood(trade, refSpec.Output, refBatches * refSpec.OutputQty, out long outSale, out _, out _))
                    {
                        refVal = outSale + BestSaleValueMinor(trade, slug, totalQty - refBatches * refSpec.Inputs[0].Qty);
                    }
                }

                string bestAct = "hold_no_bid";
                long bestVal = 0L;
                if (localVal > 0L) { bestAct = "sell_local"; bestVal = localVal; }
                if (remoteVal.HasValue && remoteVal.Value > bestVal) { bestAct = "haul_remote"; bestVal = remoteVal.Value; }

                string bestLabel = bestAct == "haul_remote"
                    ? "Haul Remote"
                    : bestAct == "sell_local"
                        ? "Sell Local"
                        : "No Local Bid";

                string plotCmd = PlanTo(trade, remotePortId);
                string refCmd = (!string.IsNullOrEmpty(refRecipe) && refBatches > 0) ? $"+works/quote {refRecipe} {refBatches}" : string.Empty;

                totalLocal += localVal;
                totalBest += bestVal;

                plan.Rows.Add(new CargoLiquidationRow
                {
                    GoodId = slug,
                    Label = bestLocalBid != null && !string.IsNullOrEmpty(bestLocalBid.ItemName) ? bestLocalBid.ItemName : slug.Replace('_', ' '),
                    HoldQty = holdQty,
                    LockerQty = lockerQty,
                    TotalQty = totalQty,
                    LocalBidListingId = localListingId,
                    LocalBidUnitMinor = localBidUnit,
                    LocalBidQty = localBidQty,
                    LocalSellQty = sale.SellQty,
                    LocalValueMinor = localVal,
                    LocalUnsoldQty = totalQty - localSold,
                    RemoteBestPortId = remotePortId,
                    RemoteBestPortName = remotePortName,
                    RemoteBestBidMinor = remoteBidUnit,
                    RemoteValueMinor = remoteVal,
                    RemoteUnsoldQty = remoteUnsold,
                    HaulUpliftMinor = haulUplift,
                    CorridorRiskTier = risk.RiskTier,
                    CorridorHazardHint = risk.HazardHint,
                    RefineRecipeId = refRecipe,
                    RefineBatches = refBatches,
                    RefinedValueMinor = refVal,
                    BestAction = bestAct,
                    BestActionLabel = bestLabel,
                    BestValueMinor = bestVal,
                    SellLocalCommand = sale.SellCommand,
                    LockerSellQty = sale.LockerSellQty,
                    SellLockerCommand = sale.SellLockerCommand,
                    LoadLockerQty = sale.LoadQty,
                    LoadLockerCommand = sale.LoadCommand,
                    PlotHaulCommand = plotCmd,
                    RefineQuoteCommand = refCmd
                });
            }

            plan.Rows.Sort((a, b) =>
            {
                int cmp = b.BestValueMinor.CompareTo(a.BestValueMinor);
                return cmp != 0 ? cmp : b.TotalQty.CompareTo(a.TotalQty);
            });
            plan.TotalLocalValueMinor = totalLocal;
            plan.TotalBestStrategyValueMinor = totalBest;
            plan.TotalUnrealizedUpliftMinor = Math.Max(0L, totalBest - totalLocal);
            return plan;
        }

        /// <summary>The part of the plan's best value that the hold's stock, or the locker's, stands for.</summary>
        private static long ValueShareMinor(CargoLiquidationPlan plan, Func<CargoLiquidationRow, int> stock)
        {
            long total = 0L;
            if (plan == null) return total;
            foreach (var row in plan.Rows)
                total += TacSimTradeAndShipState.RoundHalfUp((double)row.BestValueMinor * stock(row) / row.TotalQty);
            return total;
        }

        public static LockerEconomicsAdvisor BuildLockerEconomicsAdvisor(
            TacSimTradeAndShipState trade,
            CargoLiquidationPlan liquidation = null)
        {
            bool isOpen = trade != null && trade.PortLockerOpen;
            long massKg = trade != null ? Math.Max(0L, trade.PortLockerMassKg) : 0L;
            long massLimitKg = (trade != null && trade.PortLockerMassLimitKg > 0L) ? trade.PortLockerMassLimitKg : Ref.Constant("locker_kg");
            long volL = trade != null ? Math.Max(0L, trade.PortLockerVolumeL) : 0L;
            long volLimitL = (trade != null && trade.PortLockerVolumeLimitL > 0L) ? trade.PortLockerVolumeLimitL : Ref.Constant("locker_l");
            int massPct = Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt(massKg * 100.0 / massLimitKg));
            int volPct = Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt(volL * 100.0 / volLimitL));
            int utilPct = Math.Max(massPct, volPct);
            string binding = volPct > massPct ? "Volume" : "Mass";

            int startedTonnes = massKg > 0L ? (int)((massKg + 999L) / 1000L) : 0;
            long dailyRent = isOpen
                ? (trade.PortLockerRateMinor > 0L ? trade.PortLockerRateMinor : startedTonnes * LockerMinorPerTDay)
                : 0L;
            long arrears = isOpen ? Math.Max(0L, trade.PortLockerArrearsMinor) : 0L;

            long totalLockerVal = 0L;
            long lockerUplift = 0L;
            if (isOpen)
            {
                var liq = liquidation ?? BuildCargoLiquidationPlan(trade);
                totalLockerVal = ValueShareMinor(liq, r => r.LockerQty);
                for (int i = 0; i < liq.Rows.Count; i++)
                {
                    var r = liq.Rows[i];
                    if (r.LockerQty <= 0 || r.TotalQty <= 0) continue;
                    double frac = (double)r.LockerQty / r.TotalQty;
                    long up = Math.Max(0L, r.BestValueMinor - r.LocalValueMinor);
                    lockerUplift += TacSimTradeAndShipState.RoundHalfUp(up * frac);
                }
            }

            int monthlyDragPct = (dailyRent > 0L && totalLockerVal > 0L)
                ? TacSimTradeAndShipState.RoundHalfUpInt(dailyRent * 30.0 * 100.0 / totalLockerVal)
                : 0;
            int? breakEvenDays = (dailyRent > 0L && lockerUplift > 0L)
                ? (int?)(lockerUplift / dailyRent)
                : null;

            string status = "closed";
            bool unread = trade != null && trade.PortLockerUnread;
            string statusLabel = unread ? "Not Known" : "No Locker";
            string note = unread
                ? TacSimTradeAndShipState.LockerUnreadText
                : $"Open a port locker (+locker/open) to stage up to {Tonnes(Ref.Constant("locker_kg"))} t / {Tonnes(Ref.Constant("locker_l"))} m3 at {LockerMinorPerTDay / 100L} cr/t per IC day.";
            if (isOpen)
            {
                if (arrears > 0L)
                {
                    status = "arrears";
                    statusLabel = "Arrears Due";
                    note = $"Locker owes {FormatMinorCreditsCompact(arrears)} in unpaid rent — fund your account and run +locker to clear arrears.";
                }
                else if (massKg == 0L && (trade.PortLockerItems == null || trade.PortLockerItems.Count == 0))
                {
                    status = "empty_open";
                    statusLabel = "Empty Locker";
                    note = "Locker is open and empty (0 cr/day rent while empty). Ready to receive buys or overflow cargo.";
                }
                else if (monthlyDragPct >= 15)
                {
                    status = "high_drag";
                    statusLabel = "High Rent Drag";
                    note = $"30-day rent eats ~{monthlyDragPct}% of locker inventory value — sell locally or load out soon.";
                }
                else
                {
                    status = "healthy";
                    statusLabel = "Healthy Storage";
                    note = breakEvenDays.HasValue
                        ? $"Storage rent ({FormatMinorCreditsCompact(dailyRent)}/day) stays profitable for up to {breakEvenDays.Value} IC day(s) of holding uplift."
                        : $"Storage rent is {FormatMinorCreditsCompact(dailyRent)}/day ({utilPct}% {binding.ToLowerInvariant()}-bound).";
                }
            }

            return new LockerEconomicsAdvisor
            {
                IsOpen = isOpen,
                MassKg = massKg,
                MassLimitKg = massLimitKg,
                VolumeL = volL,
                VolumeLimitL = volLimitL,
                UtilizationPct = utilPct,
                BindingConstraint = binding,
                StartedTonnes = startedTonnes,
                DailyRentMinor = dailyRent,
                ArrearsMinor = arrears,
                TotalLockerValueMinor = totalLockerVal,
                LockerUnrealizedUpliftMinor = lockerUplift,
                MonthlyRentDragPct = monthlyDragPct,
                BreakEvenHoldDays = breakEvenDays,
                Status = status,
                StatusLabel = statusLabel,
                AdvisoryNote = note,
                CheckLockerCommand = "+locker",
                OpenLockerCommand = !isOpen && !unread ? "+locker/open" : string.Empty,
                CheckDebtsCommand = arrears > 0L ? "+debts" : string.Empty
            };
        }

        // ── Wave OW: Active Industry Order Queue Aggregator & Local Market-Making Spread Advisor ──

        private static string FormatPlainCreditsMajor(long minor)
        {
            long safe = Math.Max(0L, minor);
            long whole = safe / 100L;
            long frac = safe % 100L;
            return frac == 0L
                ? whole.ToString(CultureInfo.InvariantCulture)
                : $"{whole.ToString(CultureInfo.InvariantCulture)}.{frac:00}";
        }

        public static List<MarketMakerSpreadRow> BuildMarketMakerSpreadAdvisor(
            TacSimTradeAndShipState trade,
            int maxRows = 6)
        {
            var rows = new List<MarketMakerSpreadRow>();
            if (trade?.Listings == null || trade.Listings.Count == 0) return rows;

            var stowed = CollectStowedQuantities(trade);
            long? creditsMinor = KnownCreditsMinor(trade);
            int freeMassT = Math.Max(1, (int)(HoldRoom(trade).FreeKg / 1000L));

            var askByGood = new Dictionary<string, (long LowestMinor, int TotalQty, string Label)>(StringComparer.OrdinalIgnoreCase);
            var bidByGood = new Dictionary<string, (long HighestMinor, int TotalQty, string Label)>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < trade.Listings.Count; i++)
            {
                var row = trade.Listings[i];
                if (row == null || row.UnitPriceMinor <= 0L) continue;
                string slug = NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName);
                if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions") continue;
                string label = !string.IsNullOrEmpty(row.ItemName) ? row.ItemName : slug.Replace('_', ' ');

                if (!row.IsWantedBid)
                {
                    if (row.Quantity <= 0) continue;
                    if (!askByGood.TryGetValue(slug, out var prev))
                        askByGood[slug] = (row.UnitPriceMinor, row.Quantity, label);
                    else
                        askByGood[slug] = (Math.Min(prev.LowestMinor, row.UnitPriceMinor), prev.TotalQty + row.Quantity, prev.Label);
                }
                else if (row.IsFunded)
                {
                    int bq = Math.Max(1, row.Quantity);
                    if (!bidByGood.TryGetValue(slug, out var prev))
                        bidByGood[slug] = (row.UnitPriceMinor, bq, label);
                    else
                        bidByGood[slug] = (Math.Max(prev.HighestMinor, row.UnitPriceMinor), prev.TotalQty + bq, prev.Label);
                }
            }

            foreach (var kv in askByGood)
            {
                string slug = kv.Key;
                var ask = kv.Value;
                if (!bidByGood.TryGetValue(slug, out var bid) || ask.LowestMinor <= bid.HighestMinor) continue;
                long spread = ask.LowestMinor - bid.HighestMinor;
                int spreadPct = TacSimTradeAndShipState.RoundHalfUpInt(spread * 100.0 / Math.Max(1L, bid.HighestMinor));
                long tick = spread >= 400L ? 100L : Math.Max(1L, spread / 4L);
                long sugBid = bid.HighestMinor + tick;
                long sugAsk = ask.LowestMinor - tick;
                if (sugAsk <= sugBid) continue;

                long flipMargin = sugAsk - sugBid;
                int flipRoi = TacSimTradeAndShipState.RoundHalfUpInt(flipMargin * 100.0 / Math.Max(1L, sugBid));
                stowed.TryGetValue(slug, out int stowedQty);
                int affordQty = creditsMinor.HasValue ? AffordableUnits(creditsMinor, sugBid) : 10;
                int recBidQty = Math.Min(25, Math.Min(freeMassT, affordQty));
                long estProfit = flipMargin * (stowedQty > 0 ? stowedQty : recBidQty);

                string tier = flipRoi >= 15 ? "wide" : (flipRoi >= 6 ? "moderate" : "tight");
                string tierLabel = tier == "wide" ? "Wide Spread" : (tier == "moderate" ? "Moderate Spread" : "Tight Spread");

                rows.Add(new MarketMakerSpreadRow
                {
                    GoodId = slug,
                    Label = !string.IsNullOrEmpty(ask.Label) ? ask.Label : bid.Label,
                    BestLocalBidMinor = bid.HighestMinor,
                    LowestLocalAskMinor = ask.LowestMinor,
                    LocalBidDepthQty = bid.TotalQty,
                    LocalAskDepthQty = ask.TotalQty,
                    SpreadMinor = spread,
                    SpreadPct = spreadPct,
                    SuggestedBidMinor = sugBid,
                    SuggestedAskMinor = sugAsk,
                    SuggestedBidCrText = FormatPlainCreditsMajor(sugBid),
                    SuggestedAskCrText = FormatPlainCreditsMajor(sugAsk),
                    NetFlipMarginMinor = flipMargin,
                    NetFlipRoiPct = flipRoi,
                    StowedQty = stowedQty,
                    RecommendedBidQty = recBidQty,
                    EstFlipProfitMinor = estProfit,
                    Tier = tier,
                    TierLabel = tierLabel,
                    DepthCommand = $"+market/depth tacsim:{slug}",
                    HistoryCommand = $"+market/history tacsim:{slug}"
                });
            }

            rows.Sort((a, b) =>
            {
                int cmp = b.NetFlipRoiPct.CompareTo(a.NetFlipRoiPct);
                return cmp != 0 ? cmp : b.EstFlipProfitMinor.CompareTo(a.EstFlipProfitMinor);
            });
            int limit = Math.Max(1, maxRows);
            if (rows.Count > limit) rows.RemoveRange(limit, rows.Count - limit);
            return rows;
        }

        // ── Wave OX: Voyage Pre-Flight Fuel/Provisions Readiness Checklist & Debt Solvency Paydown Planner ──

        private static string PortNameOr(string id) => Ref.HasPort(id) ? Ref.PortName(id) : id;

        /// <summary>
        /// What the ship carries and what the bay reports. The client holds no true burn for a
        /// passage, so this never says a ship is ready to leave: `+ship/plan` prints the server's
        /// figures (53a B-027).
        /// </summary>
        public static VoyagePreflightChecklist BuildVoyagePreflightChecklist(
            TacSimTradeAndShipState trade,
            string destPortId,
            TacSimBayFacts bay = null)
        {
            string originHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(trade?.ActiveVenue) ? trade.ActiveVenue : trade?.ShipDockedPort);
            if (string.IsNullOrEmpty(originHub)) originHub = "ceres";
            string rawDest = NormalizeCorridorHubId(destPortId);
            string destHub = (!string.IsNullOrEmpty(rawDest) && rawDest != originHub)
                ? rawDest
                : (originHub == "ceres" ? "stickney" : "ceres");
            string destName = PortNameOr(destHub);
            string planCmd = PlanTo(trade, destHub);

            bool hullDamaged = bay?.NeedsRepair == true;
            bool ordnanceShort = bay?.ShortOfRounds == true;
            bool needsRepair = hullDamaged || ordnanceShort;

            return new VoyagePreflightChecklist
            {
                OriginPortId = originHub,
                DestPortId = destHub,
                DestPortName = destName,
                HavePropellantTonnes = trade != null ? Math.Max(0, trade.TankTonnes) : 0,
                MaxPropellantTonnes = (trade != null && trade.TankLimitTonnes > 0) ? trade.TankLimitTonnes : Ref.HullTonnes("dray", "propellant_kg"),
                HaveProvisionsDays = trade != null ? Math.Max(0, trade.StoresCrewDays) : 0,
                MaxProvisionsDays = (trade != null && trade.StoresLimitCrewDays > 0) ? trade.StoresLimitCrewDays : Ref.LockerCrewDays("dray"),
                HullDamaged = hullDamaged,
                OrdnanceShort = ordnanceShort,
                Status = needsRepair ? "needs_repair" : "plan_required",
                StatusLabel = needsRepair ? "Repair Recommended" : "Run +ship/plan",
                AdvisoryNote = $"Run {(planCmd.Length > 0 ? planCmd : "+ship/plan")} for the true burn",
                PlotRouteCommand = planCmd
            };
        }

        /// <param name="debts">What the player pays by hand, or null while no list has been read. The list holds the
        /// rent of every locker too, so the open locker's own arrears count only without one.</param>
        public static DebtSolvencyPlan BuildDebtSolvencyPlan(
            IReadOnlyList<ParsedDebtCard> debts,
            TacSimTradeAndShipState trade)
        {
            long creditsMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;
            long lockerArrears = (debts == null && trade != null && trade.PortLockerOpen) ? Math.Max(0L, trade.PortLockerArrearsMinor) : 0L;

            var plan = new DebtSolvencyPlan
            {
                LockerArrearsMinor = lockerArrears,
                CreditsMinor = creditsMinor,
                RefreshDebtsCommand = "+debts"
            };

            long totalDebt = 0L;
            int delCount = 0;
            long delTotal = 0L;

            if (debts != null)
            {
                for (int i = 0; i < debts.Count; i++)
                {
                    var d = debts[i];
                    if (d == null) continue;
                    long amt = d.AmountMinor ?? 0L;
                    totalDebt += amt;
                    if (d.IsDelinquent)
                    {
                        delCount++;
                        delTotal += amt;
                    }
                    plan.OrderedDebts.Add(new DebtPaydownItem
                    {
                        Id = d.Id,
                        Creditor = d.Creditor,
                        AmountText = d.AmountText,
                        AmountMinor = amt,
                        Delinquent = d.IsDelinquent,
                        AffordableNow = creditsMinor >= amt,
                        PayCommand = d.PayCommand
                    });
                }
            }

            plan.OrderedDebts.Sort((a, b) =>
            {
                if (a.Delinquent != b.Delinquent) return a.Delinquent ? -1 : 1;
                return a.AmountMinor.CompareTo(b.AmountMinor);
            });

            long totalOblig = totalDebt + lockerArrears;
            bool canClearDel = creditsMinor >= delTotal;
            bool canClearAll = creditsMinor >= totalOblig;
            long shortToFree = Math.Max(0L, totalOblig - creditsMinor);
            long postCash = Math.Max(0L, creditsMinor - totalOblig);

            string status = debts != null ? "debt_free" : "unknown";
            string statusLabel = debts != null ? "Debt Free" : "Debts Unknown";
            if (totalOblig > 0L)
            {
                if (delCount > 0 && !canClearDel)
                {
                    status = "delinquent_urgent";
                    statusLabel = "Delinquent Hold Risk";
                }
                else if (canClearAll)
                {
                    status = "clearable_now";
                    statusLabel = "Clearable Now";
                }
                else
                {
                    status = "servicing";
                    statusLabel = "Servicing Debt";
                }
            }

            plan.DebtCount = plan.OrderedDebts.Count;
            plan.DelinquentCount = delCount;
            plan.TotalDebtMinor = totalDebt;
            plan.DelinquentTotalMinor = delTotal;
            plan.TotalObligationsMinor = totalOblig;
            plan.CanClearDelinquentNow = canClearDel;
            plan.CanClearAllNow = canClearAll;
            plan.ShortfallToDebtFreeMinor = shortToFree;
            plan.PostClearanceCashMinor = postCash;
            plan.Status = status;
            plan.StatusLabel = statusLabel;
            plan.PriorityDebt = plan.OrderedDebts.Count > 0 ? plan.OrderedDebts[0] : null;
            return plan;
        }

        // ── Wave OY: Optimal Multi-Commodity Cargo Mix Solver & Haulage Contract Stacking Planner ──

        private sealed class CargoMixCandidate
        {
            public string GoodId;
            public string Label;
            public long AskMinor;
            public long BidMinor;
            public long MarginMinor;
            public int MaxQty;
            public int VolL;
            public ulong? ListingId;
        }

        private sealed class CargoMixTrial
        {
            public Dictionary<int, int> Qtys = new Dictionary<int, int>();
            public long Profit;
            public int MassT;
            public long VolL;
            public long Spend;
        }

        private static CargoMixTrial GreedyFillCargoMix(
            List<CargoMixCandidate> candidates,
            List<int> order,
            int remMassTInit,
            long remVolLInit,
            long remCreditsInit,
            Dictionary<int, int> seedQty = null)
        {
            var trial = new CargoMixTrial();
            int remMassT = remMassTInit;
            long remVolL = remVolLInit;
            long remCredits = remCreditsInit;

            void Take(int idx, int want)
            {
                var c = candidates[idx];
                trial.Qtys.TryGetValue(idx, out int already);
                int bookLeft = Math.Max(0, c.MaxQty - already);
                int byVol = (int)Math.Min(int.MaxValue, remVolL / Math.Max(1, c.VolL));
                int byCred = (int)Math.Min(int.MaxValue, remCredits / Math.Max(1L, c.AskMinor));
                int add = Math.Max(0, Math.Min(want, Math.Min(bookLeft, Math.Min(remMassT, Math.Min(byVol, byCred)))));
                if (add <= 0) return;
                trial.Qtys[idx] = already + add;
                remMassT -= add;
                remVolL -= (long)add * c.VolL;
                remCredits -= add * c.AskMinor;
                trial.Profit += add * c.MarginMinor;
                trial.MassT += add;
                trial.VolL += (long)add * c.VolL;
                trial.Spend += add * c.AskMinor;
            }

            if (seedQty != null)
            {
                foreach (var kv in seedQty) Take(kv.Key, kv.Value);
            }
            for (int i = 0; i < order.Count; i++)
            {
                if (remMassT <= 0 || remVolL <= 0L) break;
                Take(order[i], candidates[order[i]].MaxQty);
            }
            return trial;
        }

        public static OptimalCargoMixPlan BuildOptimalCargoMixPlan(
            TacSimTradeAndShipState trade,
            string destPortId = null,
            long reservedMassKg = 0L,
            long reservedVolumeL = 0L,
            long reservedCreditsMinor = 0L)
        {
            string originHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(trade?.ActiveVenue) ? trade.ActiveVenue : trade?.ShipDockedPort);
            if (string.IsNullOrEmpty(originHub)) originHub = "ceres";
            string rawDest = NormalizeCorridorHubId(destPortId);
            string destHub = (!string.IsNullOrEmpty(rawDest) && rawDest != originHub)
                ? rawDest
                : (originHub == "ceres" ? "stickney" : "ceres");
            string destName = PortNameOr(destHub);

            var hold = HoldRoom(trade);
            long freeMassKg = Math.Max(0L, hold.FreeKg - Math.Max(0L, reservedMassKg));
            int freeMassT = (int)(freeMassKg / 1000L);
            long freeVolL = Math.Max(0L, hold.FreeL - Math.Max(0L, reservedVolumeL));
            long? creditsMinor = KnownCreditsMinor(trade);
            long availCredits = creditsMinor.HasValue
                ? Math.Max(0L, creditsMinor.Value - Math.Max(0L, reservedCreditsMinor))
                : long.MaxValue;

            var candidates = new List<CargoMixCandidate>();
            if (trade?.Listings != null && trade.BulletinByGood != null && freeMassT > 0 && freeVolL > 0L)
            {
                var bestAsks = new Dictionary<string, (long AskMinor, int Qty, string Label, ulong? ListingId)>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var row = trade.Listings[i];
                    if (row == null || row.IsWantedBid || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                    string slug = NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName);
                    if (string.IsNullOrEmpty(slug) || slug == "propellant" || slug == "provisions") continue;
                    string label = !string.IsNullOrEmpty(row.ItemName) ? row.ItemName : slug.Replace('_', ' ');
                    if (!bestAsks.TryGetValue(slug, out var prev) || row.UnitPriceMinor < prev.AskMinor)
                        bestAsks[slug] = (row.UnitPriceMinor, row.Quantity, label, row.ListingId > 0UL ? (ulong?)row.ListingId : null);
                }

                foreach (var kv in bestAsks)
                {
                    string slug = kv.Key;
                    var ask = kv.Value;
                    if (!trade.BulletinByGood.TryGetValue(slug, out var quotes) || quotes == null) continue;
                    for (int i = 0; i < quotes.Count; i++)
                    {
                        var q = quotes[i];
                        if (q == null || q.IsCurrentPort || !q.BestBidMinor.HasValue || q.BestBidMinor.Value <= ask.AskMinor) continue;
                        string qHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(q.PortId) ? q.PortId : (!string.IsNullOrEmpty(q.Venue) ? q.Venue : q.PortName));
                        if (qHub != destHub) continue;
                        int maxQty = Math.Min(ask.Qty, q.BidQuantity);
                        if (maxQty <= 0) continue;
                        candidates.Add(new CargoMixCandidate
                        {
                            GoodId = slug,
                            Label = ask.Label,
                            AskMinor = ask.AskMinor,
                            BidMinor = q.BestBidMinor.Value,
                            MarginMinor = q.BestBidMinor.Value - ask.AskMinor,
                            MaxQty = maxQty,
                            VolL = UnitVolumeLiters(slug),
                            ListingId = ask.ListingId
                        });
                        break;
                    }
                }
            }

            long singleBestProfit = 0L;
            var singleOrder = new List<int>(1) { 0 };
            for (int i = 0; i < candidates.Count; i++)
            {
                singleOrder[0] = i;
                var tr = GreedyFillCargoMix(candidates, singleOrder, freeMassT, freeVolL, availCredits);
                if (tr.Profit > singleBestProfit) singleBestProfit = tr.Profit;
            }

            var byMassOrder = new List<int>(candidates.Count);
            var byVolOrder = new List<int>(candidates.Count);
            var byRoiOrder = new List<int>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                byMassOrder.Add(i);
                byVolOrder.Add(i);
                byRoiOrder.Add(i);
            }
            byMassOrder.Sort((a, b) => candidates[b].MarginMinor.CompareTo(candidates[a].MarginMinor));
            byVolOrder.Sort((a, b) => ((double)candidates[b].MarginMinor / candidates[b].VolL).CompareTo((double)candidates[a].MarginMinor / candidates[a].VolL));
            byRoiOrder.Sort((a, b) => ((double)candidates[b].MarginMinor / candidates[b].AskMinor).CompareTo((double)candidates[a].MarginMinor / candidates[a].AskMinor));

            var bestTrial = GreedyFillCargoMix(candidates, byMassOrder, freeMassT, freeVolL, availCredits);
            var volTrial = GreedyFillCargoMix(candidates, byVolOrder, freeMassT, freeVolL, availCredits);
            if (volTrial.Profit > bestTrial.Profit) bestTrial = volTrial;
            var roiTrial = GreedyFillCargoMix(candidates, byRoiOrder, freeMassT, freeVolL, availCredits);
            if (roiTrial.Profit > bestTrial.Profit) bestTrial = roiTrial;

            int[] deltas = { 0, -1, 1 };
            for (int i = 0; i < candidates.Count; i++)
            {
                for (int j = 0; j < candidates.Count; j++)
                {
                    if (i == j) continue;
                    var bulky = candidates[i];
                    var dense = candidates[j];
                    if (bulky.VolL <= dense.VolL) continue;
                    long numer = freeVolL - (long)freeMassT * dense.VolL;
                    long denom = bulky.VolL - dense.VolL;
                    long rawQb = numer >= 0L ? (numer / denom) : 0L;
                    for (int d = 0; d < deltas.Length; d++)
                    {
                        int qb = (int)Math.Max(0L, Math.Min(bulky.MaxQty, Math.Min(freeMassT, rawQb + deltas[d])));
                        if (qb <= 0) continue;
                        var seed = new Dictionary<int, int> { { i, qb } };
                        var ord = new List<int>(candidates.Count) { j };
                        for (int k = 0; k < byMassOrder.Count; k++)
                        {
                            int idx = byMassOrder[k];
                            if (idx != i && idx != j) ord.Add(idx);
                        }
                        var tr = GreedyFillCargoMix(candidates, ord, freeMassT, freeVolL, availCredits, seed);
                        if (tr.Profit > bestTrial.Profit) bestTrial = tr;
                    }
                }
            }

            var plan = new OptimalCargoMixPlan
            {
                OriginPortId = originHub,
                DestPortId = destHub,
                DestPortName = destName,
                FreeMassKg = freeMassKg,
                FreeVolumeL = freeVolL,
                AvailableCreditsMinor = creditsMinor.HasValue ? availCredits : 0L,
                UsedMassKg = (long)bestTrial.MassT * 1000L,
                UsedVolumeL = bestTrial.VolL,
                MassUtilizationPct = freeMassKg > 0L ? Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt(bestTrial.MassT * 1000.0 * 100.0 / freeMassKg)) : 0,
                VolumeUtilizationPct = freeVolL > 0L ? Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt(bestTrial.VolL * 100.0 / freeVolL)) : 0,
                TotalSpendMinor = bestTrial.Spend,
                TotalExpectedProfitMinor = bestTrial.Profit,
                SingleGoodBestProfitMinor = singleBestProfit,
                MixProfitBonusMinor = Math.Max(0L, bestTrial.Profit - singleBestProfit),
                PlotRouteCommand = PlanTo(trade, destHub)
            };

            foreach (var kv in bestTrial.Qtys)
            {
                if (kv.Value <= 0) continue;
                var c = candidates[kv.Key];
                plan.Allocations.Add(new CargoMixAllocationRow
                {
                    GoodId = c.GoodId,
                    Label = c.Label,
                    AllocatedQty = kv.Value,
                    UnitAskMinor = c.AskMinor,
                    UnitRemoteBidMinor = c.BidMinor,
                    UnitMarginMinor = c.MarginMinor,
                    MassUsedKg = (long)kv.Value * 1000L,
                    VolumeUsedL = (long)kv.Value * c.VolL,
                    SpendMinor = kv.Value * c.AskMinor,
                    ExpectedProfitMinor = kv.Value * c.MarginMinor,
                    AskListingId = c.ListingId,
                    MarketQuoteCommand = c.ListingId.HasValue ? $"+market/quote {c.ListingId.Value}={kv.Value}" : string.Empty
                });
            }
            plan.Allocations.Sort((a, b) => b.ExpectedProfitMinor.CompareTo(a.ExpectedProfitMinor));
            return plan;
        }

        /// <summary>What the hold keeps for a job. Fuel goes to the tank and provisions to the stores.</summary>
        private static (long MassKg, long VolumeL) HoldLoad(TacSimJobFacts job)
        {
            string stowage = job.Good != null ? Ref.Text("goods", job.Good, "stowage") : string.Empty;
            return stowage == "stow.propellant" || stowage == "stow.provisions" ? (0L, 0L) : (job.MassKg, job.VolumeL);
        }

        internal static JobAndTradeStackPlan BuildJobAndTradeStackPlan(
            IReadOnlyList<TacSimJobFacts> jobs,
            TacSimTradeAndShipState trade,
            string destPortId = null)
        {
            string originHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(trade?.ActiveVenue) ? trade.ActiveVenue : trade?.ShipDockedPort);
            if (string.IsNullOrEmpty(originHub)) originHub = "ceres";
            string rawDest = NormalizeCorridorHubId(destPortId);
            string destHub = (!string.IsNullOrEmpty(rawDest) && rawDest != originHub)
                ? rawDest
                : (originHub == "ceres" ? "stickney" : "ceres");
            string destName = PortNameOr(destHub);

            var matching = jobs.Where(job => job.EndsAt == destHub).OrderByDescending(job => job.PayMinor);

            var plan = new JobAndTradeStackPlan
            {
                DestPortId = destHub,
                DestPortName = destName
            };

            var (_, _, remMassKg, remVolumeL) = HoldRoom(trade);
            long reservedVolumeL = 0L;
            long remCred = KnownCreditsMinor(trade) ?? long.MaxValue;
            foreach (var job in matching)
            {
                var load = HoldLoad(job);
                if (load.MassKg > remMassKg || load.VolumeL > remVolumeL || job.BondMinor > remCred) continue;
                plan.StackedJobs.Add(job);
                remMassKg -= load.MassKg;
                remVolumeL -= load.VolumeL;
                remCred -= job.BondMinor;
                plan.GuaranteedJobPayMinor += job.PayMinor;
                plan.ReservedJobMassKg += load.MassKg;
                reservedVolumeL += load.VolumeL;
                plan.ReservedJobBondMinor += job.BondMinor;
            }

            plan.MatchedJobCount = plan.StackedJobs.Count;
            plan.RemainingCargoMix = BuildOptimalCargoMixPlan(trade, destHub, plan.ReservedJobMassKg, reservedVolumeL, plan.ReservedJobBondMinor);
            plan.SpeculativeCargoProfitMinor = plan.RemainingCargoMix.TotalExpectedProfitMinor;
            plan.CombinedVoyageGrossMinor = plan.GuaranteedJobPayMinor + plan.SpeculativeCargoProfitMinor;
            return plan;
        }

        // ── Wave OZ: Salvage & Restored Hull Deal Advisor ──

        // ── Wave PA: Multi-Port 3-Leg Triangle Trade Loop Finder & 24-Week Price History Mean-Reversion Advisor ──

        private sealed class PortAskQuoteEntry
        {
            public long AskMinor;
            public int AskQty;
            public ulong? ListingId;
            public string Label;
        }

        private sealed class PortBidQuoteEntry
        {
            public long BidMinor;
            public int BidQty;
        }

        private static RoundTripCircuitLeg PickBestTriangleLeg(
            string fromPortId,
            string fromPortName,
            string toPortId,
            string toPortName,
            TacSimTradeAndShipState trade,
            Dictionary<string, Dictionary<string, PortAskQuoteEntry>> asksByPort,
            Dictionary<string, Dictionary<string, PortBidQuoteEntry>> bidsByPort,
            long freeKg,
            long freeL,
            long? creditsMinor)
        {
            if (!asksByPort.TryGetValue(fromPortId, out var fromAsks) ||
                !bidsByPort.TryGetValue(toPortId, out var toBids))
                return null;

            RoundTripCircuitLeg best = null;
            foreach (var kv in fromAsks)
            {
                string slug = kv.Key;
                if (slug == "propellant" || slug == "provisions") continue;
                var ask = kv.Value;
                if (!toBids.TryGetValue(slug, out var bid) || bid.BidMinor <= ask.AskMinor) continue;

                long unitMargin = bid.BidMinor - ask.AskMinor;
                int bookCap = Math.Min(ask.AskQty, bid.BidQty);
                var clamped = ClampCircuitLegQuantity(trade, slug, ask.AskMinor, bookCap, freeKg, freeL, creditsMinor);
                if (clamped.Qty <= 0) continue;
                long legGross = unitMargin * clamped.Qty;

                if (best == null || legGross > best.LegGrossProfitMinor)
                {
                    best = new RoundTripCircuitLeg
                    {
                        GoodId = slug,
                        ItemLabel = ask.Label,
                        BuyPortName = fromPortName,
                        SellPortName = toPortName,
                        BuyUnitMinor = ask.AskMinor,
                        SellUnitMinor = bid.BidMinor,
                        UnitMarginMinor = unitMargin,
                        RecommendedQty = clamped.Qty,
                        LimitReason = clamped.Reason,
                        VolumePerUnitL = clamped.VolL,
                        LegGrossProfitMinor = legGross,
                        BuyListingId = ask.ListingId,
                        MarketQuoteCommand = ask.ListingId.HasValue ? $"+market/quote {ask.ListingId.Value}={clamped.Qty}" : string.Empty
                    };
                }
            }
            return best;
        }

        public static List<TriangleTradeLoopRow> BuildTriangleTradeLoopPlan(
            TacSimTradeAndShipState trade,
            ParsedCoopStatement coop = null,
            int maxRows = 4)
        {
            var loops = new List<TriangleTradeLoopRow>();
            if (trade?.BulletinByGood == null || trade.BulletinByGood.Count == 0) return loops;

            string originHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(trade.ActiveVenue) ? trade.ActiveVenue : trade.ShipDockedPort);
            if (string.IsNullOrEmpty(originHub)) originHub = "ceres";
            string originPortName = HereName(trade, PortNameOr(originHub));

            long? creditsMinor = KnownCreditsMinor(trade);
            var hold = HoldRoom(trade);
            int activeSharePermille = (coop != null && coop.HasStatement && coop.CharterStatus == "in_force" && coop.SharePermille > 0)
                ? coop.SharePermille
                : 0;

            var asksByPort = new Dictionary<string, Dictionary<string, PortAskQuoteEntry>>(StringComparer.OrdinalIgnoreCase);
            var bidsByPort = new Dictionary<string, Dictionary<string, PortBidQuoteEntry>>(StringComparer.OrdinalIgnoreCase);
            var portNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { originHub, originPortName } };

            void SetAsk(string portId, string slug, PortAskQuoteEntry entry)
            {
                if (!asksByPort.TryGetValue(portId, out var m))
                {
                    m = new Dictionary<string, PortAskQuoteEntry>(StringComparer.OrdinalIgnoreCase);
                    asksByPort[portId] = m;
                }
                if (!m.TryGetValue(slug, out var prev) || entry.AskMinor < prev.AskMinor ||
                    (entry.AskMinor == prev.AskMinor && entry.ListingId.HasValue && !prev.ListingId.HasValue))
                {
                    m[slug] = entry;
                }
            }
            void SetBid(string portId, string slug, PortBidQuoteEntry entry)
            {
                if (!bidsByPort.TryGetValue(portId, out var m))
                {
                    m = new Dictionary<string, PortBidQuoteEntry>(StringComparer.OrdinalIgnoreCase);
                    bidsByPort[portId] = m;
                }
                if (!m.TryGetValue(slug, out var prev) || entry.BidMinor > prev.BidMinor)
                {
                    m[slug] = entry;
                }
            }

            if (trade.Listings != null)
            {
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var row = trade.Listings[i];
                    if (row == null || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                    string slug = NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName);
                    if (string.IsNullOrEmpty(slug)) continue;
                    string label = !string.IsNullOrEmpty(row.ItemName) ? row.ItemName : slug.Replace('_', ' ');
                    if (!row.IsWantedBid)
                    {
                        SetAsk(originHub, slug, new PortAskQuoteEntry
                        {
                            AskMinor = row.UnitPriceMinor,
                            AskQty = row.Quantity,
                            ListingId = row.ListingId > 0UL ? (ulong?)row.ListingId : null,
                            Label = label
                        });
                    }
                    else if (row.IsFunded)
                    {
                        SetBid(originHub, slug, new PortBidQuoteEntry
                        {
                            BidMinor = row.UnitPriceMinor,
                            BidQty = row.Quantity
                        });
                    }
                }
            }

            foreach (var kv in trade.BulletinByGood)
            {
                string slug = NormalizeGoodSlug(kv.Key);
                if (string.IsNullOrEmpty(slug) || kv.Value == null) continue;
                string label = slug.Replace('_', ' ');
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    var q = kv.Value[i];
                    if (q == null) continue;
                    string pHub = q.IsCurrentPort
                        ? originHub
                        : NormalizeCorridorHubId(!string.IsNullOrEmpty(q.PortId) ? q.PortId : (!string.IsNullOrEmpty(q.Venue) ? q.Venue : q.PortName));
                    if (string.IsNullOrEmpty(pHub)) continue;
                    string pName = !string.IsNullOrEmpty(q.PortName)
                        ? q.PortName
                        : (PortNameOr(pHub));
                    if (!portNames.ContainsKey(pHub)) portNames[pHub] = pName;

                    if (q.BestAskMinor.HasValue && q.BestAskMinor.Value > 0L)
                    {
                        SetAsk(pHub, slug, new PortAskQuoteEntry
                        {
                            AskMinor = q.BestAskMinor.Value,
                            AskQty = q.AskQuantity,
                            ListingId = null,
                            Label = label
                        });
                    }
                    if (q.BestBidMinor.HasValue && q.BestBidMinor.Value > 0L)
                    {
                        SetBid(pHub, slug, new PortBidQuoteEntry
                        {
                            BidMinor = q.BestBidMinor.Value,
                            BidQty = q.BidQuantity
                        });
                    }
                }
            }

            var remoteHubs = new List<string>();
            foreach (var pKey in portNames.Keys)
            {
                if (!string.Equals(pKey, originHub, StringComparison.OrdinalIgnoreCase))
                    remoteHubs.Add(pKey);
            }

            for (int bi = 0; bi < remoteHubs.Count; bi++)
            {
                string portB = remoteHubs[bi];
                string portBName = portNames[portB];
                var leg1 = PickBestTriangleLeg(
                    originHub, originPortName, portB, portBName,
                    trade, asksByPort, bidsByPort, hold.FreeKg, hold.FreeL, creditsMinor);
                if (leg1 == null) continue;

                for (int ci = 0; ci < remoteHubs.Count; ci++)
                {
                    if (ci == bi) continue;
                    string portC = remoteHubs[ci];
                    string portCName = portNames[portC];

                    long? cashAfter1 = creditsMinor + leg1.LegGrossProfitMinor;
                    var leg2 = PickBestTriangleLeg(
                        portB, portBName, portC, portCName,
                        trade, asksByPort, bidsByPort, hold.MaxKg, hold.MaxL, cashAfter1);
                    long? cashAfter2 = cashAfter1 + (leg2 != null ? leg2.LegGrossProfitMinor : 0L);
                    var leg3 = PickBestTriangleLeg(
                        portC, portCName, originHub, originPortName,
                        trade, asksByPort, bidsByPort, hold.MaxKg, hold.MaxL, cashAfter2);

                    int loadedLegs = 1 + (leg2 != null ? 1 : 0) + (leg3 != null ? 1 : 0);
                    if (loadedLegs < 2) continue;

                    long grossProfit = leg1.LegGrossProfitMinor +
                                       (leg2 != null ? leg2.LegGrossProfitMinor : 0L) +
                                       (leg3 != null ? leg3.LegGrossProfitMinor : 0L);
                    long shareDed = (activeSharePermille > 0 && grossProfit > 0L)
                        ? (long)Math.Round(grossProfit * activeSharePermille / 1000.0, MidpointRounding.AwayFromZero)
                        : 0L;

                    var risk1 = ResolveCorridorRisk(originHub, portB);
                    loops.Add(new TriangleTradeLoopRow
                    {
                        Id = $"{originHub}_{portB}_{portC}",
                        OriginPortId = originHub,
                        OriginPortName = originPortName,
                        PortBId = portB,
                        PortBName = portBName,
                        PortCId = portC,
                        PortCName = portCName,
                        RouteLabel = $"{originPortName} -> {portBName} -> {portCName} -> {originPortName}",
                        Leg1 = leg1,
                        Leg2 = leg2,
                        Leg3 = leg3,
                        LoadedLegsCount = loadedLegs,
                        GrossLoopProfitMinor = grossProfit,
                        CoopSharePermille = activeSharePermille,
                        CoopShareDeductionMinor = shareDed,
                        Leg1QuoteCommand = leg1.MarketQuoteCommand,
                        Leg1PlotCommand = PlanTo(trade, portB),
                        Leg1CorridorRulesCommand = !string.IsNullOrEmpty(risk1.CorridorId) ? $"@corridor/rules {risk1.CorridorId}" : string.Empty
                    });
                }
            }

            loops.Sort((a, b) => b.GrossLoopProfitMinor.CompareTo(a.GrossLoopProfitMinor));
            int lim = Math.Max(1, maxRows);
            if (loops.Count > lim) loops.RemoveRange(lim, loops.Count - lim);
            return loops;
        }

        /// <summary>A venue's name for the player, or the word itself when the lane has no such venue.</summary>
        public static string VenueLabel(string venueId) =>
            TacSimTradeAndShipState.VenueNamed(venueId, out string label).Length > 0 ? label : venueId;

        public static HistoryPriceSignalPlan BuildHistoryPriceSignalAdvisor(
            ParsedPriceHistorySummary history,
            TacSimTradeAndShipState trade)
        {
            var plan = new HistoryPriceSignalPlan();
            var seenScan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddScan(string slug, string label)
            {
                if (string.IsNullOrEmpty(slug) || !seenScan.Add(slug) || slug == "propellant" || slug == "provisions") return;
                plan.QuickScanGoods.Add(new HistoryQuickScanGood
                {
                    GoodId = slug,
                    Label = !string.IsNullOrEmpty(label) ? label : slug.Replace('_', ' '),
                    HistoryCommand = $"+market/history tacsim:{slug}"
                });
            }
            if (trade?.Listings != null)
            {
                for (int i = 0; i < trade.Listings.Count && plan.QuickScanGoods.Count < 4; i++)
                {
                    var row = trade.Listings[i];
                    if (row == null || row.IsWantedBid || row.Quantity <= 0) continue;
                    string sl = NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName);
                    AddScan(sl, row.ItemName);
                }
            }
            string[] fallbackGoods = { "metals", "volatiles", "structural_alloys", "industrial_parts" };
            for (int i = 0; i < fallbackGoods.Length && plan.QuickScanGoods.Count < 4; i++)
                AddScan(fallbackGoods[i], fallbackGoods[i].Replace('_', ' '));

            if (history == null || string.IsNullOrWhiteSpace(history.GoodLabel) || history.RowsNewestFirst.Count < 2)
            {
                plan.HasHistory = false;
                plan.GoodLabel = "No History Loaded";
                plan.SampledWeeks = history != null ? history.RowsNewestFirst.Count : 0;
                plan.Verdict = "no_history";
                plan.VerdictLabel = "Load History";
                plan.AdvisoryNote = "Pick a commodity below to compare live local prices against its 24-week house average.";
                plan.RefreshHistoryCommand = plan.QuickScanGoods.Count > 0 ? plan.QuickScanGoods[0].HistoryCommand : "+market/history tacsim:metals";
                return plan;
            }

            string goodLabel = history.GoodLabel.Trim();
            string goodId = history.GoodId;
            string at = history.VenueId != null && !string.Equals(history.VenueId, (trade?.ActiveVenue ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
                ? history.VenueId
                : null;
            if (goodId == null || at != null)
            {
                string where = at == null ? null : VenueLabel(at);
                plan.HasHistory = true;
                plan.GoodId = goodId;
                plan.GoodLabel = where != null ? $"{goodLabel} at {where}" : goodLabel;
                plan.SampledWeeks = history.RowsNewestFirst.Count;
                plan.Verdict = "other_port";
                plan.VerdictLabel = "Not Compared";
                plan.AdvisoryNote = where != null
                    ? $"This is the history of {where}. The prices here are another port's, so they are not compared with it."
                    : "No good on this board is known by that name, so nothing is compared.";
                if (goodId != null)
                {
                    plan.DepthCommand = FormatMarketDepthCommand(goodId, at);
                    plan.RefreshHistoryCommand = FormatMarketHistoryCommand(goodId);
                }
                return plan;
            }
            var stowed = CollectStowedQuantities(trade);
            stowed.TryGetValue(goodId, out int stowedQty);

            long? liveAskMinor = null;
            ulong? liveAskListingId = null;
            int liveAskQty = 0;
            long? liveBidMinor = null;
            MarketListingRow liveBid = null;
            if (trade?.Listings != null)
            {
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var row = trade.Listings[i];
                    if (row == null || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                    if (NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName) != goodId) continue;
                    if (!row.IsWantedBid)
                    {
                        if (!liveAskMinor.HasValue || row.UnitPriceMinor < liveAskMinor.Value)
                        {
                            liveAskMinor = row.UnitPriceMinor;
                            liveAskListingId = row.ListingId > 0UL ? (ulong?)row.ListingId : null;
                            liveAskQty = row.Quantity;
                        }
                    }
                    else if (row.IsFunded)
                    {
                        if (!liveBidMinor.HasValue || row.UnitPriceMinor > liveBidMinor.Value)
                        {
                            liveBidMinor = row.UnitPriceMinor;
                            liveBid = row;
                        }
                    }
                }
            }

            long? askAvgMinor = (history.AskAverageMajor.HasValue && history.AskAverageMajor.Value > 0.0)
                ? (long?)Math.Round(history.AskAverageMajor.Value * 100.0, MidpointRounding.AwayFromZero)
                : null;
            long? bidAvgMinor = (history.BidAverageMajor.HasValue && history.BidAverageMajor.Value > 0.0)
                ? (long?)Math.Round(history.BidAverageMajor.Value * 100.0, MidpointRounding.AwayFromZero)
                : null;

            long? refAskMinor = liveAskMinor ?? (history.RowsNewestFirst[0].AskMajor.HasValue
                ? (long?)Math.Round(history.RowsNewestFirst[0].AskMajor.Value * 100.0, MidpointRounding.AwayFromZero)
                : null);
            long? refBidMinor = liveBidMinor ?? (history.RowsNewestFirst[0].BidMajor.HasValue
                ? (long?)Math.Round(history.RowsNewestFirst[0].BidMajor.Value * 100.0, MidpointRounding.AwayFromZero)
                : null);

            int? askVsAvgPct = (refAskMinor.HasValue && askAvgMinor.HasValue && askAvgMinor.Value > 0L)
                ? (int?)Math.Round((refAskMinor.Value - askAvgMinor.Value) * 100.0 / askAvgMinor.Value, MidpointRounding.AwayFromZero)
                : null;
            int? bidVsAvgPct = (refBidMinor.HasValue && bidAvgMinor.HasValue && bidAvgMinor.Value > 0L)
                ? (int?)Math.Round((refBidMinor.Value - bidAvgMinor.Value) * 100.0 / bidAvgMinor.Value, MidpointRounding.AwayFromZero)
                : null;

            double minAsk = double.MaxValue;
            double maxAsk = double.MinValue;
            int askCount = 0;
            for (int i = 0; i < history.RowsNewestFirst.Count; i++)
            {
                var am = history.RowsNewestFirst[i].AskMajor;
                if (am.HasValue)
                {
                    if (am.Value < minAsk) minAsk = am.Value;
                    if (am.Value > maxAsk) maxAsk = am.Value;
                    askCount++;
                }
            }
            int? bandPct = null;
            if (askCount >= 2 && refAskMinor.HasValue)
            {
                double minM = minAsk * 100.0;
                double maxM = maxAsk * 100.0;
                bandPct = maxM > minM
                    ? Math.Max(0, Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt((refAskMinor.Value - minM) * 100.0 / (maxM - minM))))
                    : 50;
            }

            int freeMassT = Math.Max(1, (int)(HoldRoom(trade).FreeKg / 1000L));
            int recBuyQty = liveAskListingId.HasValue
                ? Math.Min(10, Math.Min(liveAskQty, Math.Min(freeMassT, AffordableUnits(KnownCreditsMinor(trade), liveAskMinor.Value))))
                : 0;
            var sale = PlanLocalSale(trade, goodId, liveBid);

            bool isBuyDip = askVsAvgPct.HasValue && askVsAvgPct.Value <= -10;
            bool isSellPeak = bidVsAvgPct.HasValue && bidVsAvgPct.Value >= 10;

            string verdict = "fair_band";
            string verdictLabel = "Fair Band";
            string note = $"{goodLabel} is trading within +/-10% of its {history.RowsNewestFirst.Count}w house average.";
            if (isSellPeak && (stowedQty > 0 || !isBuyDip || Math.Abs(bidVsAvgPct.Value) > Math.Abs(askVsAvgPct.Value)))
            {
                verdict = "sell_peak";
                verdictLabel = $"Sell Peak (+{bidVsAvgPct.Value}%)";
                note = sale.SellQty > 0
                    ? $"Live bid sits +{bidVsAvgPct.Value}% above {history.RowsNewestFirst.Count}w avg — strong window to offload {sale.SellQty} unit(s) from the hold."
                    : sale.LockerSellQty > 0
                    ? $"Live bid sits +{bidVsAvgPct.Value}% above {history.RowsNewestFirst.Count}w avg — sell {sale.LockerSellQty} unit(s) from the locker."
                    : sale.LoadCommand.Length > 0
                    ? $"Live bid sits +{bidVsAvgPct.Value}% above {history.RowsNewestFirst.Count}w avg — load {sale.LoadQty} unit(s) from the locker into the hold, then sell them."
                    : $"Live bid sits +{bidVsAvgPct.Value}% above {history.RowsNewestFirst.Count}w avg — bring stock here to lock in elevated bids.";
            }
            else if (isBuyDip)
            {
                verdict = "buy_dip";
                verdictLabel = $"Buy Dip ({askVsAvgPct.Value}%)";
                note = recBuyQty > 0
                    ? $"Live ask sits {askVsAvgPct.Value}% below {history.RowsNewestFirst.Count}w avg — accumulate up to {recBuyQty} unit(s) for mean reversion."
                    : $"Ask sits {askVsAvgPct.Value}% below {history.RowsNewestFirst.Count}w avg — check local depth to accumulate cheaply.";
            }

            plan.HasHistory = true;
            plan.GoodId = goodId;
            plan.GoodLabel = goodLabel;
            plan.SampledWeeks = history.RowsNewestFirst.Count;
            plan.AskAvgMinor = askAvgMinor;
            plan.BidAvgMinor = bidAvgMinor;
            plan.LiveAskMinor = liveAskMinor;
            plan.LiveBidMinor = liveBidMinor;
            plan.LiveAskVsAvgPct = askVsAvgPct;
            plan.LiveBidVsAvgPct = bidVsAvgPct;
            plan.AskBandPositionPct = bandPct;
            plan.StowedQty = stowedQty;
            plan.Verdict = verdict;
            plan.VerdictLabel = verdictLabel;
            plan.AdvisoryNote = note;
            plan.RecommendedBuyQty = recBuyQty;
            plan.BuyDipQuoteCommand = (liveAskListingId.HasValue && recBuyQty > 0) ? $"+market/quote {liveAskListingId.Value}={recBuyQty}" : string.Empty;
            plan.RecommendedSellQty = sale.SellQty;
            plan.SellPeakCommand = sale.SellCommand;
            plan.LockerSellQty = sale.LockerSellQty;
            plan.SellLockerCommand = sale.SellLockerCommand;
            plan.LoadLockerQty = sale.LoadQty;
            plan.LoadLockerCommand = sale.LoadCommand;
            plan.DepthCommand = $"+market/depth tacsim:{goodId}";
            plan.RefreshHistoryCommand = $"+market/history tacsim:{goodId}";
            return plan;
        }

        // ── Wave PB: Crew Payroll & Passage Burn Economics + Governed Core Shop Upgrade & End-User Planner ──

        /// <summary>What the crew and the passengers cost and bring. Null while what they cost was not read.</summary>
        internal static CrewPayrollBurnPlan BuildCrewPayrollBurnAdvisor(TacSimRosterFacts roster, TacSimTradeAndShipState trade)
        {
            if (roster == null) return null;
            var plan = new CrewPayrollBurnPlan();
            long creditsMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;
            long dailyCrewWage = roster.DailyWageMinor;
            int crewCount = roster.CrewCount;
            int activePax = roster.Passengers.Count;
            var waiting = roster.Passengers.FindAll(passenger => passenger.Invite != null);
            long pendingFares = roster.Passengers.Sum(passenger => passenger.FareMinor ?? 0L);

            int totalSouls = 1 + crewCount + activePax;
            long dailyProvCost = CostOfNeed(trade, "provisions", totalSouls);
            long dailyBurn = dailyCrewWage + dailyProvCost;

            int haveProvDays = trade != null ? Math.Max(0, trade.StoresCrewDays) : 0;
            int provRunway = haveProvDays / Math.Max(1, totalSouls);
            int missingProvDays = Math.Max(0, 14 * totalSouls - haveProvDays);

            string topUpCmd = string.Empty;
            if (missingProvDays > 0 && trade?.Listings != null)
            {
                ulong? bestProvId = null;
                long bestProvPrice = long.MaxValue;
                int bestProvQty = 0;
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var row = trade.Listings[i];
                    if (row == null || row.IsWantedBid || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                    if (NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName) != "provisions") continue;
                    if (row.UnitPriceMinor < bestProvPrice)
                    {
                        bestProvPrice = row.UnitPriceMinor;
                        bestProvId = row.ListingId > 0UL ? (ulong?)row.ListingId : null;
                        bestProvQty = row.Quantity;
                    }
                }
                if (bestProvId.HasValue && bestProvQty > 0)
                {
                    int q = Math.Min(missingProvDays, bestProvQty);
                    if (q > 0) topUpCmd = $"+market/quote {bestProvId.Value}={q}";
                }
            }

            int? cashRunway = dailyBurn > 0L ? (int?)Math.Min(int.MaxValue, creditsMinor / dailyBurn) : null;

            string status = "solo";
            string statusLabel = "Solo Ops";
            string note = $"Solo command burning {FormatMinorCreditsCompact(dailyProvCost)}/d in provisions ({provRunway}d galley runway).";

            if (crewCount > 0 || activePax > 0)
            {
                status = "active";
                statusLabel = "Roster Active";
                note = $"{totalSouls} aboard burning {FormatMinorCreditsCompact(dailyBurn)}/d total ({cashRunway ?? 0}d cash runway).";
            }

            plan.CrewCount = crewCount;
            plan.ActivePassengerCount = activePax;
            plan.ReadyToBoardPassengerCount = waiting.Count;
            plan.TotalSoulsAboard = totalSouls;
            plan.DailyCrewWageMinor = dailyCrewWage;
            plan.DailyProvisionsCostMinor = dailyProvCost;
            plan.DailyOperatingBurnMinor = dailyBurn;
            plan.PendingPassengerFareMinor = pendingFares;
            plan.HaveProvisionsDays = haveProvDays;
            plan.ProvisionsRunwayDays = provRunway;
            plan.CashRunwayDays = cashRunway;
            plan.Status = status;
            plan.StatusLabel = statusLabel;
            plan.AdvisoryNote = note;
            plan.InviteNextPassenger = waiting.Count > 0 ? waiting[0].Invite : null;
            plan.TopUpProvisionsCommand = topUpCmd;
            plan.MissingProvisionsDays = missingProvDays;
            return plan;
        }

        private static readonly (string CoreClass, string Title, string RoleSummary, bool RequiresEndUser)[] CoreCatalogueTiers =
        {
            ("I", "Class I · Doctrine Core", "Certified utility & hauler governor core", false),
            ("II", "Class II · Line Core", "Upgraded line-rated tactical & convoy core", false),
            ("III", "Class III · Command Core", "Command-grade governed core (requires end-user registration)", true)
        };

        // ── Wave PC: Ground Mining Prospector Hopper Cycle Planner & Fleet Custody / Bay Readiness Advisor ──

        public static readonly int ProspectorHopperMaxKg = Ref.Hull("tv_prospector", "hopper_kg");
        public static readonly int ProspectorHopperMaxL = Ref.Hull("tv_prospector", "hopper_l");

        /// <summary>A full hopper of one ore, by its mass or its volume.</summary>
        private static int RigHopperTonnes(string ore) => Math.Min(ProspectorHopperMaxKg / 1000, ProspectorHopperMaxL / Ref.GoodVolumeL(ore));

        public static MiningRigCyclePlannerPlan BuildMiningRigCyclePlanner(
            TacSimTradeAndShipState trade,
            ParsedAutonomyAndCaptivesDesk autonomyDesk = null)
        {
            var hold = HoldRoom(trade);
            int freeMassT = Math.Max(1, (int)(hold.FreeKg / 1000L));
            long freeVolL = Math.Max(1000L, hold.FreeL);

            var plan = new MiningRigCyclePlannerPlan
            {
                CarrierFreeMassTonnes = freeMassT,
                CarrierFreeVolumeL = freeVolL
            };

            for (int i = 0; i < ShippedMiningOres.Length; i++)
            {
                var spec = ShippedMiningOres[i];
                int byMass = ProspectorHopperMaxKg / 1000;
                int byVol = ProspectorHopperMaxL / Math.Max(1, spec.VolumeLPerTonne);
                int hopperT = Math.Max(1, Math.Min(byMass, byVol));
                string constraint = byVol < byMass ? "volume" : "mass";
                string constraintLbl = constraint == "volume" ? $"Volume {Tonnes(ProspectorHopperMaxL)}m3" : $"Mass {byMass}t";

                int carrierByVol = (int)Math.Min(int.MaxValue, freeVolL / Math.Max(1, spec.VolumeLPerTonne));
                int carrierCapT = Math.Max(1, Math.Min(freeMassT, carrierByVol));
                int trips = Math.Max(1, (carrierCapT + hopperT - 1) / hopperT);

                bool hasLive = TryBestSaleForGood(trade, spec.OreGood, carrierCapT, out long fillSale, out long liveBidUnit, out _);
                long bidUnit = hasLive ? liveBidUnit : spec.ReferenceMinor;
                long tripRev = hasLive ? BestSaleValueMinor(trade, spec.OreGood, hopperT) : hopperT * bidUnit;
                long fillRev = hasLive ? fillSale : carrierCapT * bidUnit;

                plan.Ores.Add(new MiningRigOreCycleRow
                {
                    OreGood = spec.OreGood,
                    Label = spec.Label,
                    VolumeLPerTonne = spec.VolumeLPerTonne,
                    RigHopperTonnes = hopperT,
                    HopperConstraint = constraint,
                    HopperConstraintLabel = constraintLbl,
                    LiveBidUnitMinor = bidUnit,
                    IsLiveQuote = hasLive,
                    RigTripRevenueMinor = tripRev,
                    CarrierCapacityTonnes = carrierCapT,
                    TripsToFillCarrier = trips,
                    CarrierFillRevenueMinor = fillRev
                });
            }

            plan.Ores.Sort((a, b) =>
            {
                int rCmp = b.RigTripRevenueMinor.CompareTo(a.RigTripRevenueMinor);
                return rCmp != 0 ? rCmp : b.CarrierFillRevenueMinor.CompareTo(a.CarrierFillRevenueMinor);
            });

            if (autonomyDesk != null)
            {
                plan.TrackedRigCount = autonomyDesk.RigPostures.Count;
                for (int i = 0; i < autonomyDesk.RigPostures.Count; i++)
                    if (autonomyDesk.RigPostures[i].Delivery == "jammed") plan.JammedRigCount++;
                for (int i = 0; i < autonomyDesk.RigLoans.Count; i++)
                    if (autonomyDesk.RigLoans[i].Allowed) plan.ActiveRigLoanCount++;
                if (autonomyDesk.PendingLoanOffer != null)
                    plan.PendingLoanOfferCommand = autonomyDesk.PendingLoanOffer.AcceptCommand;
            }

            if (plan.Ores.Count > 0)
            {
                plan.BestOreGood = plan.Ores[0].OreGood;
                plan.BestOreLabel = plan.Ores[0].Label;
                plan.BestRigTripRevenueMinor = plan.Ores[0].RigTripRevenueMinor;
            }
            return plan;
        }

        // ── Wave PD: Personal Order Book Competitiveness Auditor & Field Repair Bale Logistics Planner ──

        public static PersonalOrderBookAdvisorPlan BuildPersonalOrderBookAdvisor(
            ParsedPersonalMarketDesk personalDesk,
            TacSimTradeAndShipState trade)
        {
            var plan = new PersonalOrderBookAdvisorPlan
            {
                OpenQuoteCount = personalDesk != null ? personalDesk.Quotes.FindAll(order => order.IsOpen).Count : 0,
                SlotSummary = personalDesk != null ? personalDesk.SlotSummary : string.Empty
            };

            if (personalDesk != null && personalDesk.Listings != null)
            {
                for (int i = 0; i < personalDesk.Listings.Count; i++)
                {
                    var item = personalDesk.Listings[i];
                    if (item == null || !item.IsOpen) continue;
                    int qty = (int)(item.Quantity ?? 1L);
                    long unitMinor = item.UnitPriceMinor ?? 0L;
                    long exposure = qty * unitMinor;
                    // Empty for a titled object, which is sold by its own name and has no good's book.
                    string goodId = item.GoodCode;
                    // The server lists what is on sale at every port, and only the board here is read (53a B-083).
                    string at = TacSimTradeAndShipState.ResolveCanonicalVenuePortId(item.Venue);
                    bool onBoardHere = at.Length > 0 && at == TacSimTradeAndShipState.ResolveCanonicalVenuePortId(trade?.ActiveVenue);
                    if (!onBoardHere) plan.NotComparedCount++;

                    if (!item.IsBid) plan.TotalAskInventoryMinor += exposure;
                    else plan.TotalEscrowedBidMinor += exposure;

                    long? bestComp = null;
                    if (onBoardHere && trade?.Listings != null)
                    {
                        for (int ti = 0; ti < trade.Listings.Count; ti++)
                        {
                            var row = trade.Listings[ti];
                            if (row == null || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                            if (row.ListingId.ToString(CultureInfo.InvariantCulture) == item.ListingId) continue;
                            if (NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName) != goodId) continue;
                            if (!item.IsBid && !row.IsWantedBid)
                            {
                                if (!bestComp.HasValue || row.UnitPriceMinor < bestComp.Value)
                                    bestComp = row.UnitPriceMinor;
                            }
                            else if (item.IsBid && row.IsWantedBid && row.IsFunded)
                            {
                                if (!bestComp.HasValue || row.UnitPriceMinor > bestComp.Value)
                                    bestComp = row.UnitPriceMinor;
                            }
                        }
                    }

                    string status = onBoardHere ? "competitive" : "not_compared";
                    string statusLabel = onBoardHere ? "Top of Book" : "Not Compared";
                    long gap = 0L;
                    long? suggested = null;

                    if (!item.IsBid && bestComp.HasValue && unitMinor > bestComp.Value)
                    {
                        status = "undercut";
                        statusLabel = "Undercut";
                        gap = unitMinor - bestComp.Value;
                        suggested = Math.Max(100L, bestComp.Value - 100L);
                        plan.UndercutCount++;
                    }
                    else if (item.IsBid && bestComp.HasValue && unitMinor < bestComp.Value)
                    {
                        status = "outbid";
                        statusLabel = "Outbid";
                        gap = bestComp.Value - unitMinor;
                        suggested = bestComp.Value + 100L;
                        plan.UndercutCount++;
                    }

                    plan.Rows.Add(new PersonalListingAuditRow
                    {
                        ListingId = item.ListingId,
                        Side = item.IsBid ? "bid" : "ask",
                        GoodId = goodId,
                        ItemName = item.ItemName,
                        Quantity = qty,
                        UnitPriceMinor = unitMinor,
                        TotalExposureMinor = exposure,
                        BestCompetitorMinor = bestComp,
                        GapMinor = gap,
                        SuggestedPriceMinor = suggested,
                        Status = status,
                        StatusLabel = statusLabel,
                        WithdrawCommand = !string.IsNullOrEmpty(item.WithdrawCommand) ? item.WithdrawCommand : $"+market/withdraw {item.ListingId}",
                        DepthCommand = !string.IsNullOrEmpty(goodId) ? FormatMarketDepthCommand(goodId, onBoardHere ? null : at) : $"+market/show {item.ListingId}"
                    });
                }
            }

            plan.Rows.Sort((a, b) =>
            {
                int aBad = a.SuggestedPriceMinor.HasValue ? 1 : 0;
                int bBad = b.SuggestedPriceMinor.HasValue ? 1 : 0;
                if (aBad != bBad) return bBad.CompareTo(aBad);
                return b.TotalExposureMinor.CompareTo(a.TotalExposureMinor);
            });
            plan.ListingCount = plan.Rows.Count;
            return plan;
        }

        public static FieldRepairBalePlan BuildFieldRepairBalePlanner(
            TacSimBayFacts bay,
            TacSimTradeAndShipState trade)
        {
            var bale = bay?.Row["bale"] ?? JsonNode.Null;
            var sale = bay?.Row["bale_return"] ?? JsonNode.Null;
            bool baleKnown = bay != null && bay.Row.ContainsKey("bale");
            bool hasBale = bale.IsObject;
            bool sells = sale.Bool("can_return");
            string baleText = $"{TacSimBayDesk.Said(bale, "alloys_kg")} kg of alloys and {TacSimBayDesk.Said(bale, "fittings_kg")} kg of fittings" +
                (sells ? $", for which the workshop pays {TacSimBayDesk.Said(sale, "credit_text")}" : string.Empty);

            var stowed = CollectStowedQuantities(trade);
            stowed.TryGetValue("structural_alloys", out int stowedAlloys);
            stowed.TryGetValue("industrial_parts", out int stowedParts);

            int missAlloys = Math.Max(0, 2 - stowedAlloys - bale.Int("alloys_kg") / 1000);
            int missParts = Math.Max(0, 1 - stowedParts - bale.Int("fittings_kg") / 1000);

            string FindAskQuote(string slug, int qty)
            {
                if (!baleKnown || qty <= 0 || trade?.Listings == null) return string.Empty;
                ulong? bestId = null;
                long bestPrice = long.MaxValue;
                int bestAvail = 0;
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var row = trade.Listings[i];
                    if (row == null || row.IsWantedBid || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                    if (NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName) != slug) continue;
                    if (row.UnitPriceMinor < bestPrice)
                    {
                        bestPrice = row.UnitPriceMinor;
                        bestId = row.ListingId > 0UL ? (ulong?)row.ListingId : null;
                        bestAvail = row.Quantity;
                    }
                }
                if (!bestId.HasValue || bestAvail <= 0) return string.Empty;
                return $"+market/quote {bestId.Value}={Math.Min(qty, bestAvail)}";
            }

            string status = "ready";
            string statusLabel = "Spares Ready";
            string note = $"Hold carries {stowedAlloys}t alloys + {stowedParts}t parts for field patching.";
            if (sells && bay.NeedsRepair == false)
            {
                status = "return_bale";
                statusLabel = "Return Unused Bale";
                note = $"She needs no more work, and her bale has {baleText}.";
            }
            else if (bay?.NeedsRepair == true && bay.Row.Bool("can_berth"))
            {
                status = "take_berth";
                statusLabel = "Berth Required";
                note = "She needs repair, and the workshop here can take her out of her carrier's bay.";
            }
            else if (!baleKnown)
            {
                status = "unknown";
                statusLabel = "Bale Unknown";
                note = "What is in her bale is unknown, and so is what the hold is short of.";
            }
            else if (!hasBale && (missAlloys > 0 || missParts > 0))
            {
                status = "stock_bale";
                statusLabel = "Stock Field Spares";
                note = $"Recommended 2t alloys / 1t parts field kit short by {missAlloys}t alloys and {missParts}t parts.";
            }

            return new FieldRepairBalePlan
            {
                HasBale = hasBale,
                BaleText = baleText,
                StowedAlloysTonnes = stowedAlloys,
                StowedPartsTonnes = stowedParts,
                MissingAlloysTonnes = missAlloys,
                MissingPartsTonnes = missParts,
                Status = status,
                StatusLabel = statusLabel,
                AdvisoryNote = note,
                QuoteAlloysCommand = FindAskQuote("structural_alloys", missAlloys),
                QuotePartsCommand = FindAskQuote("industrial_parts", missParts)
            };
        }

        // ── Wave PE: Mind License & AI Fleet Operating Economics + Active Contract & Escort Risk Advisor ──

        // ── Wave PF: Treasury Liquidity & Governance Action Advisor + Wreck Salvage Recovery Logistics Planner ──

        public static TreasuryLiquidityAdvisorPlan BuildTreasuryLiquidityAdvisor(
            ParsedTreasuryGovernanceDesk treasuryDesk)
        {
            var plan = new TreasuryLiquidityAdvisorPlan();
            if (treasuryDesk == null)
            {
                plan.AdvisoryNote = "Refresh accounts, approvals, and obligations to monitor treasury liquidity.";
                return plan;
            }

            long totalBal = 0L;
            for (int i = 0; i < treasuryDesk.Accounts.Count; i++)
                totalBal += CreditsTextMinor(treasuryDesk.Accounts[i].BalanceText);

            int activeHolds = 0;
            long totalHeld = 0L;
            for (int i = 0; i < treasuryDesk.Holds.Count; i++)
            {
                var h = treasuryDesk.Holds[i];
                if (!h.IsActive) continue;
                activeHolds++;
                totalHeld += CreditsTextMinor(h.AmountText);
            }
            long freeCap = Math.Max(0L, totalBal - totalHeld);

            ParsedTreasuryApprovalRow firstApproval = null;
            int actionableApprovals = 0;
            for (int i = 0; i < treasuryDesk.Approvals.Count; i++)
            {
                if (treasuryDesk.Approvals[i].CanDecide)
                {
                    actionableApprovals++;
                    if (firstApproval == null) firstApproval = treasuryDesk.Approvals[i];
                }
            }

            ParsedTreasuryObligationRow firstDelinq = null;
            int delinqCount = 0;
            for (int i = 0; i < treasuryDesk.Obligations.Count; i++)
            {
                if (treasuryDesk.Obligations[i].IsDelinquent)
                {
                    delinqCount++;
                    if (firstDelinq == null) firstDelinq = treasuryDesk.Obligations[i];
                }
            }

            ParsedTreasuryContractRow firstContract = null;
            int openContracts = 0;
            for (int i = 0; i < treasuryDesk.Contracts.Count; i++)
            {
                if (!treasuryDesk.Contracts[i].IsNotice)
                {
                    openContracts++;
                    if (firstContract == null) firstContract = treasuryDesk.Contracts[i];
                }
            }

            int accCount = treasuryDesk.Accounts.Count;
            string status = accCount > 0 ? "liquid" : "empty";
            string statusLabel = accCount > 0 ? "Treasury Liquid" : "Load Treasury";
            string note = accCount > 0
                ? $"{accCount} account(s) holding {FormatMinorCreditsCompact(totalBal)} ({FormatMinorCreditsCompact(freeCap)} unencumbered)."
                : "Refresh accounts, approvals, and obligations to monitor treasury liquidity.";
            string prioLabel = string.Empty;
            string prioCmd = string.Empty;
            bool prioConfirm = false;

            if (firstDelinq != null && !string.IsNullOrEmpty(firstDelinq.ReinstateCommand))
            {
                status = "delinquent_obligation";
                statusLabel = $"Delinquent Oblig. ({delinqCount})";
                note = $"Obligation #{firstDelinq.Id} ({firstDelinq.AmountText}) is delinquent — reinstate before creditor seizure.";
                prioLabel = $"Reinstate #{firstDelinq.Id}";
                prioCmd = firstDelinq.ReinstateCommand;
                prioConfirm = true;
            }
            else if (firstApproval != null && !string.IsNullOrEmpty(firstApproval.ApproveCommand))
            {
                status = "approval_waiting";
                statusLabel = $"Approvals Needed ({actionableApprovals})";
                note = $"Request #{firstApproval.Id} from {firstApproval.Requester} awaits your co-signature ({firstApproval.ApprovalCount} approval(s) so far).";
                prioLabel = $"Approve #{firstApproval.Id}";
                prioCmd = firstApproval.ApproveCommand;
                prioConfirm = true;
            }
            else if (firstContract != null)
            {
                status = "contract_action";
                statusLabel = $"Contracts ({openContracts})";
                note = $"Contract #{firstContract.Id} \"{firstContract.Name}\" is {firstContract.State} — inspect or accept terms.";
                if (!string.IsNullOrEmpty(firstContract.AcceptCommand))
                {
                    prioLabel = $"Accept #{firstContract.Id}";
                    prioCmd = firstContract.AcceptCommand;
                    prioConfirm = true;
                }
                else if (!string.IsNullOrEmpty(firstContract.ShowCommand))
                {
                    prioLabel = $"Inspect #{firstContract.Id}";
                    prioCmd = firstContract.ShowCommand;
                    prioConfirm = false;
                }
            }

            plan.AccountCount = accCount;
            plan.TotalTreasuryBalanceMinor = totalBal;
            plan.ActiveHoldCount = activeHolds;
            plan.TotalHeldCapitalMinor = totalHeld;
            plan.FreeLiquidCapitalMinor = freeCap;
            plan.ActionableApprovalCount = actionableApprovals;
            plan.DelinquentObligationCount = delinqCount;
            plan.OpenContractCount = openContracts;
            plan.Status = status;
            plan.StatusLabel = statusLabel;
            plan.AdvisoryNote = note;
            plan.PriorityActionLabel = prioLabel;
            plan.PriorityActionCommand = prioCmd;
            plan.PriorityRequiresConfirm = prioConfirm;
            return plan;
        }

        public static WreckRecoveryLogisticsPlan BuildWreckRecoveryLogisticsAdvisor(
            ParsedWreckAndLedgerDesk wreckDesk,
            ParsedFleetCustodyDesk custodyDesk = null,
            TacSimTradeAndShipState trade = null)
        {
            var plan = new WreckRecoveryLogisticsPlan();
            if (wreckDesk != null)
            {
                for (int i = 0; i < wreckDesk.WreckSites.Count; i++)
                {
                    var ws = wreckDesk.WreckSites[i];
                    plan.Sites.Add(new WreckRecoverySiteSummary
                    {
                        WreckId = ws.WreckId,
                        SiteId = ws.SiteId,
                        EndpointId = ws.EndpointId,
                        ListLotsCommand = ws.ListLotsCommand
                    });
                }
                plan.ActivePoolCount = wreckDesk.PoolRows.Count;
                plan.HeldReservationCount = wreckDesk.Reservations.Count;
                plan.QuarantineReason = wreckDesk.QuarantineReason ?? string.Empty;
                plan.Quarantined = !string.IsNullOrEmpty(plan.QuarantineReason);
            }

            string destEp = string.Empty;
            if (trade != null && trade.PortLockerOpen && trade.PortLockerVaultId > 0UL)
            {
                destEp = trade.PortLockerVaultId.ToString(CultureInfo.InvariantCulture);
            }
            else if (custodyDesk != null && custodyDesk.Vaults.Count > 0)
            {
                ParsedFleetVaultRow chosen = null;
                for (int i = 0; i < custodyDesk.Vaults.Count; i++)
                {
                    if (custodyDesk.Vaults[i].IsActive) { chosen = custodyDesk.Vaults[i]; break; }
                }
                if (chosen == null) chosen = custodyDesk.Vaults[0];
                if (chosen != null) destEp = chosen.Id;
            }

            plan.WreckSiteCount = plan.Sites.Count;
            plan.RecommendedDestEndpointId = destEp;
            plan.InspectDestPoolCommand = !string.IsNullOrEmpty(destEp) ? $"@inv/show {destEp}" : string.Empty;
            plan.TopWreckListLotsCommand = plan.Sites.Count > 0 ? plan.Sites[0].ListLotsCommand : string.Empty;

            if (plan.Quarantined)
            {
                plan.Status = "quarantined";
                plan.StatusLabel = "Endpoint Quarantined";
                plan.AdvisoryNote = $"Inventory endpoint is quarantined ({plan.QuarantineReason}) — resolve hold before moving pooled lots.";
            }
            else if (plan.WreckSiteCount > 0)
            {
                plan.Status = "wrecks_available";
                plan.StatusLabel = $"{plan.WreckSiteCount} Wreck Site(s)";
                plan.AdvisoryNote = !string.IsNullOrEmpty(destEp)
                    ? $"{plan.WreckSiteCount} wreck endpoint(s) accessible — inspect lots and recover into vault #{destEp}."
                    : $"{plan.WreckSiteCount} wreck endpoint(s) accessible — list vaults to choose a recovery destination endpoint.";
            }
            else if (plan.ActivePoolCount > 0 || plan.HeldReservationCount > 0)
            {
                plan.Status = "pools_active";
                plan.StatusLabel = $"{plan.ActivePoolCount} Pool(s) · {plan.HeldReservationCount} Res";
                plan.AdvisoryNote = $"Endpoint ledger tracks {plan.ActivePoolCount} commodity pool(s) and {plan.HeldReservationCount} reservation(s).";
            }
            else
            {
                plan.Status = "idle";
                plan.StatusLabel = "No Wrecks Tracked";
                plan.AdvisoryNote = "Run @salvage/status to scan nearby wreck endpoints or check vaults for destination stowage.";
            }
            return plan;
        }

        // ── Wave PG: Dray <-> Prospector Variant Refit Economics & Carrier Journey Departure Readiness Advisor ──

        public static HullVariantRefitAdvisorPlan BuildHullVariantRefitAdvisor(
            CoopDrydockReadiness drydock,
            MiningYieldAdvisorPlan miningYield = null)
        {
            string curVar = drydock != null ? drydock.CurrentVariant : "unknown";
            var checks = drydock?.Checks;
            var failed = new List<string>();
            int totalChecks = checks != null ? checks.Count : 0;
            if (checks != null)
            {
                for (int i = 0; i < checks.Count; i++)
                    if (!checks[i].Ok) failed.Add($"{checks[i].Label}: {checks[i].Detail}");
            }
            int passed = totalChecks - failed.Count;
            bool allGreen = drydock != null && drydock.AllChecksGreen;

            long bestMining = miningYield != null ? Math.Max(0L, miningYield.BestFullHoldRevenueMinor) : 0L;
            // The refit is permanent, and freight has no price here (`PassageNotKnown`), so the card recommends nothing.
            string recLabel = curVar == "other" ? "Non-Dray Hull" : "Not Compared";

            bool canProsp = drydock != null && drydock.CanRefitProspector;
            bool canStd = drydock != null && drydock.CanRefitStandard;
            string note = failed.Count > 0
                ? $"Drydock blocked ({failed.Count} gate(s)): {failed[0]}."
                : $"All {totalChecks} drydock gates green — ready for permanent Dray / Dray-P re-dressing.";
            if (curVar == "other")
                note = "Co-op drydock re-dressing applies to Dray and Prospector Dray hulls.";

            var plan = new HullVariantRefitAdvisorPlan
            {
                CurrentVariant = curVar,
                AllDrydockChecksGreen = allGreen,
                PassedCheckCount = passed,
                TotalCheckCount = totalChecks,
                BestMiningHoldRevenueMinor = bestMining,
                RecommendationLabel = recLabel,
                AdvisoryNote = note,
                CanRefitProspector = canProsp,
                CanRefitStandard = canStd,
                RefitProspectorCommand = canProsp ? "+coop/refit prospector" : string.Empty,
                RefitStandardCommand = canStd ? "+coop/refit standard" : string.Empty
            };
            plan.FailedCheckLabels.AddRange(failed);
            return plan;
        }

        public static CarrierJourneyAdvisorPlan BuildCarrierJourneyAdvisor(
            ParsedJourneyDesk journeyDesk)
        {
            var journeys = journeyDesk?.Journeys;
            var detail = journeyDesk?.JourneyDetail;

            bool hasPlanned = detail != null && detail.IsPlanned;
            string anomaly = detail != null ? (detail.Anomaly ?? string.Empty).Trim() : string.Empty;
            bool hasAnomaly = !string.IsNullOrEmpty(anomaly);
            string carrier = (detail != null && !string.IsNullOrEmpty(detail.Carrier))
                ? detail.Carrier
                : (journeys != null && journeys.Count > 0 ? journeys[0].Carrier : string.Empty);
            string routeId = (detail != null && !string.IsNullOrEmpty(detail.RouteId))
                ? detail.RouteId
                : (journeys != null && journeys.Count > 0 ? journeys[0].RouteId : string.Empty);
            string dest = detail != null ? detail.Destination : string.Empty;
            int cursor = detail != null ? detail.Cursor : (journeys != null && journeys.Count > 0 ? journeys[0].Cursor : 0);
            int totalLegs = detail != null ? detail.TotalLegs : (journeys != null && journeys.Count > 0 ? journeys[0].TotalLegs : 0);
            int remLegs = Math.Max(0, totalLegs - cursor);

            int remSecs = 0;
            if (detail?.Legs != null)
            {
                for (int i = 0; i < detail.Legs.Count; i++)
                    if (!detail.Legs[i].Completed && detail.Legs[i].Secs > 0) remSecs += detail.Legs[i].Secs;
            }

            string commitCmd = detail != null ? detail.CommitDepartCommand : string.Empty;
            string showCmd = (journeys != null && journeys.Count > 0 && !string.IsNullOrEmpty(journeys[0].ShowCommand))
                ? journeys[0].ShowCommand
                : (!string.IsNullOrEmpty(carrier) ? $"@journey/show {carrier}" : string.Empty);

            string status = "idle";
            string statusLabel = "No Active Journey";
            string note = "Run @journey to check carrier transit schedules or plot a multi-leg departure.";

            if (hasAnomaly)
            {
                status = "anomaly";
                statusLabel = "Journey Anomaly";
                note = $"Active journey anomaly reported: {anomaly}.";
            }
            else if (hasPlanned && !string.IsNullOrEmpty(commitCmd))
            {
                // Nothing on the client can clear a departure, so a planned journey is never shown as ready.
                status = "planned_unchecked";
                statusLabel = "Planned — Check Supplies";
                note = $"Planned route {routeId} ({remLegs} leg(s), ~{TacSimTradeAndShipState.RoundHalfUp(remSecs / 60.0)}m real). Fuel and stores are not checked here: run +ship/plan before you commit.";
            }
            else if ((journeys != null && journeys.Count > 0) || (detail != null && !detail.IsPlanned))
            {
                status = "en_route";
                statusLabel = $"In Transit ({cursor}/{totalLegs})";
                note = $"{(string.IsNullOrEmpty(carrier) ? "Carrier" : carrier)} on {(string.IsNullOrEmpty(routeId) ? "route" : routeId)} — {remLegs} leg(s) remaining (~{TacSimTradeAndShipState.RoundHalfUp(remSecs / 60.0)}m).";
            }

            return new CarrierJourneyAdvisorPlan
            {
                ActiveJourneyCount = journeys != null ? journeys.Count : 0,
                HasPlannedJourney = hasPlanned,
                HasAnomaly = hasAnomaly,
                AnomalyText = anomaly,
                CurrentCarrier = carrier,
                RouteId = routeId,
                Destination = dest,
                CursorLeg = cursor,
                TotalLegs = totalLegs,
                RemainingLegs = remLegs,
                RemainingTransitSeconds = remSecs,
                Status = status,
                StatusLabel = statusLabel,
                AdvisoryNote = note,
                ShowTopJourneyCommand = showCmd,
                CommitDepartCommand = commitCmd
            };
        }

        // ── Wave PH: System-Wide Commodity Spread Matrix & Industrial Supply-Chain Bottleneck Analyzer ──

        private static (string Role, string Label) ClassifyCommoditySpreadRole(string slug)
        {
            string s = (slug ?? string.Empty).Trim().ToLowerInvariant();
            if (s == "metal_ore" || s == "ice_ore" || s == "carbon_ore" || s == "strategic_ore")
                return ("ore", "Ore");
            if (s == "metals" || s == "volatiles" || s == "carbon_feedstock")
                return ("refined", "Refined");
            if (s == "structural_alloys" || s == "industrial_parts" || s == "instrument_boards")
                return ("refit", "Refit/Parts");
            if (s == "propellant" || s == "provisions")
                return ("supplies", "Supplies");
            return ("other", "Cargo");
        }

        private static string NormalizeSpreadPortKey(string rawPortId, string rawPortName = null)
        {
            string raw = (!string.IsNullOrWhiteSpace(rawPortId) ? rawPortId : rawPortName ?? string.Empty).Trim().ToLowerInvariant();
            string named = TacSimTradeAndShipState.VenueNamed(raw, out _);
            if (named.Length > 0) return named;
            string[] parts = raw.Split(new[] { ' ', '/', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0 && CorridorVenueWordSet.Contains(parts[0])) return parts[0];
            return raw;
        }

        /// <summary>One port's price for a good, and the units that trade at it.</summary>
        private sealed class SpreadSide
        {
            public readonly string PortId;
            public readonly string PortName;
            public readonly PricedUnits Price;

            public SpreadSide(PortBulletinQuote quote, long? unitMinor, int quantity)
            {
                PortId = NormalizeSpreadPortKey(quote.PortId, quote.PortName);
                PortName = !string.IsNullOrWhiteSpace(quote.PortName) ? quote.PortName.Trim()
                    : !string.IsNullOrWhiteSpace(quote.PortId) ? quote.PortId.Trim() : PortId;
                Price = new PricedUnits(unitMinor ?? 0L, quantity);
            }
        }

        public static CommoditySpreadMatrixPlan BuildCommoditySpreadMatrixAdvisor(TacSimTradeAndShipState trade)
        {
            var plan = new CommoditySpreadMatrixPlan();
            long cargoMaxKg = (trade != null && trade.HoldMassLimitTonnes > 0) ? trade.HoldMassLimitTonnes * 1000L : Ref.Hull("dray", "cargo_kg");
            long cargoMaxL = (trade != null && trade.HoldVolumeLimitL > 0L)
                ? trade.HoldVolumeLimitL
                : ((trade != null && trade.HoldVolumeLimitM3 > 0f) ? TacSimTradeAndShipState.RoundHalfUp(trade.HoldVolumeLimitM3 * 1000f) : Ref.Hull("dray", "cargo_l"));

            if (trade != null && trade.BulletinByGood != null)
            {
                foreach (var kv in trade.BulletinByGood)
                {
                    var quotes = kv.Value;
                    if (quotes == null || quotes.Count == 0) continue;
                    string slug = (kv.Key ?? string.Empty).Trim().ToLowerInvariant();
                    if (slug.StartsWith("tacsim:", StringComparison.Ordinal)) slug = slug.Substring(7);
                    if (string.IsNullOrEmpty(slug)) continue;

                    int unitVolL = GoodPackedVolumeLitersPerTonne.TryGetValue(slug, out int v) ? v : 1000;
                    int byMass = Math.Max(1, (int)(cargoMaxKg / 1000L));
                    int byVol = Math.Max(1, (int)(cargoMaxL / Math.Max(1, unitVolL)));
                    int maxHoldUnits = Math.Max(1, Math.Min(byMass, byVol));

                    var asks = new List<SpreadSide>(quotes.Count);
                    var bids = new List<SpreadSide>(quotes.Count);
                    for (int i = 0; i < quotes.Count; i++)
                    {
                        var askSide = new SpreadSide(quotes[i], quotes[i].BestAskMinor, quotes[i].AskQuantity);
                        if (askSide.Price.Worth(1) > 0L) asks.Add(askSide);
                        var bidSide = new SpreadSide(quotes[i], quotes[i].BestBidMinor, quotes[i].BidQuantity);
                        if (bidSide.Price.Worth(1) > 0L) bids.Add(bidSide);
                    }

                    // With no profit to make, the cheapest ask stands beside the highest bid of another port.
                    SpreadSide ask = null;
                    foreach (var side in asks)
                        if (ask == null || side.Price.UnitMinor < ask.Price.UnitMinor) ask = side;
                    SpreadSide bid = null;
                    foreach (var side in bids)
                    {
                        bool elsewhere = side.PortId != ask?.PortId;
                        bool bidElsewhere = bid != null && bid.PortId != ask?.PortId;
                        if (bid == null || (elsewhere == bidElsewhere ? side.Price.UnitMinor > bid.Price.UnitMinor : elsewhere)) bid = side;
                    }

                    // Else by what the load earns: one good price for a unit or two never hides the port for the rest.
                    long Earned(SpreadSide buy, SpreadSide sell) =>
                        buy == null || sell == null || buy.PortId.Length == 0 || sell.PortId.Length == 0 || buy.PortId == sell.PortId
                            ? 0L
                            : (sell.Price.UnitMinor - buy.Price.UnitMinor) *
                              Math.Min(maxHoldUnits, Math.Min(buy.Price.Quantity, sell.Price.Quantity));
                    long execProfit = Math.Max(0L, Earned(ask, bid));
                    foreach (var buy in asks)
                    {
                        foreach (var sell in bids)
                        {
                            long earned = Earned(buy, sell);
                            if (earned <= execProfit) continue;
                            execProfit = earned;
                            ask = buy;
                            bid = sell;
                        }
                    }

                    bool distinctPorts = !string.IsNullOrEmpty(ask?.PortId) && !string.IsNullOrEmpty(bid?.PortId) && ask.PortId != bid.PortId;
                    long unitSpread = distinctPorts ? bid.Price.UnitMinor - ask.Price.UnitMinor : 0L;
                    int spreadPct = unitSpread > 0L
                        ? TacSimTradeAndShipState.RoundHalfUpInt((unitSpread * 100.0) / ask.Price.UnitMinor)
                        : 0;
                    int execUnits = Math.Min(maxHoldUnits, Math.Min(ask?.Price.Quantity ?? maxHoldUnits, bid?.Price.Quantity ?? maxHoldUnits));

                    var roleInfo = ClassifyCommoditySpreadRole(slug);
                    plan.Rows.Add(new CommoditySpreadMatrixRow
                    {
                        GoodSlug = slug,
                        Role = roleInfo.Role,
                        RoleLabel = roleInfo.Label,
                        PortCount = quotes.Count,
                        CheapestAskPortId = ask?.PortId ?? string.Empty,
                        CheapestAskPortName = ask?.PortName ?? string.Empty,
                        CheapestAskMinor = ask?.Price.UnitMinor,
                        CheapestAskQty = ask?.Price.Quantity ?? 0,
                        BestBidPortId = bid?.PortId ?? string.Empty,
                        BestBidPortName = bid?.PortName ?? string.Empty,
                        BestBidMinor = bid?.Price.UnitMinor,
                        BestBidQty = bid?.Price.Quantity ?? 0,
                        UnitSpreadMinor = unitSpread,
                        SpreadPct = spreadPct,
                        MaxHoldUnits = maxHoldUnits,
                        ExecutableUnits = execUnits,
                        EstFullHoldProfitMinor = Math.Max(0L, unitSpread) * maxHoldUnits,
                        EstExecutableProfitMinor = execProfit,
                        PlotSourceCommand = PlanTo(trade, ask?.PortId),
                        PlotSellCommand = PlanTo(trade, bid?.PortId),
                        DepthCommand = $"+market/depth tacsim:{slug}"
                    });
                }
            }

            plan.Rows.Sort((a, b) =>
            {
                int cmp = b.EstExecutableProfitMinor.CompareTo(a.EstExecutableProfitMinor);
                if (cmp != 0) return cmp;
                cmp = b.UnitSpreadMinor.CompareTo(a.UnitSpreadMinor);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.GoodSlug, b.GoodSlug);
            });

            plan.TotalGoodsScanned = plan.Rows.Count;
            int profCount = 0;
            CommoditySpreadMatrixRow bestOpp = null;
            CommoditySpreadMatrixRow cheapestOre = null;
            CommoditySpreadMatrixRow cheapestRefit = null;

            for (int i = 0; i < plan.Rows.Count; i++)
            {
                var r = plan.Rows[i];
                if (r.UnitSpreadMinor > 0L)
                {
                    profCount++;
                    if (bestOpp == null) bestOpp = r;
                }
                if (r.Role == "ore" && r.CheapestAskMinor.HasValue && (cheapestOre == null || r.CheapestAskMinor.Value < cheapestOre.CheapestAskMinor.Value))
                    cheapestOre = r;
                if (r.Role == "refit" && r.CheapestAskMinor.HasValue && (cheapestRefit == null || r.CheapestAskMinor.Value < cheapestRefit.CheapestAskMinor.Value))
                    cheapestRefit = r;
            }

            plan.ProfitableGoodCount = profCount;
            plan.BestOpportunity = bestOpp;
            plan.CheapestOreSummary = cheapestOre != null
                ? $"{cheapestOre.GoodSlug} @ {(!string.IsNullOrEmpty(cheapestOre.CheapestAskPortName) ? cheapestOre.CheapestAskPortName : cheapestOre.CheapestAskPortId)} ({FormatMinorCreditsCompact(cheapestOre.CheapestAskMinor.Value)})"
                : string.Empty;
            plan.CheapestRefitSummary = cheapestRefit != null
                ? $"{cheapestRefit.GoodSlug} @ {(!string.IsNullOrEmpty(cheapestRefit.CheapestAskPortName) ? cheapestRefit.CheapestAskPortName : cheapestRefit.CheapestAskPortId)} ({FormatMinorCreditsCompact(cheapestRefit.CheapestAskMinor.Value)})"
                : string.Empty;

            if (bestOpp != null)
            {
                plan.Status = "arbitrage_ready";
                plan.StatusLabel = $"{profCount} Spread(s) Live";
                plan.AdvisoryNote = $"Top spread: {bestOpp.GoodSlug} ({bestOpp.CheapestAskPortName} -> {bestOpp.BestBidPortName}, +{FormatMinorCreditsCompact(bestOpp.UnitSpreadMinor)}/t, +{bestOpp.SpreadPct}%, ~{FormatMinorCreditsCompact(bestOpp.EstExecutableProfitMinor)} executable).";
            }
            else if (plan.Rows.Count > 0)
            {
                plan.Status = "sourcing_only";
                plan.StatusLabel = $"{plan.Rows.Count} Good(s) Indexed";
                plan.AdvisoryNote = "No positive cross-port arbitrage spreads found — use cheapest source rows to stage ore and refit parts.";
            }
            else
            {
                plan.Status = "no_bulletins";
                plan.StatusLabel = "No Bulletins";
                plan.AdvisoryNote = "Dock or refresh exchange bulletins (+market/list) to compare system-wide spreads and sourcing ports.";
            }
            return plan;
        }

        public static SupplyChainBottleneckPlan BuildSupplyChainBottleneckAdvisor(
            TacSimTradeAndShipState trade,
            IReadOnlyList<TacSimOrderFacts> orders,
            TacSimOrderFacts quote = null,
            TacSimBayFacts bay = null)
        {
            var plan = new SupplyChainBottleneckPlan();
            var demandQty = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var demandSources = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            void AddDemand(string rawSlug, int qty, string source)
            {
                string slug = (rawSlug ?? string.Empty).Trim().ToLowerInvariant();
                if (slug.StartsWith("tacsim:", StringComparison.Ordinal)) slug = slug.Substring(7);
                if (string.IsNullOrEmpty(slug) || qty <= 0) return;
                demandQty[slug] = demandQty.TryGetValue(slug, out int prev) ? prev + qty : qty;
                if (!demandSources.TryGetValue(slug, out var list))
                {
                    list = new List<string>();
                    demandSources[slug] = list;
                }
                if (!list.Contains(source)) list.Add(source);
            }

            // An order that waits for the quoted goods has their bill already (53a B-255).
            if (quote != null && (orders == null || !orders.Any(order => order.Recipe == quote.Recipe && order.Shortfalls.Count > 0)))
                foreach (var (good, units) in quote.Shortfalls) AddDemand(good, units, $"Quote: {quote.Recipe}");
            foreach (var order in orders ?? Array.Empty<TacSimOrderFacts>())
                foreach (var (good, units) in order.Shortfalls) AddDemand(good, units, $"Order #{order.OrderId} ({order.Recipe})");
            foreach (var (good, units) in bay?.FromHold ?? new List<(string Good, int Units)>()) AddDemand(good, units, "Bay work");

            var holdMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (string.IsNullOrEmpty(s) || c.Quantity <= 0) continue;
                    holdMap[s] = holdMap.TryGetValue(s, out int p) ? p + c.Quantity : c.Quantity;
                }
            }
            var lockerMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.PortLockerItems != null)
            {
                for (int i = 0; i < trade.PortLockerItems.Count; i++)
                {
                    var c = trade.PortLockerItems[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (string.IsNullOrEmpty(s) || c.Quantity <= 0) continue;
                    lockerMap[s] = lockerMap.TryGetValue(s, out int p) ? p + c.Quantity : c.Quantity;
                }
            }
            long cashMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;

            int covered = 0;
            int needsLocker = 0;
            int shortCount = 0;
            long totalLocalMinor = 0L;

            foreach (var kv in demandQty)
            {
                string slug = kv.Key;
                int reqQty = kv.Value;
                int holdQty = holdMap.TryGetValue(slug, out int hq) ? hq : 0;
                int lockerQty = lockerMap.TryGetValue(slug, out int lq) ? lq : 0;
                int onHand = holdQty + lockerQty;
                int shortfall = Math.Max(0, reqQty - onHand);

                var localAsks = AsksHere(trade, slug);
                long localFillMinor = PricedUnits.PriceFromBook(localAsks, shortfall, out int localFill);
                // The rest comes from the cheapest other port that has it all, else from the cheapest.
                var others = OtherPortsSelling(trade, slug).FindAll(port => CorridorVenueWordSet.Contains(port.PortId));
                var source = others.Find(port => port.Ask.Quantity >= shortfall - localFill) ?? (others.Count > 0 ? others[0] : null);

                bool isRawOre = slug == "metal_ore" || slug == "ice_ore" || slug == "carbon_ore" || slug == "strategic_ore";
                string covStatus;
                string covLabel;
                string actLabel = string.Empty;
                string actCmd = string.Empty;

                if (holdQty >= reqQty)
                {
                    covStatus = "covered_hold";
                    covLabel = "In Hold";
                    covered++;
                }
                else if (onHand >= reqQty)
                {
                    covStatus = "stage_from_locker";
                    covLabel = "Stage from Locker";
                    needsLocker++;
                    actCmd = LockerToHoldCommand(trade, slug, reqQty - holdQty, out int moveQty);
                    actLabel = $"Load {moveQty}t";
                    if (string.IsNullOrEmpty(actCmd))
                    {
                        actLabel = "Check Locker";
                        actCmd = "+locker";
                    }
                }
                else if (localFill >= shortfall || (localFill > 0 && trade.ActiveVenue.Length == 0))
                {
                    covStatus = "buy_local";
                    // Aboard, the bulletin counts only the units at its best price, so more can be on sale (53a B-041).
                    covLabel = localFill >= shortfall ? $"Buy {shortfall}t Local" : $"{localFill}t at Bulletin Price, Rest Not Read";
                    shortCount++;
                    totalLocalMinor += localFillMinor;
                    // One order takes one seller. The first is for the cheapest listing, so that the cost above holds.
                    int firstQty = Math.Min(shortfall, localAsks[0].Quantity);
                    actLabel = $"Quote {firstQty}t";
                    actCmd = trade.ActiveVenue.Length > 0 ? $"+market/buy {slug} {firstQty}" : string.Empty;
                }
                else if (source != null)
                {
                    covStatus = "source_remote";
                    covLabel = $"{(localFill > 0 ? $"{localFill}t Local, Rest" : "Source")} @ {source.PortName}";
                    shortCount++;
                    totalLocalMinor += localFillMinor;
                    actLabel = $"Plan -> {source.PortName}";
                    actCmd = PlanTo(trade, source.PortId);
                }
                else
                {
                    covStatus = "mine_or_craft";
                    covLabel = (localFill > 0 ? $"{localFill}t Local, " : string.Empty) + (isRawOre ? "Mine Ore" : "Check Depth");
                    shortCount++;
                    totalLocalMinor += localFillMinor;
                    actLabel = "Market Depth";
                    actCmd = $"+market/depth tacsim:{slug}";
                }

                var row = new SupplyChainMaterialRow
                {
                    GoodSlug = slug,
                    RequiredQty = reqQty,
                    HoldQty = holdQty,
                    LockerQty = lockerQty,
                    OnHandTotalQty = onHand,
                    ShortfallQty = shortfall,
                    LocalFillQty = localFill,
                    EstLocalFillCostMinor = localFill > 0 ? localFillMinor : (long?)null,
                    CoverageStatus = covStatus,
                    CoverageLabel = covLabel,
                    ActionLabel = actLabel,
                    ActionCommand = actCmd
                };
                if (demandSources.TryGetValue(slug, out var srcList)) row.Sources.AddRange(srcList);
                plan.Materials.Add(row);
            }

            int RankCoverage(string st)
            {
                switch (st)
                {
                    case "mine_or_craft": return 0;
                    case "source_remote": return 1;
                    case "buy_local": return 2;
                    case "stage_from_locker": return 3;
                    default: return 4;
                }
            }
            plan.Materials.Sort((a, b) =>
            {
                int r = RankCoverage(a.CoverageStatus).CompareTo(RankCoverage(b.CoverageStatus));
                if (r != 0) return r;
                int sf = b.ShortfallQty.CompareTo(a.ShortfallQty);
                if (sf != 0) return sf;
                return string.CompareOrdinal(a.GoodSlug, b.GoodSlug);
            });

            plan.TotalMaterialsCount = plan.Materials.Count;
            plan.CoveredCount = covered;
            plan.NeedsLockerStageCount = needsLocker;
            plan.ShortfallMaterialCount = shortCount;
            plan.TotalLocalProcurementMinor = totalLocalMinor;
            plan.CashMinor = cashMinor;
            plan.CashGapMinor = Math.Max(0L, totalLocalMinor - cashMinor);
            plan.ReadinessPct = plan.TotalMaterialsCount > 0
                ? TacSimTradeAndShipState.RoundHalfUpInt(((covered + needsLocker * 0.6) * 100.0) / plan.TotalMaterialsCount)
                : 100;

            for (int i = 0; i < plan.Materials.Count; i++)
            {
                if (!string.IsNullOrEmpty(plan.Materials[i].ActionCommand))
                {
                    plan.TopActionLabel = plan.Materials[i].ActionLabel;
                    plan.TopActionCommand = plan.Materials[i].ActionCommand;
                    break;
                }
            }

            if (plan.TotalMaterialsCount == 0)
            {
                plan.Status = "no_demand";
                plan.StatusLabel = orders == null ? "Orders Unknown" : "No Active BOM";
                plan.AdvisoryNote = orders == null
                    ? "Your orders at the works and the yard were not read, so what they lack is unknown."
                    : "Quote a recipe of the works or the yard, or look at the bay, to see what of its materials your hold, your locker and the exchange have.";
            }
            else if (shortCount == 0 && needsLocker == 0)
            {
                plan.Status = "all_covered";
                plan.StatusLabel = "100% In Hold";
                plan.AdvisoryNote = $"All {plan.TotalMaterialsCount} demanded material(s) are loaded in your ship hold and ready for delivery.";
            }
            else if (shortCount == 0 && needsLocker > 0)
            {
                plan.Status = "stage_locker";
                plan.StatusLabel = $"Stage {needsLocker} From Locker";
                plan.AdvisoryNote = $"{needsLocker} material(s) are covered in your port locker — transfer them into hold before submitting.";
            }
            else if (plan.CashGapMinor > 0L)
            {
                plan.Status = "cash_shortfall";
                plan.StatusLabel = $"Short {FormatMinorCreditsCompact(plan.CashGapMinor)}";
                plan.AdvisoryNote = $"{shortCount} material(s) short (~{FormatMinorCreditsCompact(totalLocalMinor)} local buy), exceeding liquid cash by {FormatMinorCreditsCompact(plan.CashGapMinor)}.";
            }
            else
            {
                plan.Status = "procurement_needed";
                plan.StatusLabel = $"{shortCount} Shortfall(s)";
                plan.AdvisoryNote = $"{shortCount} material(s) short across hold + locker{(totalLocalMinor > 0L ? $" (~{FormatMinorCreditsCompact(totalLocalMinor)} to buy what is priced here)" : string.Empty)}.";
            }
            return plan;
        }

        // ── Wave PI: Mining Claim Work-Floor & Renewal Cash-Reserve Planner + Multi-Leg Loop Autopilot Sequencer ──

        /// <summary>The Registry's fee for a term of a claim, and for the stake, and what a term must mine to be renewed.</summary>
        public static readonly long ClaimTermFeeMinor = Ref.Constant("claim_term_minor");
        public static readonly long ClaimStakeFeeMinor = Ref.Constant("claim_stake_minor");
        public static readonly int ClaimStandardFloorT = Ref.Constant("claim_floor_t");
        public static readonly int ClaimRegistrarPaperFloorT = Ref.Constant("claim_paper_floor_t");
        public static readonly int ProspectorStandardTripT = ProspectorHopperMaxKg / 1000;

        public static ClaimWorkFloorReservePlan BuildClaimWorkFloorReserveAdvisor(
            ParsedClaimsPortfolio claimsPortfolio,
            TacSimTradeAndShipState trade)
        {
            var plan = new ClaimWorkFloorReservePlan();
            long cashMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;
            int cap = (claimsPortfolio != null && claimsPortfolio.ClaimsCap > 0) ? claimsPortfolio.ClaimsCap : 2;
            plan.ClaimsCap = cap;
            plan.CashMinor = cashMinor;

            if (claimsPortfolio != null && claimsPortfolio.Claims != null)
            {
                for (int i = 0; i < claimsPortfolio.Claims.Count; i++)
                {
                    var c = claimsPortfolio.Claims[i];
                    int floorT = c.FloorT > 0 ? c.FloorT : ClaimStandardFloorT;
                    int workedT = Math.Max(0, c.WorkedT);
                    int remT = Math.Max(0, floorT - workedT);
                    int trips = (remT + ProspectorStandardTripT - 1) / ProspectorStandardTripT;
                    bool canRenew = c.CanRenew || workedT >= floorT;
                    string baseRenew = Regex.Replace((c.RenewCommand ?? string.Empty).Trim(), @"\s+go$", string.Empty, RegexOptions.IgnoreCase);
                    plan.Claims.Add(new ClaimWorkFloorRow
                    {
                        Site = c.Site ?? string.Empty,
                        Block = c.Block ?? string.Empty,
                        UntilText = c.UntilText ?? string.Empty,
                        WorkedT = workedT,
                        FloorT = floorT,
                        WorkedPct = Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt((workedT * 100.0) / Math.Max(1, floorT))),
                        RemainingTonnes = remT,
                        EstProspectorTrips = trips,
                        IsPaperedFloor = floorT >= ClaimRegistrarPaperFloorT,
                        CanRenew = canRenew,
                        RenewalFeeMinor = ClaimTermFeeMinor,
                        Status = canRenew ? "ready_to_renew" : "needs_work",
                        PlotCommand = PlanTo(trade, TacSimTradeAndShipState.VenueNamed(c.Site, out _)),
                        RenewPreviewCommand = baseRenew,
                        RenewCommitCommand = !string.IsNullOrEmpty(baseRenew) ? $"{baseRenew} go" : string.Empty
                    });
                }
            }

            plan.Claims.Sort((a, b) =>
            {
                if (a.CanRenew != b.CanRenew) return a.CanRenew ? -1 : 1;
                int cmp = a.RemainingTonnes.CompareTo(b.RemainingTonnes);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal($"{a.Site}:{a.Block}", $"{b.Site}:{b.Block}");
            });

            plan.ClaimsCount = plan.Claims.Count;
            plan.OpenClaimSlots = Math.Max(0, cap - plan.ClaimsCount);
            int readyCnt = 0;
            int totalRemT = 0;
            int totalTrips = 0;
            for (int i = 0; i < plan.Claims.Count; i++)
            {
                if (plan.Claims[i].CanRenew) readyCnt++;
                totalRemT += plan.Claims[i].RemainingTonnes;
                totalTrips += plan.Claims[i].EstProspectorTrips;
            }
            plan.ReadyToRenewCount = readyCnt;
            plan.NeedsWorkCount = plan.ClaimsCount - readyCnt;
            plan.TotalRemainingTonnes = totalRemT;
            plan.TotalProspectorTripsRemaining = totalTrips;
            plan.TotalRenewalReserveMinor = plan.ClaimsCount * ClaimTermFeeMinor;
            plan.ReadyNowFeeMinor = readyCnt * ClaimTermFeeMinor;
            plan.ReserveCashGapMinor = Math.Max(0L, plan.TotalRenewalReserveMinor - cashMinor);

            int contestCnt = 0;
            string topContestCmd = string.Empty;
            if (claimsPortfolio != null && claimsPortfolio.RegistryBlocks != null)
            {
                for (int i = 0; i < claimsPortfolio.RegistryBlocks.Count; i++)
                {
                    var rb = claimsPortfolio.RegistryBlocks[i];
                    if (rb.Contestable && !string.IsNullOrEmpty(rb.ContestCommand))
                    {
                        contestCnt++;
                        if (string.IsNullOrEmpty(topContestCmd)) topContestCmd = rb.ContestCommand;
                    }
                }
            }
            plan.ContestableRegistryCount = contestCnt;
            plan.TopContestableCommand = topContestCmd;

            if (plan.ClaimsCount > 0)
            {
                ClaimWorkFloorRow firstReady = null;
                ClaimWorkFloorRow firstWork = null;
                for (int i = 0; i < plan.Claims.Count; i++)
                {
                    if (plan.Claims[i].CanRenew && firstReady == null) firstReady = plan.Claims[i];
                    if (!plan.Claims[i].CanRenew && firstWork == null) firstWork = plan.Claims[i];
                }

                if (firstReady != null && cashMinor >= ClaimTermFeeMinor)
                {
                    plan.Status = "renew_ready";
                    plan.StatusLabel = $"{readyCnt} Ready to Renew";
                    plan.AdvisoryNote = $"{firstReady.Site} block {firstReady.Block} met its {firstReady.FloorT}t work floor — renew for {FormatMinorCreditsCompact(ClaimTermFeeMinor)} (reserve {FormatMinorCreditsCompact(plan.TotalRenewalReserveMinor)} for {plan.ClaimsCount} claim(s)).";
                    plan.TopActionLabel = $"Preview Renew {firstReady.Block}";
                    plan.TopActionCommand = firstReady.RenewPreviewCommand;
                    plan.TopRenewCommitCommand = firstReady.RenewCommitCommand;
                }
                else if (plan.ReserveCashGapMinor > 0L)
                {
                    plan.Status = "reserve_shortfall";
                    plan.StatusLabel = $"Short {FormatMinorCreditsCompact(plan.ReserveCashGapMinor)}";
                    plan.AdvisoryNote = $"Need {FormatMinorCreditsCompact(plan.TotalRenewalReserveMinor)} reserve across {plan.ClaimsCount} claim(s) (short {FormatMinorCreditsCompact(plan.ReserveCashGapMinor)}){(totalRemT > 0 ? $" and {totalRemT}t (~{totalTrips} rig trips)" : string.Empty)}.";
                    if (firstReady != null)
                    {
                        plan.TopActionLabel = $"Preview Renew {firstReady.Block}";
                        plan.TopActionCommand = firstReady.RenewPreviewCommand;
                    }
                    else if (firstWork != null && !string.IsNullOrEmpty(firstWork.PlotCommand))
                    {
                        plan.TopActionLabel = $"Plot {firstWork.Site}";
                        plan.TopActionCommand = firstWork.PlotCommand;
                    }
                }
                else
                {
                    plan.Status = "work_floor_needed";
                    plan.StatusLabel = $"{totalRemT}t Left (~{totalTrips} trips)";
                    plan.AdvisoryNote = $"{plan.NeedsWorkCount} claim(s) need {totalRemT}t mined (~{totalTrips} Prospector trips at {ProspectorStandardTripT}t) to qualify for renewal; cash covers {FormatMinorCreditsCompact(plan.TotalRenewalReserveMinor)} reserve.";
                    if (firstWork != null && !string.IsNullOrEmpty(firstWork.PlotCommand))
                    {
                        plan.TopActionLabel = $"Plot {firstWork.Site}";
                        plan.TopActionCommand = firstWork.PlotCommand;
                    }
                }
            }
            else if (!string.IsNullOrEmpty(topContestCmd))
            {
                plan.Status = "no_claims";
                plan.StatusLabel = "No Active Claims";
                plan.AdvisoryNote = $"{contestCnt} contestable block(s) spotted on registry — preview contest priority before staking.";
                plan.TopActionLabel = "Preview Contest";
                plan.TopActionCommand = topContestCmd;
            }
            else
            {
                plan.Status = "no_claims";
                plan.StatusLabel = "No Active Claims";
                plan.AdvisoryNote = $"You hold 0/{cap} claims ({FormatMinorCreditsCompact(ClaimStakeFeeMinor)} stake + {FormatMinorCreditsCompact(ClaimTermFeeMinor)} term). Run +claim/list or prospect a ground site.";
            }

            return plan;
        }

        private static void AppendAutopilotLegCommands(
            List<string> outCmds,
            RoundTripCircuitLeg leg,
            string destPortId,
            bool includeConsumableFill)
        {
            string dest = (destPortId ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(dest)) return;
            if (leg != null && leg.RecommendedQty > 0 && !string.IsNullOrEmpty(leg.GoodId) && IsStandingOrderEligibleGood(leg.GoodId))
            {
                var cmds = BuildArbitrageLoopCommands(
                    leg.GoodId,
                    leg.RecommendedQty,
                    leg.BuyUnitMinor,
                    dest,
                    leg.SellUnitMinor,
                    includeConsumableFill);
                if (cmds.Count > 0)
                {
                    outCmds.AddRange(cmds);
                    return;
                }
            }
            if (includeConsumableFill)
            {
                outCmds.Add("+ship/order buy propellant fill short=partial");
                outCmds.Add("+ship/order buy provisions fill short=partial");
            }
            string dep = FormatSailingOrderLegCommand("depart", destPortId: dest);
            if (!string.IsNullOrEmpty(dep)) outCmds.Add(dep);
        }

        public static LoopAutopilotSequencePlan BuildLoopAutopilotSequencer(
            TacSimTradeAndShipState trade,
            ParsedSailingPlan sailingPlan,
            IReadOnlyList<RoundTripCircuitRow> circuits,
            IReadOnlyList<TriangleTradeLoopRow> triangles,
            bool includeConsumableFill = true)
        {
            var plan = new LoopAutopilotSequencePlan();
            long cashMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;
            int remSlots = sailingPlan != null ? Math.Max(0, sailingPlan.RemainingSlots) : ParsedSailingPlan.MaxOrders;
            bool planHeld = sailingPlan != null && string.Equals(sailingPlan.PlanState, "held", StringComparison.OrdinalIgnoreCase);

            plan.CashMinor = cashMinor;
            plan.RemainingQueueSlots = remSlots;
            plan.PlanHeld = planHeld;

            TriangleTradeLoopRow topTri = null;
            if (triangles != null)
            {
                if (triangles.Count > 0) topTri = triangles[0];
            }
            RoundTripCircuitRow topCir = null;
            if (circuits != null)
            {
                if (circuits.Count > 0) topCir = circuits[0];
            }

            bool chooseTri = topTri != null &&
                (topCir == null || topTri.GrossLoopProfitMinor >= topCir.GrossLoopProfitMinor);

            if (chooseTri && topTri != null)
            {
                plan.SourceKind = "triangle";
                plan.RouteLabel = topTri.RouteLabel;
                plan.GrossProfitMinor = topTri.GrossLoopProfitMinor;
                plan.Leg1CapitalNeededMinor = (topTri.Leg1 != null && topTri.Leg1.RecommendedQty > 0)
                    ? topTri.Leg1.BuyUnitMinor * topTri.Leg1.RecommendedQty
                    : 0L;
                AppendAutopilotLegCommands(plan.Commands, topTri.Leg1, topTri.PortBId, includeConsumableFill);
                AppendAutopilotLegCommands(plan.Commands, topTri.Leg2, topTri.PortCId, false);
                AppendAutopilotLegCommands(plan.Commands, topTri.Leg3, topTri.OriginPortId, false);
            }
            else if (topCir != null)
            {
                plan.SourceKind = "round_trip";
                plan.RouteLabel = $"{topCir.OriginPortName} -> {topCir.DestPortName} -> {topCir.OriginPortName}";
                plan.GrossProfitMinor = topCir.GrossLoopProfitMinor;
                plan.Leg1CapitalNeededMinor = (topCir.Outbound != null && topCir.Outbound.RecommendedQty > 0)
                    ? topCir.Outbound.BuyUnitMinor * topCir.Outbound.RecommendedQty
                    : 0L;
                AppendAutopilotLegCommands(plan.Commands, topCir.Outbound, topCir.DestPortId, includeConsumableFill);
                AppendAutopilotLegCommands(plan.Commands, topCir.Backhaul, topCir.OriginPortId, false);
            }

            string origin = chooseTri ? topTri.OriginPortId : topCir?.OriginPortId;
            string sailFirst = plan.Commands.Count > 0 ? DepartureToBuyPort(sailingPlan, origin, origin) : null;
            if (!string.IsNullOrEmpty(sailFirst))
                plan.Commands.Insert(0, FormatSailingOrderLegCommand("depart", destPortId: sailFirst));

            plan.OrderCount = plan.Commands.Count;
            plan.SlotsShortfall = Math.Max(0, plan.OrderCount - remSlots);
            plan.CapitalGapMinor = Math.Max(0L, plan.Leg1CapitalNeededMinor - cashMinor);
            plan.CanQueueAll = plan.OrderCount > 0 && !planHeld && plan.SlotsShortfall == 0 && plan.CapitalGapMinor == 0L;
            plan.ResumePlanCommand = planHeld ? "+ship/order resume" : string.Empty;
            plan.FirstOrderCommand = plan.Commands.Count > 0 ? plan.Commands[0] : string.Empty;

            if (plan.OrderCount == 0)
            {
                plan.Status = "no_loop";
                plan.StatusLabel = "No Profitable Loop";
                plan.AdvisoryNote = "Refresh exchange bulletins (+market/list) to compile an automated multi-leg +ship/order loop.";
            }
            else if (planHeld)
            {
                plan.Status = "plan_held";
                plan.StatusLabel = "Plan Held";
                string hr = !string.IsNullOrEmpty(sailingPlan.HoldReason) ? $" ({sailingPlan.HoldReason})" : string.Empty;
                plan.AdvisoryNote = $"Sailing plan is held{hr} — resolve or +ship/order resume before queueing {plan.OrderCount} orders for {plan.RouteLabel}.";
            }
            else if (plan.SlotsShortfall > 0)
            {
                plan.Status = "queue_slots_short";
                plan.StatusLabel = $"Need {plan.SlotsShortfall} More Slot(s)";
                plan.AdvisoryNote = $"{plan.RouteLabel} requires {plan.OrderCount} sailing orders, but only {remSlots}/{MaxSailingPlanOrders} slots are free.";
            }
            else if (plan.CapitalGapMinor > 0L)
            {
                plan.Status = "capital_shortfall";
                plan.StatusLabel = $"Short {FormatMinorCreditsCompact(plan.CapitalGapMinor)}";
                plan.AdvisoryNote = $"Leg 1 cargo purchase needs {FormatMinorCreditsCompact(plan.Leg1CapitalNeededMinor)} (short {FormatMinorCreditsCompact(plan.CapitalGapMinor)}) before launching {plan.RouteLabel}.";
            }
            else
            {
                plan.Status = "ready_to_queue";
                plan.StatusLabel = $"Ready ({plan.OrderCount} orders)";
                plan.AdvisoryNote = $"Compiled {plan.OrderCount} protected +ship/order step(s) for {plan.RouteLabel} (cargo +{FormatMinorCreditsCompact(plan.GrossProfitMinor)}). {PassageNotKnown}";
            }

            return plan;
        }

        // ── Wave PJ: Portfolio Net Worth & Working Capital Ledger + Bay Repair & Refit Cashflow Sequencer ──

        public static NetWorthAllocationPlan BuildNetWorthAllocationAdvisor(
            TacSimTradeAndShipState trade,
            CargoLiquidationPlan cargoLiquidation = null,
            LockerEconomicsAdvisor lockerEcon = null,
            PersonalOrderBookAdvisorPlan personalBook = null,
            DebtSolvencyPlan debtSolvency = null,
            TreasuryLiquidityAdvisorPlan treasuryLiq = null,
            CoopBuyoutForecast coopBuyout = null)
        {
            long liquidCash = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;
            long lockerCargo = lockerEcon != null ? Math.Max(0L, lockerEcon.TotalLockerValueMinor) : 0L;
            long holdCargo = ValueShareMinor(cargoLiquidation, r => r.HoldQty);
            long personalBookMinor = personalBook != null
                ? Math.Max(0L, personalBook.TotalAskInventoryMinor + personalBook.TotalEscrowedBidMinor)
                : 0L;
            long treasuryFree = treasuryLiq != null ? Math.Max(0L, treasuryLiq.FreeLiquidCapitalMinor) : 0L;
            long grossAssets = liquidCash + holdCargo + lockerCargo + personalBookMinor + treasuryFree;

            long liabilities = debtSolvency != null
                ? Math.Max(0L, debtSolvency.TotalObligationsMinor)
                : (lockerEcon != null ? Math.Max(0L, lockerEcon.ArrearsMinor) : 0L);
            long coopBuyoutLiab = (coopBuyout != null && coopBuyout.HasCharter && coopBuyout.CharterStatus == "in_force")
                ? Math.Max(0L, coopBuyout.BuyoutMinor)
                : 0L;
            long netWorth = grossAssets - liabilities;

            long undercutExposure = 0L;
            if (personalBook != null && personalBook.Rows != null)
            {
                for (int i = 0; i < personalBook.Rows.Count; i++)
                {
                    var r = personalBook.Rows[i];
                    if (r.Status == "undercut" || r.Status == "outbid")
                        undercutExposure += Math.Max(0L, r.TotalExposureMinor);
                }
            }
            long idleCapital = lockerCargo + undercutExposure;

            int liquidityPct = grossAssets > 0L
                ? TacSimTradeAndShipState.RoundHalfUpInt(((liquidCash + treasuryFree) * 100.0) / grossAssets)
                : 0;
            int idlePct = grossAssets > 0L
                ? TacSimTradeAndShipState.RoundHalfUpInt((idleCapital * 100.0) / grossAssets)
                : 0;
            int debtPct = grossAssets > 0L
                ? TacSimTradeAndShipState.RoundHalfUpInt((liabilities * 100.0) / grossAssets)
                : (liabilities > 0L ? 100 : 0);

            string status = "empty";
            string statusLabel = "No Assets";
            string note = "Dock or refresh exchange, locker, and treasury feeds to compute your full balance sheet.";

            if ((debtSolvency != null && debtSolvency.DelinquentCount > 0) || liabilities > liquidCash)
            {
                status = "distressed";
                statusLabel = "Liquidity Stress";
                note = $"Immediate obligations ({FormatMinorCreditsCompact(liabilities)}) strain liquid cash ({FormatMinorCreditsCompact(liquidCash)}) — liquidate hold/locker stock or pay delinquent debts.";
            }
            else if (grossAssets > 0L && idlePct >= 40)
            {
                status = "capital_trapped";
                statusLabel = $"{idlePct}% Idle Capital";
                note = $"{FormatMinorCreditsCompact(idleCapital)} sits idle in port locker or undercut listings ({idlePct}% of assets) — reprice or haul it into active loops.";
            }
            else if (grossAssets > 0L && liquidityPct >= 80)
            {
                status = "cash_heavy";
                statusLabel = $"{liquidityPct}% Liquid Cash";
                note = $"{FormatMinorCreditsCompact(liquidCash + treasuryFree)} sits in cash ({liquidityPct}% of assets) — deploy working capital into high-spread trade loops or ore refining.";
            }
            else if (grossAssets > 0L)
            {
                status = "balanced";
                statusLabel = $"Net {FormatMinorCreditsCompact(netWorth)}";
                string coopSuffix = coopBuyoutLiab > 0L ? $" (Co-op buyout {FormatMinorCreditsCompact(coopBuyoutLiab)})" : string.Empty;
                note = $"Balanced capital: {liquidityPct}% liquid, {idlePct}% idle, {debtPct}% debt-to-assets{coopSuffix}.";
            }

            return new NetWorthAllocationPlan
            {
                LiquidCashMinor = liquidCash,
                HoldCargoMinor = holdCargo,
                LockerCargoMinor = lockerCargo,
                PersonalBookMinor = personalBookMinor,
                TreasuryFreeMinor = treasuryFree,
                GrossAssetsMinor = grossAssets,
                LiabilitiesMinor = liabilities,
                CoopBuyoutLiabilityMinor = coopBuyoutLiab,
                NetWorthMinor = netWorth,
                IdleCapitalMinor = idleCapital,
                LiquidityPct = liquidityPct,
                IdleCapitalPct = idlePct,
                DebtToAssetsPct = debtPct,
                Status = status,
                StatusLabel = statusLabel,
                AdvisoryNote = note
            };
        }

        // ── Wave PK: Bay Workshop Tariff Multiplier Auditor & Order-Book Depth VWAP Slippage Calculator ──

        /// <summary>The base tariff of a bay: what each job costs before the operator's rate, and how long it takes.</summary>
        public static readonly long WorkshopTariffStructuralPtMinor = Ref.Int("tariff", "cost_per_structural_point_repair");
        public static readonly int WorkshopTariffStructuralPtIcSecs = Ref.Int("tariff", "duration_ic_per_structural_point_repair");
        public static readonly long WorkshopTariffReconstructMinor = Ref.Int("tariff", "base_cost_reconstruct_section");
        public static readonly int WorkshopTariffReconstructIcSecs = Ref.Int("tariff", "base_duration_ic_reconstruct_section");
        public static readonly long WorkshopTariffRepairCompMinor = Ref.Int("tariff", "cost_repair_component");
        public static readonly int WorkshopTariffRepairCompIcSecs = Ref.Int("tariff", "duration_ic_repair_component");
        public static readonly long WorkshopTariffReplaceCompMinor = Ref.Int("tariff", "labor_cost_replace_component");
        public static readonly int WorkshopTariffReplaceCompIcSecs = Ref.Int("tariff", "duration_ic_replace_component");
        public static readonly long WorkshopTariffAmmoRoundMinor = Ref.Int("tariff", "cost_per_ammo_round");
        public static readonly int WorkshopTariffRearmIcSecs = Ref.Int("tariff", "duration_ic_rearm_component");
        public static readonly int WorkshopTariffMinMultPermille = Ref.Int("tariff", "min_multiplier_permille");
        public static readonly int WorkshopTariffMaxMultPermille = Ref.Int("tariff", "max_multiplier_permille");

        public static MarketDepthSlippagePlan BuildMarketDepthSlippageAdvisor(
            ParsedMarketDepthBook depthBook,
            TacSimTradeAndShipState trade = null)
        {
            string slug = (depthBook != null ? depthBook.GoodCode : string.Empty).Trim().ToLowerInvariant();
            if (slug.StartsWith("tacsim:", StringComparison.Ordinal)) slug = slug.Substring(7);
            string venue = !string.IsNullOrWhiteSpace(depthBook?.Venue)
                ? depthBook.Venue.Trim().ToLowerInvariant()
                : (trade?.ActiveVenue ?? string.Empty).Trim().ToLowerInvariant();
            string refCmd = !string.IsNullOrEmpty(slug) ? $"+market/depth tacsim:{slug}" : "+market/depth tacsim:metals";

            if (depthBook == null || !depthBook.HasData || string.IsNullOrEmpty(slug) || depthBook.Levels.Count == 0)
            {
                return new MarketDepthSlippagePlan
                {
                    HasDepth = false,
                    GoodSlug = slug,
                    Venue = venue,
                    LiquidityGrade = "no_depth",
                    GradeLabel = "No Depth Loaded",
                    AdvisoryNote = $"Run {refCmd} to inspect multi-level VWAP slippage before sweeping a full hold.",
                    RefreshDepthCommand = refCmd
                };
            }

            long cargoMaxKg = (trade != null && trade.HoldMassLimitTonnes > 0) ? trade.HoldMassLimitTonnes * 1000L : Ref.Hull("dray", "cargo_kg");
            long cargoMaxL = (trade != null && trade.HoldVolumeLimitL > 0L)
                ? trade.HoldVolumeLimitL
                : ((trade != null && trade.HoldVolumeLimitM3 > 0f) ? TacSimTradeAndShipState.RoundHalfUp(trade.HoldVolumeLimitM3 * 1000f) : Ref.Hull("dray", "cargo_l"));
            int unitVolL = GoodPackedVolumeLitersPerTonne.TryGetValue(slug, out int v) ? v : 1000;
            int targetQty = Math.Max(1, Math.Min((int)(cargoMaxKg / 1000L), (int)(cargoMaxL / Math.Max(1, unitVolL))));

            var sorted = new List<ParsedMarketDepthLevel>();
            for (int i = 0; i < depthBook.Levels.Count; i++)
            {
                if (depthBook.Levels[i].PriceMinor > 0L && depthBook.Levels[i].Quantity > 0)
                    sorted.Add(depthBook.Levels[i]);
            }
            sorted.Sort((a, b) => a.PriceMinor.CompareTo(b.PriceMinor));

            if (sorted.Count == 0)
            {
                return new MarketDepthSlippagePlan
                {
                    HasDepth = false,
                    GoodSlug = slug,
                    Venue = venue,
                    TargetHoldQty = targetQty,
                    BookExhausted = true,
                    LiquidityGrade = "no_depth",
                    GradeLabel = "Empty Book",
                    AdvisoryNote = $"Order book for {slug} at {(string.IsNullOrEmpty(venue) ? "port" : venue)} has no priced depth levels.",
                    RefreshDepthCommand = refCmd
                };
            }

            long topPrice = sorted[0].PriceMinor;
            long lowSlipCeil = TacSimTradeAndShipState.RoundHalfUp(topPrice * 1.02);
            int totalBookQty = 0;
            int filledQty = 0;
            long totalCost = 0L;
            long worstFill = topPrice;
            int lowSlipQty = 0;

            for (int i = 0; i < sorted.Count; i++)
            {
                var lvl = sorted[i];
                totalBookQty += lvl.Quantity;
                if (lvl.PriceMinor <= lowSlipCeil) lowSlipQty += lvl.Quantity;
                if (filledQty < targetQty)
                {
                    int take = Math.Min(lvl.Quantity, targetQty - filledQty);
                    filledQty += take;
                    totalCost += take * lvl.PriceMinor;
                    worstFill = lvl.PriceMinor;
                }
            }

            int clampedLowSlip = Math.Min(targetQty, lowSlipQty);
            long vwap = filledQty > 0 ? TacSimTradeAndShipState.RoundHalfUp((double)totalCost / filledQty) : topPrice;
            int slipBps = topPrice > 0L ? Math.Max(0, TacSimTradeAndShipState.RoundHalfUpInt(((vwap - topPrice) * 10000.0) / topPrice)) : 0;
            bool exhausted = filledQty < targetQty;

            string grade = "deep";
            string gradeLabel = string.Format(CultureInfo.InvariantCulture, "Deep ({0:0.00}% slip)", slipBps / 100.0);
            string note = string.Format(CultureInfo.InvariantCulture, "{0} depth absorbs {1}/{2}t at VWAP {3} vs top {4} (+{5:0.00}%).",
                slug, filledQty, targetQty, FormatMinorCreditsCompact(vwap), FormatMinorCreditsCompact(topPrice), slipBps / 100.0);

            if (exhausted || slipBps > 500)
            {
                grade = "thin_slippage";
                gradeLabel = exhausted
                    ? $"Thin ({filledQty}/{targetQty}t)"
                    : string.Format(CultureInfo.InvariantCulture, "High Slip (+{0:0.0}%)", slipBps / 100.0);
                note = string.Format(CultureInfo.InvariantCulture,
                    "Sweeping {0}t of {1} pushes VWAP to {2} (+{3:0.0}%, worst {4}) — cap buy at {5}t within +2% or post a limit bid.",
                    targetQty, slug, FormatMinorCreditsCompact(vwap), slipBps / 100.0, FormatMinorCreditsCompact(worstFill), Math.Max(1, clampedLowSlip));
            }
            else if (slipBps > 100)
            {
                grade = "moderate";
                gradeLabel = string.Format(CultureInfo.InvariantCulture, "Moderate (+{0:0.0}%)", slipBps / 100.0);
                note = string.Format(CultureInfo.InvariantCulture,
                    "Full {0}t sweep of {1} averages {2} (+{3:0.0}% above top {4}); {5}t fits within +2%.",
                    targetQty, slug, FormatMinorCreditsCompact(vwap), slipBps / 100.0, FormatMinorCreditsCompact(topPrice), Math.Max(1, clampedLowSlip));
            }

            int safeQty = Math.Max(1, clampedLowSlip);
            return new MarketDepthSlippagePlan
            {
                HasDepth = true,
                GoodSlug = slug,
                Venue = venue,
                TargetHoldQty = targetQty,
                TotalBookQty = totalBookQty,
                FilledQty = filledQty,
                BookExhausted = exhausted,
                TopPriceMinor = topPrice,
                VwapMinor = vwap,
                WorstFillMinor = worstFill,
                TotalCostMinor = totalCost,
                SlippageBps = slipBps,
                LowSlippageQty = clampedLowSlip,
                LiquidityGrade = grade,
                GradeLabel = gradeLabel,
                AdvisoryNote = note,
                RefreshDepthCommand = refCmd,
                SafeBuyQuoteCommand = $"+market/buy {slug} {safeQty}"
            };
        }

        // ── Wave PL: Shipyard Hull Self-Smelt BOM Advisor & Workshop Recipe Throughput (cr/WU) Optimizer ──

        /// <summary>The good's reference price, or null when the catalog has none: no price is better than a made-up one (53a B-076).</summary>
        private static long? RefPriceMinor(string slug) => Ref.HasGood(slug) ? Ref.GoodPrice(slug) : (long?)null;

        private static readonly (string HullId, string Label, int AlloysQty, int PartsQty, int YardWu)[] HullSelfSmeltSpecs = Array.ConvertAll(
            new[]
            {
                ("tv_prospector", "Prospector rig"), ("tv_tender", "Tender rig"), ("tv_wrecker", "Wrecker rig"), ("scout_mk1", "Mk1 scout car"),
                ("line_tank", "Line tank"), ("heavy_mk1", "Mk1 heavy tank"), ("biped_mk1", "Mk1 biped"), ("dray", "Dray carrier")
            },
            hull =>
            {
                var bill = Ref.RecipeOf(hull.Item1);
                return (hull.Item1, hull.Item2, bill.Alloys, bill.Parts, bill.WorkUnits);
            });

        /// <summary>
        /// The asks for <paramref name="slug"/> at this port, cheapest first, each with its units. A ship's rooms have no
        /// exchange, so aboard it is the bulletin's row for the port where the ship is docked.
        /// </summary>
        private static List<PricedUnits> AsksHere(TacSimTradeAndShipState trade, string slug)
        {
            var levels = new List<PricedUnits>();
            if (trade == null) return levels;
            foreach (var row in trade.Listings)
            {
                if (row == null || row.IsWantedBid || row.UnitPriceMinor <= 0L || row.Quantity <= 0) continue;
                if (NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName) == slug)
                    levels.Add(new PricedUnits(row.UnitPriceMinor, row.Quantity));
            }
            levels.Sort((a, b) => a.UnitMinor.CompareTo(b.UnitMinor));
            if (levels.Count > 0) return levels;
            string docked = trade.ActiveVenue.Length > 0 ? string.Empty : NormalizeSpreadPortKey(trade.ShipDockedPort);
            foreach (var q in trade.GetBulletinQuotesForGood(slug) ?? new List<PortBulletinQuote>())
            {
                bool here = q.IsCurrentPort || (docked.Length > 0 && NormalizeSpreadPortKey(q.PortId, q.PortName) == docked);
                if (here && q.BestAskMinor > 0L) levels.Add(new PricedUnits(q.BestAskMinor.Value, q.AskQuantity));
            }
            return levels;
        }

        /// <summary>
        /// What <paramref name="qty"/> units cost, down the asks here, then the other ports' best asks, and past them at
        /// the reference price (53a B-041). Null when the asks fall short and the good has no reference price.
        /// </summary>
        private static long? CostOfAnyNeed(TacSimTradeAndShipState trade, string slug, int qty)
        {
            var book = AsksHere(trade, slug);
            foreach (var port in OtherPortsSelling(trade, slug)) book.Add(port.Ask);
            if (RefPriceMinor(slug) is { } reference) book.Add(new PricedUnits(reference, int.MaxValue));
            long total = PricedUnits.PriceFromBook(book, qty, out int filled);
            return filled >= qty ? total : (long?)null;
        }

        /// <summary><see cref="CostOfAnyNeed"/>, of a good with a reference price.</summary>
        private static long CostOfNeed(TacSimTradeAndShipState trade, string slug, int qty) => CostOfAnyNeed(trade, slug, qty).Value;

        /// <summary>
        /// What each of <paramref name="qty"/> units costs down the cheapest known asks at any port, or null when none is
        /// known (53a B-041).
        /// </summary>
        private static long? SourceUnitMinor(TacSimTradeAndShipState trade, string slug, int qty)
        {
            var book = AsksHere(trade, slug);
            foreach (var port in OtherPortsSelling(trade, slug)) book.Add(port.Ask);
            book.Sort((a, b) => a.UnitMinor.CompareTo(b.UnitMinor));
            long total = PricedUnits.PriceFromBook(book, qty, out int filled);
            return filled > 0 ? TacSimTradeAndShipState.RoundHalfUp(total / (double)filled) : (long?)null;
        }

        /// <summary>
        /// The one bid that pays the most for <paramref name="qty"/> units, here or at another port, else the
        /// catalog's price.
        /// </summary>
        private static (long BidMinor, int BidQty, string PortName, bool IsLive) ResolveGoodBestBidMinorWithRef(TacSimTradeAndShipState trade, string slug, int qty)
        {
            (long BidMinor, int BidQty, string PortName, bool IsLive) best = (Ref.GoodPrice(slug), int.MaxValue, "Reference", false);
            long bestWorth = 0L;
            void Consider(PricedUnits bid, string port)
            {
                long worth = bid.Worth(qty);
                if (worth <= bestWorth) return;
                bestWorth = worth;
                best = (bid.UnitMinor, bid.Quantity, port, true);
            }
            string here = HereName(trade);
            foreach (var level in LocalBidLevels(trade, slug)) Consider(level, here);
            var quotes = trade?.GetBulletinQuotesForGood(slug);
            if (quotes != null)
            {
                foreach (var q in quotes)
                {
                    if (!q.BestBidMinor.HasValue) continue;
                    Consider(
                        new PricedUnits(q.BestBidMinor.Value, q.BidQuantity),
                        !string.IsNullOrWhiteSpace(q.PortName) ? q.PortName.Trim() : (!string.IsNullOrWhiteSpace(q.PortId) ? q.PortId.Trim() : here));
                }
            }
            return best;
        }

        public static HullSelfSmeltPlan BuildHullSelfSmeltAdvisor(TacSimTradeAndShipState trade)
        {
            var plan = new HullSelfSmeltPlan();

            bool oreIsLess = false;
            HullSelfSmeltRow prospRow = null;

            for (int i = 0; i < HullSelfSmeltSpecs.Length; i++)
            {
                var sp = HullSelfSmeltSpecs[i];
                var fittings = Ref.RecipeOf("fittings");
                var alloys = Ref.RecipeOf("structural_alloys");
                var metals = Ref.RecipeOf("metals");
                int Batches(int need, Ref.Recipe recipe) => (need + recipe.OutputQty - 1) / recipe.OutputQty;
                int fitBatches = Batches(sp.PartsQty, fittings);
                int alloyBatches = Batches(sp.AlloysQty + fitBatches * fittings.Alloys, alloys);
                int metalsBatches = Batches(alloyBatches * alloys.Takes("metals"), metals);
                int metalOreT = metalsBatches * metals.Takes("metal_ore");
                int carbonOreT = fitBatches * fittings.CarbonOre;
                int Trips(int tonnes, string ore) => (tonnes + RigHopperTonnes(ore) - 1) / RigHopperTonnes(ore);
                int trips = Trips(metalOreT, "metal_ore") + Trips(carbonOreT, "carbon_ore");
                int worksWu = fitBatches * fittings.WorkUnits + alloyBatches * alloys.WorkUnits + metalsBatches * metals.WorkUnits;
                int allWu = worksWu + sp.YardWu;

                long finishedBom = CostOfNeed(trade, "structural_alloys", sp.AlloysQty) + CostOfNeed(trade, "industrial_parts", sp.PartsQty);
                long rawOreSmelt = CostOfNeed(trade, "metal_ore", metalOreT) + CostOfNeed(trade, "carbon_ore", carbonOreT);

                var row = new HullSelfSmeltRow
                {
                    HullId = sp.HullId,
                    Label = sp.Label,
                    AlloysQty = sp.AlloysQty,
                    PartsQty = sp.PartsQty,
                    YardWu = sp.YardWu,
                    FittingsBatches = fitBatches,
                    AlloyBatches = alloyBatches,
                    MetalsBatches = metalsBatches,
                    MetalOreTonnes = metalOreT,
                    CarbonOreTonnes = carbonOreT,
                    ProspectorTripsToMine = trips,
                    TotalWorksWu = worksWu,
                    TotalAllWu = allWu,
                    BuyFinishedBomMinor = finishedBom,
                    BuyRawOreSmeltMinor = rawOreSmelt,
                    YardQuoteCommand = $"+yard/quote {sp.HullId}",
                    SmeltMetalsCommand = $"+works/quote metals {metalsBatches}"
                };
                plan.Rows.Add(row);
                // Ore that costs as much as the finished goods loses before any fee.
                if (rawOreSmelt < finishedBom) oreIsLess = true;
                if (sp.HullId == "tv_prospector") prospRow = row;
            }

            plan.BestProspectorRow = prospRow;
            plan.Status = oreIsLess ? "ask_fee" : "buy_finished";
            plan.StatusLabel = oreIsLess ? "Quote Works Fee" : "Buy Finished BOM";
            plan.AdvisoryNote = (oreIsLess && prospRow != null)
                ? $"Self-smelting a {prospRow.Label} takes {prospRow.ProspectorTripsToMine} rig trips: {prospRow.MetalOreTonnes}t metal + {prospRow.CarbonOreTonnes}t carbon ore, {FormatMinorCreditsCompact(prospRow.BuyRawOreSmeltMinor)} {BeforeWorksFee} on {prospRow.TotalWorksWu} WU. The finished goods cost {FormatMinorCreditsCompact(prospRow.BuyFinishedBomMinor)}."
                : "Finished alloys and industrial parts currently trade below raw ore smelting cost — buy finished BOM directly.";
            return plan;
        }

        /// <summary>All the works recipes that make a good, and no part.</summary>
        private static readonly (string RecipeId, string Label, string Category, int Wu, (string Good, int Qty)[] Inputs, string OutGood, int OutQty)[] WorksThroughputSpecs = Array.ConvertAll(
            Array.FindAll(WorksCatalog, entry => entry.Category == IndustryCatalogCategory.Refining || entry.Category == IndustryCatalogCategory.Munitions),
            entry =>
            {
                var recipe = Ref.RecipeOf(entry.Id);
                string category = entry.Category == IndustryCatalogCategory.Munitions ? "ordnance" : "refining";
                return (recipe.Id, recipe.Label, category, recipe.WorkUnits, recipe.Inputs, recipe.Output, recipe.OutputQty);
            });

        public static WorkshopThroughputPlan BuildWorkshopThroughputOptimizer(TacSimTradeAndShipState trade)
        {
            var plan = new WorkshopThroughputPlan();
            var onHand = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (!string.IsNullOrEmpty(s) && c.Quantity > 0)
                        onHand[s] = onHand.TryGetValue(s, out int p) ? p + c.Quantity : c.Quantity;
                }
            }
            if (trade?.PortLockerItems != null)
            {
                for (int i = 0; i < trade.PortLockerItems.Count; i++)
                {
                    var c = trade.PortLockerItems[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (!string.IsNullOrEmpty(s) && c.Quantity > 0)
                        onHand[s] = onHand.TryGetValue(s, out int p) ? p + c.Quantity : c.Quantity;
                }
            }

            for (int i = 0; i < WorksThroughputSpecs.Length; i++)
            {
                var sp = WorksThroughputSpecs[i];
                long inCost = 0L;
                int craftable = int.MaxValue;
                for (int j = 0; j < sp.Inputs.Length; j++)
                {
                    var ing = sp.Inputs[j];
                    inCost += CostOfNeed(trade, ing.Good, ing.Qty);
                    int have = onHand.TryGetValue(ing.Good, out int h) ? h : 0;
                    craftable = Math.Min(craftable, have / Math.Max(1, ing.Qty));
                }
                if (craftable == int.MaxValue) craftable = 0;
                var outBid = ResolveGoodBestBidMinorWithRef(trade, sp.OutGood, sp.OutQty);
                long outVal = outBid.BidMinor * Math.Min(sp.OutQty, outBid.BidQty);
                long netMargin = outVal - inCost;
                long perWu = TacSimTradeAndShipState.RoundHalfUp((double)netMargin / Math.Max(1, sp.Wu));
                int qBatches = Math.Max(1, craftable);

                plan.Rows.Add(new WorkshopThroughputRow
                {
                    RecipeId = sp.RecipeId,
                    Label = sp.Label,
                    Category = sp.Category,
                    WorkUnits = sp.Wu,
                    OutputGood = sp.OutGood,
                    OutputQty = sp.OutQty,
                    InputCostMinor = inCost,
                    OutputValueMinor = outVal,
                    NetMarginMinor = netMargin,
                    NetMinorPerWorkUnit = perWu,
                    StowedCraftableBatches = craftable,
                    BestOutputPortName = outBid.PortName,
                    IsLiveOutputBid = outBid.IsLive,
                    QuoteCommand = $"+works/quote {sp.RecipeId} {qBatches}"
                });
            }

            plan.Rows.Sort((a, b) =>
            {
                int cmp = b.NetMinorPerWorkUnit.CompareTo(a.NetMinorPerWorkUnit);
                if (cmp != 0) return cmp;
                cmp = b.NetMarginMinor.CompareTo(a.NetMarginMinor);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.RecipeId, b.RecipeId);
            });

            int profCnt = 0;
            WorkshopThroughputRow topRec = null;
            WorkshopThroughputRow topCraft = null;
            for (int i = 0; i < plan.Rows.Count; i++)
            {
                var r = plan.Rows[i];
                if (r.NetMarginMinor > 0L)
                {
                    profCnt++;
                    if (topRec == null) topRec = r;
                    if (topCraft == null && r.StowedCraftableBatches > 0) topCraft = r;
                }
            }
            plan.AboveInputCount = profCnt;
            plan.TopRecipe = topRec;
            plan.TopCraftableNow = topCraft;

            if (topCraft != null)
            {
                plan.Status = "inputs_ready";
                plan.StatusLabel = $"{topCraft.RecipeId} ({FormatMinorCreditsCompact(topCraft.NetMinorPerWorkUnit)}/WU {BeforeWorksFee})";
                plan.AdvisoryNote = $"Highest on-hand slot yield: {topCraft.Label} ({topCraft.StowedCraftableBatches} batch(es) ready): {FormatMinorCreditsCompact(topCraft.NetMarginMinor)}/batch, {FormatMinorCreditsCompact(topCraft.NetMinorPerWorkUnit)}/WU {BeforeWorksFee}. The quote has the fee.";
            }
            else if (topRec != null)
            {
                plan.Status = "buy_inputs";
                plan.StatusLabel = $"Top {topRec.RecipeId} ({FormatMinorCreditsCompact(topRec.NetMinorPerWorkUnit)}/WU {BeforeWorksFee})";
                plan.AdvisoryNote = $"Best workshop cr/WU: {topRec.Label} ({FormatMinorCreditsCompact(topRec.NetMarginMinor)}/batch across {topRec.WorkUnits} WU = {FormatMinorCreditsCompact(topRec.NetMinorPerWorkUnit)}/WU {BeforeWorksFee}; output @ {topRec.BestOutputPortName}). The quote has the fee.";
            }
            else
            {
                plan.Status = "below_input_cost";
                plan.StatusLabel = "Negative Margins";
                plan.AdvisoryNote = "No Works recipes show positive spread over current input costs — hold ore or check another port.";
            }
            return plan;
        }

        // ── Wave PM: 16-Part Refit Module Craft-vs-Buy Advisor & Multi-Port Fuel Bunkering Economics ──

        private static readonly (string RecipeId, string Label, string Family, int Wu, (string Good, int Qty)[] Inputs, string OutPart, int OutQty, long RetailRefMinor, bool HasBuyback)[] ModuleCraftSpecs = Array.ConvertAll(
            new[]
            {
                ("mount_105", "105mm cannon"), ("mount_30", "30mm autocannon"), ("mount_laser", "Mk1 laser"), ("rack_lr", "LR missile rack"),
                ("mount_mg", "Coax MG"), ("sight_visual", "Visual sight"), ("sight_thermal", "Thermal sight"), ("pod_ecm", "ECM pod"),
                ("pod_eccm", "ECCM pod"), ("plant_light", "Light plant"), ("plant_vehicle", "Vehicle plant"), ("plant_walker", "Walker plant"),
                ("plant_hauler", "Hauler plant"), ("module_doctrine", "Doctrine core"), ("module_line", "Line core"), ("module_command", "Command core")
            },
            module =>
            {
                var recipe = Ref.RecipeOf(module.Item1);
                string label = recipe.OutputQty > 1 ? $"{module.Item2} (x{recipe.OutputQty})" : module.Item2;
                return (recipe.Id, label, recipe.Output.Split('.')[2], recipe.WorkUnits, recipe.Inputs, recipe.Output, recipe.OutputQty, recipe.PartPrice, recipe.PartBuyback > 0L);
            });

        public static ModuleCraftVsBuyPlan BuildModuleCraftVsBuyAdvisor(TacSimTradeAndShipState trade)
        {
            var plan = new ModuleCraftVsBuyPlan();
            var onHand = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (!string.IsNullOrEmpty(s) && c.Quantity > 0)
                        onHand[s] = onHand.TryGetValue(s, out int p) ? p + c.Quantity : c.Quantity;
                }
            }
            if (trade?.PortLockerItems != null)
            {
                for (int i = 0; i < trade.PortLockerItems.Count; i++)
                {
                    var c = trade.PortLockerItems[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (!string.IsNullOrEmpty(s) && c.Quantity > 0)
                        onHand[s] = onHand.TryGetValue(s, out int p) ? p + c.Quantity : c.Quantity;
                }
            }

            for (int i = 0; i < ModuleCraftSpecs.Length; i++)
            {
                var sp = ModuleCraftSpecs[i];
                long inCost = 0L;
                int craftable = int.MaxValue;
                for (int j = 0; j < sp.Inputs.Length; j++)
                {
                    var ing = sp.Inputs[j];
                    inCost += CostOfNeed(trade, ing.Good, ing.Qty);
                    int have = onHand.TryGetValue(ing.Good, out int h) ? h : 0;
                    craftable = Math.Min(craftable, have / Math.Max(1, ing.Qty));
                }
                if (craftable == int.MaxValue) craftable = 0;

                long unitCraft = TacSimTradeAndShipState.RoundHalfUp((double)inCost / Math.Max(1, sp.OutQty));
                long retail = sp.RetailRefMinor;
                // No port buys a core module.
                long buyback = 0L;
                int sellable = 0;
                bool bidHere = false;
                long batchSale = sp.HasBuyback
                    ? PortPartSaleMinor(trade, sp.OutPart, TacSimTradeAndShipState.RoundHalfUp(retail * 0.6), sp.OutQty, out buyback, out sellable, out bidHere)
                    : 0L;
                long batchRetailMargin = retail * sp.OutQty - inCost;
                long batchBuybackMargin = batchSale - inCost;
                long perWu = TacSimTradeAndShipState.RoundHalfUp((double)batchBuybackMargin / Math.Max(1, sp.Wu));

                plan.Rows.Add(new ModuleCraftVsBuyRow
                {
                    RecipeId = sp.RecipeId,
                    Label = sp.Label,
                    Family = sp.Family,
                    WorkUnits = sp.Wu,
                    OutputPartId = sp.OutPart,
                    OutputQty = sp.OutQty,
                    InputCostMinor = inCost,
                    UnitCraftCostMinor = unitCraft,
                    RetailPartValueMinor = retail,
                    DockmasterBuybackUnitMinor = buyback,
                    SellableQty = sellable,
                    BidHere = bidHere,
                    BatchRetailMarginMinor = batchRetailMargin,
                    BatchBuybackMarginMinor = batchBuybackMargin,
                    MarginPerWuMinor = perWu,
                    StowedCraftableBatches = craftable,
                    QuoteCommand = $"+works/quote {sp.RecipeId} 1"
                });
            }

            plan.Rows.Sort((a, b) =>
            {
                int cmp = b.MarginPerWuMinor.CompareTo(a.MarginPerWuMinor);
                if (cmp != 0) return cmp;
                return b.BatchBuybackMarginMinor.CompareTo(a.BatchBuybackMarginMinor);
            });

            int profCnt = 0;
            ModuleCraftVsBuyRow topMod = null;
            ModuleCraftVsBuyRow topCraft = null;
            for (int i = 0; i < plan.Rows.Count; i++)
            {
                var r = plan.Rows[i];
                if (r.BatchBuybackMarginMinor > 0L)
                {
                    profCnt++;
                    if (topMod == null) topMod = r;
                    if (topCraft == null && r.StowedCraftableBatches > 0) topCraft = r;
                }
            }
            plan.AboveInputCount = profCnt;
            plan.TopBuybackModule = topMod;
            plan.TopCraftableNow = topCraft;

            string Sells(ModuleCraftVsBuyRow r) => !r.BidHere
                ? $"The Dockmasters at Ceres and Stickney each buy up to {PartBuybackCap}, then 1 an IC day."
                : $"The Dockmaster buys {r.SellableQty} of {r.OutputQty} now{(r.SellableQty < r.OutputQty ? ", then 1 an IC day" : string.Empty)}.";

            if (topCraft != null)
            {
                plan.Status = "inputs_ready";
                plan.StatusLabel = $"{topCraft.RecipeId} ({FormatMinorCreditsCompact(topCraft.MarginPerWuMinor)}/WU {BeforeWorksFee})";
                plan.AdvisoryNote = $"The inputs of {topCraft.Label} are here: {FormatMinorCreditsCompact(topCraft.InputCostMinor)} -> Dockmaster floor {FormatMinorCreditsCompact(topCraft.BatchBuybackMarginMinor + topCraft.InputCostMinor)}, a difference of {FormatMinorCreditsCompact(topCraft.BatchBuybackMarginMinor)} {BeforeWorksFee}. {Sells(topCraft)} The quote has the fee.";
            }
            else if (topMod != null)
            {
                plan.Status = "buy_inputs";
                plan.StatusLabel = $"Top {topMod.RecipeId} ({FormatMinorCreditsCompact(topMod.MarginPerWuMinor)}/WU {BeforeWorksFee})";
                plan.AdvisoryNote = $"Highest-yield refit part: {topMod.Label} ({FormatMinorCreditsCompact(topMod.UnitCraftCostMinor)}/ea of inputs vs {FormatMinorCreditsCompact(topMod.RetailPartValueMinor)} retail, {FormatMinorCreditsCompact(topMod.MarginPerWuMinor)}/WU at Dockmaster floor {BeforeWorksFee}). {Sells(topMod)} The quote has the fee.";
            }
            else
            {
                plan.Status = "none";
                plan.StatusLabel = "No Margin";
                plan.AdvisoryNote = "Check raw materials to craft weapon, sensor, plant, or core refit modules.";
            }
            return plan;
        }

        /// <summary>
        /// What one `+market/buy` gets of <paramref name="qty"/> units: it takes one seller, the cheapest that has the whole
        /// amount (`crates/mush-market/src/buy.rs`), so it can ask for no more than one of them has. Null when nobody sells it.
        /// </summary>
        private static PricedUnits? OneSellerBuy(List<PricedUnits> asks, int qty)
        {
            if (asks.Count == 0) return null;
            int most = 0;
            foreach (var ask in asks) most = Math.Max(most, Math.Min(qty, ask.Quantity));
            return new PricedUnits(asks.Find(ask => ask.Quantity >= most).UnitMinor, most);
        }

        public static FuelBunkeringPlan BuildFuelBunkeringAdvisor(TacSimTradeAndShipState trade)
        {
            if (trade != null && trade.HasNoShip)
            {
                return new FuelBunkeringPlan
                {
                    FuelMaxT = 0,
                    StoresMaxDays = 0,
                    Verdict = "no_ship",
                    VerdictLabel = "No Ship Here",
                    AdvisoryNote = "No ship of yours is here, so there is no tank to fill."
                };
            }
            int fuelMaxT = (trade != null && trade.TankLimitTonnes > 0) ? trade.TankLimitTonnes : Ref.HullTonnes("dray", "propellant_kg");
            int fuelCurT = trade != null ? Math.Max(0, Math.Min(fuelMaxT, trade.TankTonnes)) : 0;
            int fuelMissT = Math.Max(0, fuelMaxT - fuelCurT);

            int storesMax = (trade != null && trade.StoresLimitCrewDays > 0) ? trade.StoresLimitCrewDays : Ref.LockerCrewDays("dray");
            int storesCur = trade != null ? Math.Max(0, Math.Min(storesMax, trade.StoresCrewDays)) : 0;
            int storesMiss = Math.Max(0, storesMax - storesCur);

            // Null means that there is no price to weigh and nothing to order (53a B-075). At an exchange nobody sells it;
            // aboard, the exchange is not read.
            var fuelAsks = AsksHere(trade, "propellant");
            var storesAsks = AsksHere(trade, "provisions");
            var fuelBuy = OneSellerBuy(fuelAsks, fuelMissT);
            var storesBuy = OneSellerBuy(storesAsks, storesMiss);
            long? fuelHere = fuelBuy?.UnitMinor;
            PricedUnits.PriceFromBook(fuelAsks, fuelMissT, out int fuelOnSaleT);
            bool atExchange = !string.IsNullOrEmpty(trade?.ActiveVenue);
            const string notRead = "The prices here are not read: only a port's exchange shows them.";
            var fuelElsewhere = OtherPortsSelling(trade, "propellant");
            var cheaper = fuelElsewhere.Find(port => port.Ask.Quantity >= fuelMissT && port.Ask.UnitMinor < fuelHere);
            int markupPct = cheaper != null
                ? TacSimTradeAndShipState.RoundHalfUpInt(((fuelHere.Value - cheaper.Ask.UnitMinor) * 100.0) / cheaper.Ask.UnitMinor)
                : 0;
            long savings = cheaper != null ? fuelMissT * (fuelHere.Value - cheaper.Ask.UnitMinor) : 0L;

            string NotHere(string words, PortAsk port, string unit) =>
                words + (port != null
                    ? $" {port.PortName} asks {FormatMinorCreditsCompact(port.Ask.UnitMinor)}/{unit}."
                    : " No bulletin names a port that sells it.");
            string storesNote = storesMiss == 0
                ? string.Empty
                : (storesBuy is { } stores
                    ? $"Stores need {storesMiss} crew-days ({FormatMinorCreditsCompact(stores.Quantity * stores.UnitMinor)}{(stores.Quantity < storesMiss ? $" for {stores.Quantity}, {(atExchange ? "the most that one seller here has" : "all that the bulletin prices here")}" : string.Empty)})."
                    : (atExchange
                        ? NotHere("No stores are sold here.", WhereSold(trade, OtherPortsSelling(trade, "provisions")), "day")
                        : notRead));

            string verdict;
            string verdictLabel;
            string fuelNote;
            int buyFuelQty = fuelBuy?.Quantity ?? 0;
            string orderT = $"{buyFuelQty}t ({FormatMinorCreditsCompact(buyFuelQty * (fuelHere ?? 0L))}{(buyFuelQty < fuelOnSaleT ? ", the most that one seller here has" : string.Empty)})";
            var fuelPort = cheaper;
            int transitMinT = Math.Min(fuelMissT, Math.Min(20, (int)Math.Ceiling(fuelMaxT * 0.25)));
            if (fuelMissT == 0)
            {
                fuelPort = null;
                verdict = storesMiss == 0 ? "tanks_full" : "stores_short";
                verdictLabel = storesMiss == 0 ? "Tanks Full (100%)" : "Tank Full, Stores Short";
                fuelNote = $"The tank is full ({fuelCurT}/{fuelMaxT}t){(storesMiss == 0 ? $", and so are the stores ({storesCur}/{storesMax}d)" : string.Empty)}.";
            }
            else if (!fuelHere.HasValue && !atExchange)
            {
                verdict = "not_read";
                verdictLabel = "Prices Not Read";
                fuelNote = notRead;
            }
            else if (!fuelHere.HasValue)
            {
                fuelPort = WhereSold(trade, fuelElsewhere);
                verdict = "not_sold_here";
                verdictLabel = "No Fuel Here";
                fuelNote = NotHere("No fuel is sold here.", fuelPort, "t");
            }
            else if (markupPct > 25 && fuelOnSaleT >= transitMinT && CorridorVenueWordSet.Contains(cheaper.PortId))
            {
                verdict = "buy_minimum_only";
                verdictLabel = $"Markup +{markupPct}% — Buy Min";
                buyFuelQty = Math.Min(buyFuelQty, transitMinT);
                fuelNote = $"Local fuel ({FormatMinorCreditsCompact(fuelHere.Value)}/t) is +{markupPct}% above {cheaper.PortName} ({FormatMinorCreditsCompact(cheaper.Ask.UnitMinor)}/t) — buy {buyFuelQty}t transit minimum here and save {FormatMinorCreditsCompact(savings)} bunkering at {cheaper.PortName}.";
            }
            else if (fuelOnSaleT < fuelMissT && !atExchange)
            {
                // The bulletin counts only the units at its best price, so what else is on sale here is not known (53a B-041).
                verdict = "not_read";
                verdictLabel = $"Bulletin: {fuelOnSaleT}t at {FormatMinorCreditsCompact(fuelHere.Value)}/t";
                fuelNote = $"The bulletin has {fuelOnSaleT}t here at {FormatMinorCreditsCompact(fuelHere.Value)}/t, its best price. What dearer sellers have is not read.";
            }
            else if (fuelOnSaleT < fuelMissT)
            {
                fuelPort = cheaper ?? WhereSold(trade, fuelElsewhere);
                verdict = "part_here";
                verdictLabel = $"Only {fuelOnSaleT}t Here";
                fuelNote = NotHere($"Of the {fuelMissT}t missing, only {fuelOnSaleT}t is sold here. One order takes {orderT}.", fuelPort, "t");
            }
            else if (markupPct <= 10)
            {
                verdict = "bunker_now";
                verdictLabel = "Bunker Full Here";
                fuelNote = $"Cheap local propellant ({FormatMinorCreditsCompact(fuelHere.Value)}/t) — top up {(buyFuelQty < fuelMissT ? string.Empty : "all ")}{orderT} before sailing.";
            }
            else
            {
                verdict = "fair_local";
                verdictLabel = "Fair Fuel Price";
                fuelNote = $"Local propellant {FormatMinorCreditsCompact(fuelHere.Value)}/t (+{markupPct}% vs {cheaper.PortName}) — fill {orderT}.";
            }

            string buyFuel = buyFuelQty > 0 ? $"+market/buy propellant {buyFuelQty}" : string.Empty;
            string buyStores = storesBuy?.Quantity > 0 ? $"+market/buy provisions {storesBuy.Value.Quantity}" : string.Empty;
            var notes = new List<string> { fuelNote };
            if (storesNote.Length > 0 && storesNote != fuelNote) notes.Add(storesNote);
            if (!atExchange && buyFuel.Length + buyStores.Length > 0) notes.Add("The exchange that sells it is ashore.");
            return new FuelBunkeringPlan
            {
                FuelCurrentT = fuelCurT,
                FuelMaxT = fuelMaxT,
                FuelMissingT = fuelMissT,
                StoresCurrentDays = storesCur,
                StoresMaxDays = storesMax,
                StoresMissingDays = storesMiss,
                LocalFuelMarkupPct = markupPct,
                FuelFillSavingsMinor = savings,
                Verdict = verdict,
                VerdictLabel = verdictLabel,
                AdvisoryNote = string.Join(" ", notes),
                BuyFuelCommand = atExchange ? buyFuel : string.Empty,
                BuyStoresCommand = atExchange ? buyStores : string.Empty,
                PlanCheapestFuelPortCommand = PlanTo(trade, fuelPort?.PortId)
            };
        }

        private sealed class PortAsk
        {
            public string PortId;
            public string PortName;
            public PricedUnits Ask;
        }

        /// <summary>The other ports whose bulletin has <paramref name="slug"/> on offer, the cheapest first.</summary>
        private static List<PortAsk> OtherPortsSelling(TacSimTradeAndShipState trade, string slug)
        {
            string here = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            var ports = new List<PortAsk>();
            foreach (var q in trade?.GetBulletinQuotesForGood(slug) ?? new List<PortBulletinQuote>())
            {
                string portId = NormalizeSpreadPortKey(q.PortId, q.PortName);
                if (q.IsCurrentPort || !(q.BestAskMinor > 0L) || portId == here) continue;
                ports.Add(new PortAsk { PortId = portId, PortName = (string.IsNullOrWhiteSpace(q.PortName) ? q.PortId : q.PortName).Trim(), Ask = new PricedUnits(q.BestAskMinor.Value, q.AskQuantity) });
            }
            ports.Sort((a, b) => a.Ask.UnitMinor.CompareTo(b.Ask.UnitMinor));
            return ports;
        }

        /// <summary>Where to buy what is not sold here: one passage away before further off.</summary>
        private static PortAsk WhereSold(TacSimTradeAndShipState trade, List<PortAsk> ports) =>
            ports.Find(port => trade.ClearsFor(port.PortId)) ?? (ports.Count > 0 ? ports[0] : null);

        // ── Wave PN: Prospector Battery Endurance & Pocket Richness ROI Planner + Relay Entanglement Manufacturing Advisor ──

        /// <summary>The Prospector's battery, drill and mast. A reserve of the charge is for the way home and is never spent.</summary>
        public static readonly int RigBatteryCapacityCu = Ref.Int("tools", "battery", "capacity_cu");
        public static readonly int RigBatteryReserveCu = RigBatteryCapacityCu / 1000 * Ref.Int("tools", "battery", "reserve_permille");
        public static readonly int RigBatteryUsableCu = RigBatteryCapacityCu - RigBatteryReserveCu;
        public static readonly int RigBayRechargeCuPerIcHr = Ref.Int("tools", "battery", "bay_recharge_cu_per_ic_hour");
        /// <summary>A kilometer is 100 cells, and regolith costs half as much again as the nominal cell.</summary>
        public static readonly int RigDriveRegolithCuPerKm = Ref.Int("tools", "battery", "drive_cu_per_nominal_cell") * 150;
        public static readonly int RigDrillCycleCu = Ref.Int("tools", "drill", "energy_cu");
        public static readonly int RigDrillCycleIcMins = Ref.Int("tools", "drill", "cycle_s") / 60;
        public static readonly int RigSoundCu = Ref.Int("tools", "mast", "sound_cu");

        private static readonly (string Slug, string Family, int HopperCapT)[] RigEnduranceOres = Array.ConvertAll(
            new[] { ("strategic_ore", "strategic"), ("metal_ore", "metal"), ("carbon_ore", "carbon"), ("ice_ore", "ice") },
            ore => (ore.Item1, ore.Item2, RigHopperTonnes(ore.Item1)));

        private static readonly (string Grade, int YieldT)[] RigRichnessYields = Array.ConvertAll(
            new[] { "rich", "fair", "lean" }, grade => (grade, Ref.Int("tools", "drill", "yield_t", grade)));

        public static RigBatteryEndurancePlan BuildRigBatteryEndurancePlanner(
            TacSimTradeAndShipState trade,
            int rigSlot = 1)
        {
            int safeSlot = Math.Max(1, Math.Min(4, rigSlot));
            var plan = new RigBatteryEndurancePlan
            {
                QuietSoundPreviewCommand = $"+tv/{safeSlot} sound quiet"
            };

            for (int oi = 0; oi < RigEnduranceOres.Length; oi++)
            {
                var ore = RigEnduranceOres[oi];
                var bidInfo = ResolveGoodBestBidMinorWithRef(trade, ore.Slug, ore.HopperCapT);
                for (int ri = 0; ri < RigRichnessYields.Length; ri++)
                {
                    var r = RigRichnessYields[ri];
                    int cycles = (ore.HopperCapT + r.YieldT - 1) / r.YieldT;
                    int drillCu = cycles * RigDrillCycleCu;
                    int drillMins = cycles * RigDrillCycleIcMins;
                    int rechMins = TacSimTradeAndShipState.RoundHalfUpInt((drillCu * 60.0) / RigBayRechargeCuPerIcHr);
                    int driveBudget = Math.Max(0, RigBatteryUsableCu - drillCu - RigSoundCu);
                    int maxKm = driveBudget / (2 * RigDriveRegolithCuPerKm);
                    long rev = Math.Min(ore.HopperCapT, bidInfo.BidQty) * bidInfo.BidMinor;
                    int totalMins = Math.Max(1, drillMins + rechMins);
                    long crPerHr = TacSimTradeAndShipState.RoundHalfUp((rev * 60.0) / totalMins);
                    int prevCycles = Math.Max(1, Math.Min(8, cycles));

                    plan.Rows.Add(new RigBatteryEnduranceRow
                    {
                        OreSlug = ore.Slug,
                        OreFamily = ore.Family,
                        Richness = r.Grade,
                        YieldPerCycleT = r.YieldT,
                        HopperCapT = ore.HopperCapT,
                        CyclesToFill = cycles,
                        DrillEnergyCu = drillCu,
                        DrillIcMinutes = drillMins,
                        BayRechargeIcMinutes = rechMins,
                        MaxSafeOneWayKm = maxKm,
                        BestOreBidMinor = bidInfo.BidMinor,
                        HopperRevenueMinor = rev,
                        CreditsPerIcHourMinor = crPerHr,
                        MinePreviewCommand = $"+tv/{safeSlot} mine {ore.Family} {prevCycles}"
                    });
                }
            }

            plan.Rows.Sort((a, b) =>
            {
                int cmp = b.CreditsPerIcHourMinor.CompareTo(a.CreditsPerIcHourMinor);
                if (cmp != 0) return cmp;
                return b.HopperRevenueMinor.CompareTo(a.HopperRevenueMinor);
            });

            for (int i = 0; i < plan.Rows.Count; i++)
            {
                var row = plan.Rows[i];
                if (row.Richness == "rich" && plan.BestRichProfile == null) plan.BestRichProfile = row;
                if (row.Richness == "fair" && plan.BestFairProfile == null) plan.BestFairProfile = row;
                if (row.Richness == "lean" && plan.BestLeanProfile == null) plan.BestLeanProfile = row;
            }

            plan.RichVsLeanSpeedupPct = (plan.BestRichProfile != null && plan.BestLeanProfile != null && plan.BestLeanProfile.CreditsPerIcHourMinor > 0L)
                ? TacSimTradeAndShipState.RoundHalfUpInt((plan.BestRichProfile.CreditsPerIcHourMinor * 100.0) / plan.BestLeanProfile.CreditsPerIcHourMinor)
                : 300;

            var top = plan.BestRichProfile ?? plan.Rows[0];
            plan.Status = "ready";
            plan.StatusLabel = $"{top.OreSlug} Rich ({FormatMinorCreditsCompact(top.CreditsPerIcHourMinor)}/h)";
            plan.AdvisoryNote = string.Format(CultureInfo.InvariantCulture,
                "Rich {0} fills {1}t in {2} cycles ({3}k cu, max {4} km safe radius) earning {5}/IC hr ({6:0.0}x Lean rate).",
                top.OreSlug, top.HopperCapT, top.CyclesToFill, top.DrillEnergyCu / 1000, top.MaxSafeOneWayKm,
                FormatMinorCreditsCompact(top.CreditsPerIcHourMinor), plan.RichVsLeanSpeedupPct / 100.0);
            plan.BestMinePreviewCommand = top.MinePreviewCommand;
            return plan;
        }

        /// <summary>The two stages of an entangled pair: a blank, and the pair that a foundry makes of it.</summary>
        private static readonly Ref.Recipe RelayBlank = Ref.RecipeOf("relay_blank");
        private static readonly Ref.Recipe RelayPair = Ref.RecipeOf("private_pair");
        private static readonly int RelayChainWorkUnits = RelayBlank.WorkUnits + RelayPair.WorkUnits;

        /// <summary>The inputs of a relay blank, and of an entangled pair from its start.</summary>
        private static (long AlloysAsk, long BoardsAsk, long BlankInput, long PairInput) RelayInputCosts(TacSimTradeAndShipState trade)
        {
            long Boards(int qty) => CostOfNeed(trade, "instrument_boards", qty);
            long alloys = CostOfNeed(trade, "structural_alloys", RelayBlank.Alloys);
            // The second stage's boards are bought after the first's.
            return (CostOfNeed(trade, "structural_alloys", 1), Boards(1), alloys + Boards(RelayBlank.Boards), alloys + Boards(RelayBlank.Boards + RelayPair.Boards));
        }

        public static RelayManufacturingPlan BuildRelayManufacturingAdvisor(TacSimTradeAndShipState trade)
        {
            var (alloysAsk, boardsAsk, blankIn, pairChainIn) = RelayInputCosts(trade);
            long blankMarket = ResolveGoodBestBidMinorWithRef(trade, "relay_blank", 1).BidMinor;

            long blankMargin = blankMarket - blankIn;
            long perWu = TacSimTradeAndShipState.RoundHalfUp(blankMargin / (double)RelayBlank.WorkUnits);

            var onHand = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (!string.IsNullOrEmpty(s) && c.Quantity > 0)
                        onHand[s] = onHand.TryGetValue(s, out int p) ? p + c.Quantity : c.Quantity;
                }
            }
            if (trade?.PortLockerItems != null)
            {
                for (int i = 0; i < trade.PortLockerItems.Count; i++)
                {
                    var c = trade.PortLockerItems[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (!string.IsNullOrEmpty(s) && c.Quantity > 0)
                        onHand[s] = onHand.TryGetValue(s, out int p) ? p + c.Quantity : c.Quantity;
                }
            }

            int stAlloys = onHand.TryGetValue("structural_alloys", out int a) ? a : 0;
            int stBoards = onHand.TryGetValue("instrument_boards", out int b) ? b : 0;
            int stBlanks = onHand.TryGetValue("relay_blank", out int bl) ? bl : 0;
            int craftBlanks = Math.Min(stAlloys / RelayBlank.Alloys, stBoards / RelayBlank.Boards);
            int craftPairs = Math.Min(stBlanks, stBoards / RelayPair.Boards);

            string status = "buy_inputs";
            string statusLabel = $"Blank {FormatMinorCreditsCompact(blankMargin)} {BeforeWorksFee}";
            string note = $"Relay blank BOM: {RelayBlank.Alloys} alloys + {RelayBlank.Boards} board = {FormatMinorCreditsCompact(blankIn)} vs {FormatMinorCreditsCompact(blankMarket)} market ({FormatMinorCreditsCompact(perWu)}/WU {BeforeWorksFee}); the inputs of a full entangled pair chain cost {FormatMinorCreditsCompact(pairChainIn)} ({RelayChainWorkUnits} WU).";

            if (blankMargin <= 0L)
            {
                status = "negative_spread";
                statusLabel = "Negative Blank Spread";
                note = $"Relay blank inputs ({FormatMinorCreditsCompact(blankIn)}) exceed blank price ({FormatMinorCreditsCompact(blankMarket)}) — source cheaper boards/alloys before submitting @wo/draft.";
            }
            else if (craftBlanks > 0 || craftPairs > 0)
            {
                status = "ready_to_craft";
                statusLabel = craftPairs > 0 ? $"{craftPairs} Pair(s) Ready" : $"{craftBlanks} Blank(s) Ready";
                note = $"Stowed stock covers {craftBlanks} relay blank(s) and {craftPairs} entangled pair(s) ({FormatMinorCreditsCompact(blankMargin)}/blank {BeforeWorksFee}) — check entanglement facilities via @facility/list.";
            }

            return new RelayManufacturingPlan
            {
                AlloysAskMinor = alloysAsk,
                BoardsAskMinor = boardsAsk,
                RelayBlankMarketMinor = blankMarket,
                BlankCraftInputMinor = blankIn,
                BlankCraftMarginMinor = blankMargin,
                BlankMarginPerWuMinor = perWu,
                PairTotalChainInputMinor = pairChainIn,
                StowedAlloysQty = stAlloys,
                StowedBoardsQty = stBoards,
                StowedBlanksQty = stBlanks,
                CraftableBlanksNow = craftBlanks,
                CraftablePairsNow = craftPairs,
                Status = status,
                StatusLabel = statusLabel,
                AdvisoryNote = note
            };
        }

        // ── Wave PO: Rig Lease vs Shipyard Build Break-Even Advisor & Instant Bid vs Personal Ask Net Proceeds Calculator ──

        private static readonly (string HullId, string Label, string LeaseWord, long LeaseFeeMinor, long DepositMinor, int AlloysQty, int PartsQty)[] LeasableRigSpecs = Array.ConvertAll(
            new[] { ("prospector", "Prospector rig"), ("tender", "Tender rig"), ("wrecker", "Wrecker rig"), ("escort", "Escort rig") },
            rig =>
            {
                var lease = Ref.Lease(rig.Item1);
                var bill = Ref.RecipeOf(lease["unit"].AsString());
                string word = rig.Item1 == "prospector" ? string.Empty : rig.Item1;
                return (bill.Id, rig.Item2, word, lease["fee_minor"].AsLong(), lease["deposit_minor"].AsLong(), bill.Alloys, bill.Parts);
            });

        public static RigLeaseVsBuildPlan BuildRigLeaseVsBuildAdvisor(TacSimTradeAndShipState trade)
        {
            var plan = new RigLeaseVsBuildPlan();
            RigLeaseVsBuildRow prosp = null;

            for (int i = 0; i < LeasableRigSpecs.Length; i++)
            {
                var sp = LeasableRigSpecs[i];
                long upfront = sp.LeaseFeeMinor + sp.DepositMinor;
                long finishedBom = CostOfNeed(trade, "structural_alloys", sp.AlloysQty) + CostOfNeed(trade, "industrial_parts", sp.PartsQty);
                var row = new RigLeaseVsBuildRow
                {
                    HullId = sp.HullId,
                    Label = sp.Label,
                    LeaseFeeMinor = sp.LeaseFeeMinor,
                    DepositMinor = sp.DepositMinor,
                    LeaseUpfrontCashMinor = upfront,
                    BuildFinishedBomMinor = finishedBom,
                    LeasePreviewCommand = string.IsNullOrEmpty(sp.LeaseWord) ? "+tv/lease" : $"+tv/lease {sp.LeaseWord}",
                    YardQuoteCommand = $"+yard/quote {sp.HullId}"
                };
                plan.Rows.Add(row);
                if (sp.HullId == "tv_prospector") prosp = row;
            }

            plan.ProspectorRow = prosp;
            plan.StatusLabel = "Compare Both Quotes";
            plan.AdvisoryNote = prosp != null
                ? $"Leasing a {prosp.Label} takes {FormatMinorCreditsCompact(prosp.LeaseUpfrontCashMinor)}, of which {FormatMinorCreditsCompact(prosp.DepositMinor)} is a deposit. Building one takes {FormatMinorCreditsCompact(prosp.BuildFinishedBomMinor)} of {BulkMaterialsOnly}. BUILD Q has the whole bill."
                : "Preview the lease and quote the build to compare them.";
            return plan;
        }

        /// <summary>
        /// The Co-op's part of a sale at <paramref name="unitMinor"/>. It takes a share of the <paramref name="sharedQty"/>
        /// that lies in its own ship's hold (53a B-235).
        /// </summary>
        private static long CoopShareMinor(long unitMinor, int sharedQty, long refMinor, int coopSharePermille) =>
            (Math.Max(0L, unitMinor - refMinor) * sharedQty * coopSharePermille) / 1000L;

        /// <summary>
        /// What the bids here pay for as many of <paramref name="qty"/> units as they take. The <paramref name="sharedQty"/>
        /// in the Co-op's hold sells first.
        /// </summary>
        private static long NetBidProceedsMinor(List<PricedUnits> levels, int qty, int sharedQty, long refMinor, int coopSharePermille, out int takesQty)
        {
            takesQty = 0;
            long net = 0L;
            foreach (var level in levels)
            {
                int take = Math.Min(qty - takesQty, level.Quantity);
                int shared = Math.Min(take, Math.Max(0, sharedQty - takesQty));
                net += take * level.UnitMinor - CoopShareMinor(level.UnitMinor, shared, refMinor, coopSharePermille);
                takesQty += take;
            }
            return net;
        }

        private static long CalcNetPersonalAskProceedsMinor(long unitAskMinor, int qty, int sharedQty, long refMinor, int coopSharePermille)
        {
            long gross = unitAskMinor * qty;
            long listingFee = TacSimTradeAndShipState.PersonalListingFeeMinor(gross);
            long saleCut = (gross * TacSimTradeAndShipState.PersonalSaleCutPermille) / 1000L;
            long levy = (gross * TacSimTradeAndShipState.PersonalSaleLevyPermille) / 1000L;
            long coopShare = CoopShareMinor(unitAskMinor, sharedQty, refMinor, coopSharePermille);
            return Math.Max(0L, gross - listingFee - saleCut - levy - coopShare);
        }

        private static long SolveBreakEvenAskUnitMinor(long targetNetTotalMinor, int qty, int sharedQty, long refMinor, int coopSharePermille)
        {
            if (targetNetTotalMinor <= 0L || qty <= 0) return 100L;
            long lo = Math.Max(1L, targetNetTotalMinor / qty);
            long hi = Math.Max(lo + 100L, ((targetNetTotalMinor * 2L) / qty) + 1000L);
            while (CalcNetPersonalAskProceedsMinor(hi, qty, sharedQty, refMinor, coopSharePermille) < targetNetTotalMinor && hi < 1000000000L)
                hi *= 2L;
            while (lo < hi)
            {
                long mid = lo + ((hi - lo) / 2L);
                if (CalcNetPersonalAskProceedsMinor(mid, qty, sharedQty, refMinor, coopSharePermille) >= targetNetTotalMinor)
                    hi = mid;
                else
                    lo = mid + 1L;
            }
            return lo;
        }

        public static BidVsAskNetProceedsPlan BuildBidVsAskNetProceedsAdvisor(
            TacSimTradeAndShipState trade,
            ParsedCoopStatement coopStatement = null)
        {
            // The server's flag means that each sale from this hold pays the share, also while a buyout waits (`is_chartered_hold`).
            int sharePermille = trade?.ShipHoldCharterLocked != true
                ? 0
                : coopStatement != null && coopStatement.HasStatement && coopStatement.SharePermille > 0
                    ? coopStatement.SharePermille
                    : TacSimTradeAndShipState.CoopDefaultSharePermille;
            var plan = new BidVsAskNetProceedsPlan { CoopSharePermille = sharePermille };

            var held = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var inCoopHold = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (!string.IsNullOrEmpty(s) && s != "propellant" && s != "provisions" && c.Quantity > 0)
                    {
                        held[s] = held.TryGetValue(s, out int p) ? p + c.Quantity : c.Quantity;
                        if (sharePermille > 0) inCoopHold[s] = held[s];
                    }
                }
            }
            if (trade?.PortLockerItems != null)
            {
                for (int i = 0; i < trade.PortLockerItems.Count; i++)
                {
                    var c = trade.PortLockerItems[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (!string.IsNullOrEmpty(s) && s != "propellant" && s != "provisions" && c.Quantity > 0)
                        held[s] = held.TryGetValue(s, out int p) ? p + c.Quantity : c.Quantity;
                }
            }

            var localAskMap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (trade?.Listings != null)
            {
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var l = trade.Listings[i];
                    if (l.UnitPriceMinor <= 0L) continue;
                    string s = (l.GoodCode ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (string.IsNullOrEmpty(s)) continue;
                    if (!l.IsWantedBid && l.Quantity > 0)
                    {
                        if (!localAskMap.TryGetValue(s, out long pa) || l.UnitPriceMinor < pa) localAskMap[s] = l.UnitPriceMinor;
                    }
                }
            }

            int postWins = 0;
            int hitBids = 0;
            long totalExtra = 0L;

            foreach (var kv in held)
            {
                string slug = kv.Key;
                int qty = kv.Value;
                var bidLevels = LocalBidLevels(trade, slug);
                long? localAsk = localAskMap.TryGetValue(slug, out long la) ? (long?)la : null;
                // Only the Co-op's share is reckoned from the reference price.
                int sharedQty = inCoopHold.TryGetValue(slug, out int sq) ? sq : 0;
                long refMinor = trade.ResolveGoodReferencePriceMinor(slug);
                if (refMinor <= 0L && sharedQty > 0) continue;
                long? sugAsk = localAsk.HasValue ? (long?)Math.Max(100L, localAsk.Value - 100L) : null;
                long netBid = NetBidProceedsMinor(bidLevels, qty, sharedQty, refMinor, sharePermille, out int takesQty);

                if (takesQty == 0)
                {
                    long netAsk = sugAsk.HasValue ? CalcNetPersonalAskProceedsMinor(sugAsk.Value, qty, sharedQty, refMinor, sharePermille) : 0L;
                    plan.Rows.Add(new BidVsAskNetProceedsRow
                    {
                        GoodSlug = slug,
                        Quantity = qty,
                        LocalBidUnitMinor = null,
                        LocalAskUnitMinor = localAsk,
                        SuggestedAskUnitMinor = sugAsk,
                        NetBidTotalMinor = 0L,
                        BreakEvenAskUnitMinor = 0L,
                        NetSuggestedAskTotalMinor = netAsk,
                        ExtraNetFromAskMinor = netAsk,
                        Decision = "no_bid_post_ask",
                        DecisionLabel = "Post Ask (No Bid)",
                        DepthCommand = $"+market/depth tacsim:{slug}"
                    });
                    continue;
                }

                int sharedTaken = Math.Min(sharedQty, takesQty);
                long beAsk = SolveBreakEvenAskUnitMinor(netBid, takesQty, sharedTaken, refMinor, sharePermille);
                long netSug = sugAsk.HasValue ? CalcNetPersonalAskProceedsMinor(sugAsk.Value, takesQty, sharedTaken, refMinor, sharePermille) : 0L;
                long extra = sugAsk.HasValue ? netSug - netBid : 0L;

                string dec = "hit_bid_now";
                string decLbl = "Hit Bid Now";
                if (sugAsk.HasValue && extra > 0L)
                {
                    dec = "post_ask_wins";
                    decLbl = $"Post Ask (+{FormatMinorCreditsCompact(extra)})";
                    postWins++;
                    totalExtra += extra;
                }
                else
                {
                    hitBids++;
                }

                plan.Rows.Add(new BidVsAskNetProceedsRow
                {
                    GoodSlug = slug,
                    Quantity = qty,
                    BidTakesQty = takesQty,
                    LocalBidUnitMinor = bidLevels[0].UnitMinor,
                    LocalAskUnitMinor = localAsk,
                    SuggestedAskUnitMinor = sugAsk,
                    NetBidTotalMinor = netBid,
                    BreakEvenAskUnitMinor = beAsk,
                    NetSuggestedAskTotalMinor = netSug,
                    ExtraNetFromAskMinor = extra,
                    Decision = dec,
                    DecisionLabel = decLbl,
                    DepthCommand = $"+market/depth tacsim:{slug}"
                });
            }

            plan.Rows.Sort((a, b) =>
            {
                int cmp = b.ExtraNetFromAskMinor.CompareTo(a.ExtraNetFromAskMinor);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.GoodSlug, b.GoodSlug);
            });

            BidVsAskNetProceedsRow topPost = null;
            for (int i = 0; i < plan.Rows.Count; i++)
                if (plan.Rows[i].Decision == "post_ask_wins") { topPost = plan.Rows[i]; break; }

            var part = plan.Rows.FindAll(r => r.BidTakesQty > 0 && r.BidTakesQty < r.Quantity).ConvertAll(r => $"{r.BidTakesQty} of {r.Quantity} {r.GoodSlug}");
            string partNote = part.Count > 0 ? $" The bids here take only {string.Join(", ", part)}, and the figures are for those." : string.Empty;

            plan.PostAskWinsCount = postWins;
            plan.HitBidNowCount = hitBids;
            plan.TotalExtraGainFromPostingMinor = totalExtra;
            plan.TopPostAskRow = topPost;

            if (plan.Rows.Count == 0)
            {
                plan.Status = "no_inventory";
                plan.StatusLabel = "No Trade Cargo";
                plan.AdvisoryNote = "Load hold or locker cargo to compare instant Bid proceeds vs 5%-fee Personal Ask break-even pricing.";
            }
            else if (topPost != null)
            {
                plan.Status = "post_ask_edge";
                plan.StatusLabel = $"Post Ask (+{FormatMinorCreditsCompact(totalExtra)})";
                string coopTxt = sharePermille > 0 ? $" + {sharePermille / 10}% Co-op share" : string.Empty;
                plan.AdvisoryNote = $"{postWins} lot(s) beat instant bids after 5% exchange fees{coopTxt}: undercut {topPost.GoodSlug} @ {FormatMinorCreditsCompact(topPost.SuggestedAskUnitMinor.Value)} (BE {FormatMinorCreditsCompact(topPost.BreakEvenAskUnitMinor)}).{partNote}";
            }
            else
            {
                plan.Status = "hit_bids";
                plan.StatusLabel = $"Hit Bid ({hitBids} lot(s))";
                plan.AdvisoryNote = "Local spreads are too tight to recover the 5% personal listing/cut/levy fee — sell into standing Bids immediately." + partNote;
            }
            return plan;
        }

        // ── Wave PP: Polity Customs & Duty Exposure Auditor + Emergency Stockout & Orbital Reach Premium Scanner ──

        /// <summary>What the Republic takes at the Isidis Concession, of what is sold there, while it holds the place.</summary>
        private static readonly HashSet<string> IsidisImportDutiableGoods = new HashSet<string>(
            Ref.At("import_duty", "import_goods").AsArray().ConvertAll(good => good.AsString()), StringComparer.OrdinalIgnoreCase);

        /// <summary>And at the Kirkwood Approach.</summary>
        private static readonly int KirkwoodTransitDutyPermille = Ref.Int("transit_duty", "transit_duty_permille");
        private static readonly long KirkwoodTransitFloorMinor = Ref.Int("transit_duty", "transit_floor_major") * 100L;
        private static readonly int KirkwoodRepublicCoopSharePermille = Ref.Int("transit_duty", "coop_share_permille");
        private static readonly int IsidisImportDutyPermille = Ref.Int("import_duty", "import_duty_permille");
        /// <summary>How a bid rises with the reach of the port, and what a port takes at once when it runs short. All the ports have the same terms.</summary>
        private static readonly int ReachPremiumKPermille = Ref.Int("ports", "ceres", "premium", "k_permille");
        private static readonly int ReachPremiumCapPermille = Ref.Int("ports", "ceres", "premium", "cap_permille");
        private static readonly int EmergencyReachRatioPermille = Ref.Int("ports", "ceres", "emergency", "ratio_permille");
        private static readonly int EmergencyBidIntakeUnits = Ref.Int("ports", "ceres", "emergency", "intake");
        /// <summary>The catalog price of a good at the top of the premium.</summary>
        private static string CapPrice(string good) => Ref.Credits(Ref.GoodPrice(good) * (1000L + ReachPremiumCapPermille) / 1000L);

        private static (bool? Valid, string Label) ParseWavePpLicenseState(string raw)
        {
            string s = (raw ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s)) return (null, "Unverified");
            // `+license` of the works ends with the word: "Extraction license in <instrument>: Active."
            if (Regex.IsMatch(s, @"(?:^|: )active\.?$") || s.Contains("in force")) return (true, "Active");
            if (s == "grace" || s.Contains("grace")) return (true, "In Grace");
            if (s == "suspended" || s.Contains("suspend")) return (false, "Suspended");
            if (s == "lapsed" || s.Contains("lapsed") || s.Contains("expired")) return (false, "Lapsed");
            if (s == "none" || s.Contains("no prospecting license") || s.Contains("unlicensed") || s.Contains("no license"))
                return (false, "None");
            return (null, "Unverified");
        }

        public static PolityCustomsDutyPlan BuildPolityCustomsDutyAdvisor(
            TacSimTradeAndShipState trade,
            string licenseState = null,
            ParsedClaimsPortfolio claimsPortfolio = null)
        {
            var plan = new PolityCustomsDutyPlan
            {
                KirkwoodRepublicCoopSharePermille = KirkwoodRepublicCoopSharePermille
            };

            // Only what the player could sell: the ship's own tank and stores are not cargo (53a B-279).
            var holdMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var lockerMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var allSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int qty = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && qty > 0)
                    {
                        holdMap[s] = holdMap.TryGetValue(s, out int p) ? p + qty : qty;
                        allSlugs.Add(s);
                    }
                }
            }
            if (trade?.PortLockerItems != null)
            {
                for (int i = 0; i < trade.PortLockerItems.Count; i++)
                {
                    var c = trade.PortLockerItems[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int qty = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && qty > 0)
                    {
                        lockerMap[s] = lockerMap.TryGetValue(s, out int p) ? p + qty : qty;
                        allSlugs.Add(s);
                    }
                }
            }

            int holdDutiableUnits = 0;
            long holdDutiableCatalog = 0L;
            int isidisDutiableUnits = 0;
            long isidisImportDuty = 0L;
            int strategicQty = 0;
            var unpriced = new List<string>();

            foreach (string slug in allSlugs)
            {
                int holdQty = holdMap.TryGetValue(slug, out int hq) ? hq : 0;
                int lockerQty = lockerMap.TryGetValue(slug, out int lq) ? lq : 0;
                int totalQty = holdQty + lockerQty;
                if (totalQty <= 0) continue;

                long? knownRef = RefPriceMinor(slug);
                if (!knownRef.HasValue)
                {
                    unpriced.Add(slug);
                    continue;
                }
                long refMinor = knownRef.Value;
                bool isConsumable = slug == "propellant" || slug == "provisions";
                long holdCatalogVal = isConsumable ? 0L : holdQty * refMinor;
                if (!isConsumable && holdQty > 0)
                {
                    holdDutiableUnits += holdQty;
                    holdDutiableCatalog += holdCatalogVal;
                }

                bool isIsidisExport = IsidisImportDutiableGoods.Contains(slug);
                long importDuty = isIsidisExport ? (refMinor * totalQty * IsidisImportDutyPermille) / 1000L : 0L;
                if (isIsidisExport)
                {
                    isidisDutiableUnits += totalQty;
                    isidisImportDuty += importDuty;
                }

                bool isRestricted = slug == "strategic_ore";
                if (isRestricted) strategicQty += totalQty;

                plan.Rows.Add(new CustomsDutyLotRow
                {
                    GoodSlug = slug,
                    HoldQty = holdQty,
                    LockerQty = lockerQty,
                    TotalQty = totalQty,
                    CatalogRefUnitMinor = refMinor,
                    HoldCatalogValueMinor = holdCatalogVal,
                    IsShipStoreConsumable = isConsumable,
                    IsIsidisBeltExport = isIsidisExport,
                    IsidisImportDutyMinor = importDuty,
                    IsCeresRestricted = isRestricted
                });
            }

            plan.Rows.Sort((a, b) =>
            {
                if (a.IsCeresRestricted != b.IsCeresRestricted) return a.IsCeresRestricted ? -1 : 1;
                int cmp = b.IsidisImportDutyMinor.CompareTo(a.IsidisImportDutyMinor);
                if (cmp != 0) return cmp;
                cmp = b.HoldCatalogValueMinor.CompareTo(a.HoldCatalogValueMinor);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.GoodSlug, b.GoodSlug);
            });

            long kirkwoodDuty = holdDutiableUnits > 0
                ? Math.Max(KirkwoodTransitFloorMinor, (holdDutiableCatalog * KirkwoodTransitDutyPermille) / 1000L)
                : 0L;

            var lic = ParseWavePpLicenseState(licenseState);
            int activeClaims = (claimsPortfolio != null && claimsPortfolio.Claims != null) ? claimsPortfolio.Claims.Count : 0;

            string rStatus = "clear";
            string rLabel = "No Restricted Cargo";
            if (strategicQty > 0)
            {
                if (lic.Valid == false)
                {
                    rStatus = "blocked";
                    rLabel = $"Blocked ({lic.Label} License)";
                }
                else
                {
                    // The claim list does not say that a claim is on a strategic rock of an orbital cluster (53a B-241).
                    rStatus = "verify_papers";
                    rLabel = lic.Valid == null ? "Verify License + Claim" : (activeClaims > 0 ? "Claim Not Checked" : "Need Strategic Claim");
                }
            }

            plan.HoldDutiableUnits = holdDutiableUnits;
            plan.HoldDutiableCatalogMinor = holdDutiableCatalog;
            plan.KirkwoodTransitDutyMinor = kirkwoodDuty;
            plan.IsidisDutiableUnits = isidisDutiableUnits;
            plan.IsidisImportDutyMinor = isidisImportDuty;
            plan.StrategicOreQty = strategicQty;
            plan.LicenseValid = lic.Valid;
            plan.LicenseLabel = lic.Label;
            plan.ActiveClaimsCount = activeClaims;
            plan.RestrictedStatus = rStatus;
            plan.RestrictedLabel = rLabel;

            if (rStatus != "clear")
            {
                plan.Status = "restricted_risk";
                plan.StatusLabel = rLabel;
                plan.AdvisoryNote = $"{strategicQty}t strategic_ore on board/locker requires Freeport prospecting license + live strategic-rock claim for public Ceres trade (private sales emit 24h reportable +law receipts). Only under Republic hold: Kirkwood transit duty {FormatMinorCreditsCompact(kirkwoodDuty)}, Isidis import duty {FormatMinorCreditsCompact(isidisImportDuty)}.";
            }
            else if (kirkwoodDuty > 0L || isidisImportDuty > 0L)
            {
                plan.Status = "duty_exposure";
                plan.StatusLabel = $"If the Republic Holds: Kirkwood {FormatMinorCreditsCompact(kirkwoodDuty)} · Isidis {FormatMinorCreditsCompact(isidisImportDuty)}";
                plan.AdvisoryNote = $"Only under Republic hold (+territory): Kirkwood picket levies {FormatMinorCreditsCompact(kirkwoodDuty)} ({KirkwoodTransitDutyPermille / 10}% of {FormatMinorCreditsCompact(holdDutiableCatalog)} non-store cargo, {Ref.Credits(KirkwoodTransitFloorMinor)} floor; new Co-op charters {KirkwoodRepublicCoopSharePermille / 10}%), and Isidis levies {FormatMinorCreditsCompact(isidisImportDuty)} ({IsidisImportDutyPermille / 10}% on {isidisDutiableUnits}u Belt exports at sale; waived under Freeport hold).";
            }
            else
            {
                plan.Status = "clear";
                plan.StatusLabel = "Duty Clear";
                plan.AdvisoryNote = $"No dutiable cargo loaded. Kirkwood transit duty ({KirkwoodTransitDutyPermille / 10}%, {Ref.Credits(KirkwoodTransitFloorMinor)} floor under Republic hold) and Isidis {IsidisImportDutyPermille / 10}% Belt import duty are currently 0.00cr.";
            }

            if (unpriced.Count > 0)
            {
                if (plan.Status == "clear")
                {
                    plan.Status = "duty_exposure";
                    plan.StatusLabel = "Duty Not Known Here";
                    plan.AdvisoryNote = string.Empty;
                }
                plan.AdvisoryNote = $"{plan.AdvisoryNote} Not counted, since they have no catalog price here: {string.Join(", ", unpriced)}.".Trim();
            }

            return plan;
        }

        private static bool IsEmergencyGoodAtPort(string portId, string goodSlug)
        {
            if (goodSlug == "provisions") return true;
            if (portId == "titan") return false;
            return goodSlug == "volatiles" || goodSlug == "propellant";
        }

        public static EmergencyReachPremiumPlan BuildEmergencyReachPremiumAdvisor(TacSimTradeAndShipState trade)
        {
            var plan = new EmergencyReachPremiumPlan();
            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            string localPortName = HereName(trade);

            var asksByGood = new Dictionary<string, List<(string PortId, string PortName, long AskMinor, int AskQty)>>(StringComparer.OrdinalIgnoreCase);
            var bidsMap = new Dictionary<string, (string PortId, string PortName, string GoodSlug, long BidMinor, int BidQty)>(StringComparer.OrdinalIgnoreCase);

            void AddAsk(string slug, string pid, string pname, long askMinor, int askQty)
            {
                if (string.IsNullOrEmpty(slug) || askMinor <= 0L) return;
                if (!asksByGood.TryGetValue(slug, out var list))
                {
                    list = new List<(string, string, long, int)>();
                    asksByGood[slug] = list;
                }
                list.Add((pid, pname, askMinor, Math.Max(0, askQty)));
            }

            void AddBid(string slug, string pid, string pname, long bidMinor, int bidQty)
            {
                if (string.IsNullOrEmpty(slug) || string.IsNullOrEmpty(pid) || bidMinor <= 0L) return;
                string key = $"{pid}::{slug}";
                if (!bidsMap.TryGetValue(key, out var existing) || bidMinor > existing.BidMinor)
                    bidsMap[key] = (pid, pname, slug, bidMinor, Math.Max(0, bidQty));
            }

            if (trade?.Listings != null)
            {
                string lpid = string.IsNullOrEmpty(localPortId) ? "local" : localPortId;
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var l = trade.Listings[i];
                    if (l.UnitPriceMinor <= 0L) continue;
                    string s = (l.GoodCode ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (l.IsWantedBid && l.IsFunded)
                        AddBid(s, lpid, localPortName, l.UnitPriceMinor, l.Quantity);
                    else if (!l.IsWantedBid && l.Quantity > 0)
                        AddAsk(s, lpid, localPortName, l.UnitPriceMinor, l.Quantity);
                }
            }

            if (trade?.BulletinByGood != null)
            {
                foreach (var kv in trade.BulletinByGood)
                {
                    string slug = (kv.Key ?? string.Empty).Trim().ToLowerInvariant();
                    if (slug.StartsWith("tacsim:", StringComparison.Ordinal)) slug = slug.Substring(7);
                    var quotes = kv.Value;
                    if (string.IsNullOrEmpty(slug) || quotes == null) continue;
                    for (int i = 0; i < quotes.Count; i++)
                    {
                        var q = quotes[i];
                        string pid = NormalizeSpreadPortKey(q.PortId, q.PortName);
                        string pname = !string.IsNullOrWhiteSpace(q.PortName) ? q.PortName.Trim() : (!string.IsNullOrWhiteSpace(q.PortId) ? q.PortId.Trim() : pid);
                        if (q.BestAskMinor.HasValue && q.BestAskMinor.Value > 0L)
                            AddAsk(slug, pid, pname, q.BestAskMinor.Value, q.AskQuantity);
                        if (q.BestBidMinor.HasValue && q.BestBidMinor.Value > 0L)
                            AddBid(slug, pid, pname, q.BestBidMinor.Value, q.BidQuantity);
                    }
                }
            }

            int emergencyCount = 0;
            int elevatedCount = 0;

            foreach (var bid in bidsMap.Values)
            {
                long? knownRef = RefPriceMinor(bid.GoodSlug);
                if (!knownRef.HasValue || bid.BidMinor <= knownRef.Value) continue;
                long refMinor = knownRef.Value;
                int premPermille = (int)(((bid.BidMinor - refMinor) * 1000L) / refMinor);
                if (premPermille < 100) continue;

                bool isEmerg = IsEmergencyGoodAtPort(bid.PortId, bid.GoodSlug);
                bool isCap = (isEmerg && premPermille >= 450) || premPermille >= ReachPremiumCapPermille;
                string tier = isCap ? "emergency_cap" : "elevated_premium";
                if (isCap) emergencyCount++;
                else elevatedCount++;

                int cappedPrem = Math.Min(premPermille, ReachPremiumCapPermille);
                int invReach = 1000 + (int)Math.Ceiling((cappedPrem * 1000.0) / ReachPremiumKPermille);
                int impliedReach = (isEmerg && isCap) ? Math.Max(EmergencyReachRatioPermille, invReach) : invReach;

                string bestSrcPortId = string.Empty;
                string bestSrcPortName = string.Empty;
                long? bestSrcAsk = null;
                int bestSrcQty = 0;
                if (asksByGood.TryGetValue(bid.GoodSlug, out var candAsks))
                {
                    for (int i = 0; i < candAsks.Count; i++)
                    {
                        var c = candAsks[i];
                        if (string.Equals(c.PortId, bid.PortId, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!bestSrcAsk.HasValue || c.AskMinor < bestSrcAsk.Value)
                        {
                            bestSrcAsk = c.AskMinor;
                            bestSrcPortId = c.PortId;
                            bestSrcPortName = c.PortName;
                            bestSrcQty = c.AskQty;
                        }
                    }
                }

                long unitSpread = bestSrcAsk.HasValue ? bid.BidMinor - bestSrcAsk.Value : bid.BidMinor - refMinor;
                int askCap = bestSrcAsk.HasValue ? bestSrcQty : EmergencyBidIntakeUnits;
                int actQty = Math.Min(bid.BidQty, Math.Min(askCap, EmergencyBidIntakeUnits));
                long estProfit = unitSpread > 0L ? unitSpread * actQty : 0L;

                string planCmd = PlanTo(trade, bid.PortId);

                int pct = TacSimTradeAndShipState.RoundHalfUpInt(premPermille / 10.0);
                string tierLabel = isCap ? $"Emergency Cap (+{pct}%)" : $"Reach Premium (+{pct}%)";

                plan.Rows.Add(new EmergencyReachPremiumRow
                {
                    PortId = bid.PortId,
                    PortName = bid.PortName,
                    GoodSlug = bid.GoodSlug,
                    CatalogRefUnitMinor = refMinor,
                    BidUnitMinor = bid.BidMinor,
                    BidQty = bid.BidQty,
                    PremiumPermille = premPermille,
                    ImpliedReachRatioPermille = impliedReach,
                    IsEmergencyLifeSupport = isEmerg,
                    Tier = tier,
                    TierLabel = tierLabel,
                    BestSourcePortId = bestSrcPortId,
                    BestSourcePortName = bestSrcPortName,
                    SourceAskUnitMinor = bestSrcAsk,
                    UnitSpreadMinor = unitSpread,
                    ActionableQty = actQty,
                    EstimatedProfitMinor = estProfit,
                    PlanRouteCommand = planCmd
                });
            }

            plan.Rows.Sort((a, b) =>
            {
                if (a.Tier != b.Tier) return a.Tier == "emergency_cap" ? -1 : 1;
                int cmp = b.PremiumPermille.CompareTo(a.PremiumPermille);
                if (cmp != 0) return cmp;
                cmp = b.EstimatedProfitMinor.CompareTo(a.EstimatedProfitMinor);
                if (cmp != 0) return cmp;
                cmp = string.CompareOrdinal(a.PortId, b.PortId);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.GoodSlug, b.GoodSlug);
            });

            plan.EmergencyCount = emergencyCount;
            plan.ElevatedCount = elevatedCount;
            plan.TopOpportunity = plan.Rows.Count > 0 ? plan.Rows[0] : null;

            if (plan.TopOpportunity != null)
            {
                var top = plan.TopOpportunity;
                string srcTxt = !string.IsNullOrEmpty(top.BestSourcePortName) ? $" from {top.BestSourcePortName}" : string.Empty;
                if (emergencyCount > 0)
                {
                    plan.Status = "emergency_spike";
                    plan.StatusLabel = $"{emergencyCount} Emergency Spike(s)";
                    plan.AdvisoryNote = $"{top.PortName} paying {FormatMinorCreditsCompact(top.BidUnitMinor)} for {top.GoodSlug} ({top.TierLabel}, ~{(top.ImpliedReachRatioPermille / 1000.0).ToString("F1", CultureInfo.InvariantCulture)}x reach) — haul {top.ActionableQty}u{srcTxt} for ~{FormatMinorCreditsCompact(top.EstimatedProfitMinor)}.";
                }
                else
                {
                    plan.Status = "elevated_reach";
                    plan.StatusLabel = $"{elevatedCount} Elevated Premium(s)";
                    plan.AdvisoryNote = $"{top.PortName} bidding {FormatMinorCreditsCompact(top.BidUnitMinor)} for {top.GoodSlug} ({top.TierLabel}) — {top.ActionableQty}u{srcTxt} nets ~{FormatMinorCreditsCompact(top.EstimatedProfitMinor)}.";
                }
            }
            else
            {
                plan.Status = "calm_sky";
                plan.StatusLabel = "Calm Sky (No Spikes)";
                plan.AdvisoryNote = $"No ports currently pay >= +10% orbital reach premiums. At >= {(EmergencyReachRatioPermille / 1000.0).ToString("0.0", CultureInfo.InvariantCulture)}x median transit, emergency {EmergencyBidIntakeUnits}u bids activate at +{ReachPremiumCapPermille / 10}% cap (Provisions {CapPrice("provisions")}, Propellant {CapPrice("propellant")}, Volatiles {CapPrice("volatiles")}).";
            }

            return plan;
        }

        // ── Wave PQ: Vendor Mill Ore Intake Saturation Tracker + Space Hull Ordnance & Defensive Screen Readiness Planner ──

        private readonly struct VendorOreIntakeSpec
        {
            public readonly string OreSlug;
            public readonly string Label;
            public readonly string VendorName;
            public readonly int CapTonnes;
            public readonly int RefreshPerIcDay;
            public readonly long BaseBidMinor;
            public readonly string MillIntoGood;
            public readonly string WorksRecipeId;
            public readonly string WorksOutputGood;
            public readonly int WorksOrePerBatch;
            public readonly int WorksOutPerBatch;

            public VendorOreIntakeSpec(
                string oreSlug, string label, string vendorName, int capTonnes, int refreshPerIcDay,
                long baseBidMinor, string millIntoGood, string worksRecipeId, string worksOutputGood,
                int worksOrePerBatch, int worksOutPerBatch)
            {
                OreSlug = oreSlug;
                Label = label;
                VendorName = vendorName;
                CapTonnes = capTonnes;
                RefreshPerIcDay = refreshPerIcDay;
                BaseBidMinor = baseBidMinor;
                MillIntoGood = millIntoGood;
                WorksRecipeId = worksRecipeId;
                WorksOutputGood = worksOutputGood;
                WorksOrePerBatch = worksOrePerBatch;
                WorksOutPerBatch = worksOutPerBatch;
            }
        }

        /// <summary>The ore that the houses of Ceres buy, how fast their intake comes back, and what they mill it into.</summary>
        private static readonly VendorOreIntakeSpec[] WavePQVendorOreSpecs = Array.ConvertAll(ShippedMiningOres, ore =>
        {
            var bid = Ref.PostedBid("ceres", ore.OreGood);
            string millInto = string.Empty;
            foreach (var mill in Ref.At("ports", "ceres", "mills").AsArray())
                if (mill["takes"].AsString() == ore.OreGood) millInto = mill["makes"].AsString();
            return new VendorOreIntakeSpec(
                ore.OreGood, ore.Label, bid.Org == "occator" ? "Occator" : bid.Buyer, bid.Cap, bid.PerIcDay, bid.PriceMinor, millInto,
                ore.RefineRecipeId, ore.RefineOutGood, ore.RefineInQty, ore.RefineOutQty);
        });

        /// <summary>The ore card where the Ceres board is not read: each ore's best known bid, and where it is.</summary>
        private static VendorOreIntakeSaturationPlan OreSoldElsewhere(
            TacSimTradeAndShipState trade, VendorOreIntakeSaturationPlan plan, Dictionary<string, int> heldOre)
        {
            long topWorth = -1L;
            foreach (var spec in WavePQVendorOreSpecs)
            {
                heldOre.TryGetValue(spec.OreSlug, out int held);
                var bid = ResolveGoodBestBidMinorWithRef(trade, spec.OreSlug, Math.Max(1, held));
                string bidVenue = TacSimTradeAndShipState.VenueNamed(bid.PortName, out _);
                var row = new VendorOreIntakeRow
                {
                    OreSlug = spec.OreSlug,
                    Label = spec.Label,
                    VendorName = bid.IsLive ? bid.PortName : string.Empty,
                    HasLiveBid = bid.IsLive,
                    LiveBidQty = bid.IsLive ? bid.BidQty : 0,
                    LiveBidUnitMinor = bid.IsLive ? bid.BidMinor : 0L,
                    PlayerHeldQty = held,
                    MillIntoGood = spec.MillIntoGood,
                    WorksRecipeId = spec.WorksRecipeId,
                    Verdict = "sold_elsewhere",
                    VerdictLabel = bid.IsLive
                        ? $"{bid.PortName} pays {FormatMinorCreditsCompact(bid.BidMinor)}/t for {bid.BidQty}t"
                        : "no bid is known",
                    DepthCommand = FormatMarketDepthCommand(spec.OreSlug, bidVenue),
                    WorksQuoteCommand = !string.IsNullOrEmpty(spec.WorksRecipeId) ? $"+works/quote {spec.WorksRecipeId}" : string.Empty
                };
                plan.Rows.Add(row);
                plan.TotalPlayerOreTonnes += held;
                if (held * row.LiveBidUnitMinor <= topWorth) continue;
                topWorth = held * row.LiveBidUnitMinor;
                plan.TopAttentionRow = row;
            }
            var notes = new List<string>();
            foreach (var row in plan.Rows)
            {
                if (plan.TotalPlayerOreTonnes > 0 && row.PlayerHeldQty == 0) continue;
                notes.Add($"{(row.PlayerHeldQty > 0 ? $"{row.PlayerHeldQty}t " : string.Empty)}{row.Label}: {row.VerdictLabel}.");
            }
            plan.Status = "sold_elsewhere";
            plan.StatusLabel = plan.TotalPlayerOreTonnes > 0 ? $"{plan.TotalPlayerOreTonnes}t Ore Aboard" : "Best Known Ore Bids";
            plan.AdvisoryNote = string.Join(" ", notes);
            return plan;
        }

        public static VendorOreIntakeSaturationPlan BuildVendorOreIntakeSaturationAdvisor(TacSimTradeAndShipState trade)
        {
            var plan = new VendorOreIntakeSaturationPlan();
            var heldOre = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        heldOre[s] = heldOre.TryGetValue(s, out int p) ? p + q : q;
                }
            }
            if (trade?.PortLockerItems != null)
            {
                for (int i = 0; i < trade.PortLockerItems.Count; i++)
                {
                    var c = trade.PortLockerItems[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        heldOre[s] = heldOre.TryGetValue(s, out int p) ? p + q : q;
                }
            }

            var liveBidQtyMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var liveBidPriceMap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (trade?.Listings != null)
            {
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var l = trade.Listings[i];
                    if (!l.IsWantedBid || !l.IsFunded || l.UnitPriceMinor <= 0L || l.Quantity <= 0) continue;
                    string s = (l.GoodCode ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (string.IsNullOrEmpty(s)) continue;
                    liveBidQtyMap[s] = liveBidQtyMap.TryGetValue(s, out int pq) ? pq + l.Quantity : l.Quantity;
                    if (!liveBidPriceMap.TryGetValue(s, out long pb) || l.UnitPriceMinor > pb)
                        liveBidPriceMap[s] = l.UnitPriceMinor;
                }
            }

            // The specs are the Ceres buyers. A missing bid is a full intake of theirs only where their board is read: at
            // that exchange, and not at another port nor in a ship docked at Ceres (53a B-068).
            if (TacSimTradeAndShipState.ResolveCanonicalVenuePortId(trade?.ActiveVenue) != "ceres")
                return OreSoldElsewhere(trade, plan, heldOre);

            int overflowCount = 0;
            int saturatedCount = 0;
            int totalHeld = 0;
            int totalOverflow = 0;

            for (int i = 0; i < WavePQVendorOreSpecs.Length; i++)
            {
                var spec = WavePQVendorOreSpecs[i];
                int liveQty = liveBidQtyMap.TryGetValue(spec.OreSlug, out int lq) ? lq : 0;
                bool hasLiveBid = liveQty > 0;
                long liveUnit = liveBidPriceMap.TryGetValue(spec.OreSlug, out long lu) ? lu : spec.BaseBidMinor;
                int held = heldOre.TryGetValue(spec.OreSlug, out int hq) ? hq : 0;
                totalHeld += held;

                int remainingPct = hasLiveBid
                    ? Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt((liveQty * 100.0) / spec.CapTonnes))
                    : 0;
                int daysRefill = liveQty < spec.CapTonnes
                    ? (int)Math.Ceiling((spec.CapTonnes - liveQty) / (double)spec.RefreshPerIcDay)
                    : 0;
                int dumpableNow = hasLiveBid ? Math.Min(held, liveQty) : 0;
                int overflow = hasLiveBid ? Math.Max(0, held - liveQty) : held;
                int daysOverflow = overflow > 0
                    ? (int)Math.Ceiling(overflow / (double)spec.RefreshPerIcDay)
                    : 0;
                totalOverflow += overflow;

                long worksRefinedPerOre = 0L;
                long refinePremPerOre = 0L;
                if (!string.IsNullOrEmpty(spec.WorksRecipeId) && spec.WorksOrePerBatch > 0)
                {
                    var outBid = ResolveGoodBestBidMinorWithRef(trade, spec.WorksOutputGood, spec.WorksOutPerBatch);
                    worksRefinedPerOre = (outBid.BidMinor * Math.Min(spec.WorksOutPerBatch, outBid.BidQty)) / spec.WorksOrePerBatch;
                    refinePremPerOre = worksRefinedPerOre - liveUnit;
                }

                string verdict = "intake_open";
                string verdictLabel = $"Open ({liveQty}/{spec.CapTonnes}t)";
                if (held > 0 && overflow > 0)
                {
                    verdict = "overflow_blocked";
                    verdictLabel = $"Overflow +{overflow}t ({daysOverflow}d wait)";
                    overflowCount++;
                }
                else if (!hasLiveBid || remainingPct < 25)
                {
                    verdict = "intake_saturated";
                    verdictLabel = hasLiveBid ? $"Tight ({liveQty}/{spec.CapTonnes}t)" : $"Saturated (0/{spec.CapTonnes}t)";
                    saturatedCount++;
                }
                else if (!string.IsNullOrEmpty(spec.WorksRecipeId) && refinePremPerOre > 0L)
                {
                    verdict = "refine_beats_bid";
                    verdictLabel = $"Works {FormatMinorCreditsCompact(refinePremPerOre)}/t {BeforeWorksFee}";
                }

                plan.Rows.Add(new VendorOreIntakeRow
                {
                    OreSlug = spec.OreSlug,
                    Label = spec.Label,
                    VendorName = spec.VendorName,
                    CapTonnes = spec.CapTonnes,
                    RefreshPerIcDay = spec.RefreshPerIcDay,
                    HasLiveBid = hasLiveBid,
                    LiveBidQty = liveQty,
                    LiveBidUnitMinor = liveUnit,
                    IntakeRemainingPct = remainingPct,
                    DaysToRefillFull = daysRefill,
                    PlayerHeldQty = held,
                    DumpableNowQty = dumpableNow,
                    OverflowQty = overflow,
                    DaysWaitForOverflow = daysOverflow,
                    MillIntoGood = spec.MillIntoGood,
                    WorksRecipeId = spec.WorksRecipeId,
                    WorksRefinedValuePerOreMinor = worksRefinedPerOre,
                    RefinePremiumPerOreMinor = refinePremPerOre,
                    Verdict = verdict,
                    VerdictLabel = verdictLabel,
                    DepthCommand = $"+market/depth tacsim:{spec.OreSlug}",
                    WorksQuoteCommand = !string.IsNullOrEmpty(spec.WorksRecipeId) ? $"+works/quote {spec.WorksRecipeId}" : string.Empty
                });
            }

            int RankVerdict(string v) => v == "overflow_blocked" ? 0 : (v == "intake_saturated" ? 1 : (v == "refine_beats_bid" ? 2 : 3));

            var sorted = new List<VendorOreIntakeRow>(plan.Rows);
            sorted.Sort((a, b) =>
            {
                int cmp = RankVerdict(a.Verdict).CompareTo(RankVerdict(b.Verdict));
                if (cmp != 0) return cmp;
                cmp = b.OverflowQty.CompareTo(a.OverflowQty);
                if (cmp != 0) return cmp;
                cmp = b.RefinePremiumPerOreMinor.CompareTo(a.RefinePremiumPerOreMinor);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.OreSlug, b.OreSlug);
            });

            var top = sorted.Count > 0 ? sorted[0] : null;
            plan.OverflowCount = overflowCount;
            plan.SaturatedCount = saturatedCount;
            plan.TotalPlayerOreTonnes = totalHeld;
            plan.TotalOverflowTonnes = totalOverflow;
            plan.TopAttentionRow = top;

            if (overflowCount > 0 && top != null)
            {
                plan.Status = "overflow_blocked";
                plan.StatusLabel = $"Overflow {totalOverflow}t ({overflowCount} ore)";
                string refineHint = !string.IsNullOrEmpty(top.WorksRecipeId)
                    ? $" — refine excess via {top.WorksQuoteCommand} instead of waiting {top.DaysWaitForOverflow} IC day(s)."
                    : $" — wait {top.DaysWaitForOverflow} IC day(s) for +{top.RefreshPerIcDay}t/d refresh or post a personal ask.";
                plan.AdvisoryNote = $"Holding {top.PlayerHeldQty}t {top.OreSlug} vs {top.LiveBidQty}/{top.CapTonnes}t live bid intake (+{top.OverflowQty}t excess){refineHint}";
            }
            else if (saturatedCount > 0 && top != null)
            {
                plan.Status = "intake_tight";
                plan.StatusLabel = $"{saturatedCount} Ore Quota Tight";
                string refineHint = !string.IsNullOrEmpty(top.WorksRecipeId) ? $" or self-refine ({top.WorksQuoteCommand})" : string.Empty;
                plan.AdvisoryNote = $"{top.Label} bid intake is down to {top.LiveBidQty}/{top.CapTonnes}t ({top.IntakeRemainingPct}%, +{top.RefreshPerIcDay}t/IC day) — check depth{refineHint}.";
            }
            else if (top != null && top.Verdict == "refine_beats_bid")
            {
                plan.Status = "intake_open";
                plan.StatusLabel = $"Works {FormatMinorCreditsCompact(top.RefinePremiumPerOreMinor)}/t {BeforeWorksFee}";
                plan.AdvisoryNote = $"All ore bids are open, and Works refining {top.OreSlug} -> {top.WorksRecipeId} yields {FormatMinorCreditsCompact(top.RefinePremiumPerOreMinor)}/t over raw Exchange bids {BeforeWorksFee}.";
            }
            else
            {
                plan.Status = "intake_open";
                plan.StatusLabel = "Intake Open";
                plan.AdvisoryNote = $"Ceres Exchange & Occator ore bid quotas are open ({string.Join(", ", Array.ConvertAll(WavePQVendorOreSpecs, spec => $"{spec.Label.ToLowerInvariant()} {spec.RefreshPerIcDay}t/d cap {spec.CapTonnes}t"))}).";
            }

            return plan;
        }

        private readonly struct SpaceFitOrdnanceSpec
        {
            public readonly string FitId;
            public readonly string Label;
            public readonly int RotaryCount;
            public readonly int PdcRoundsCap;
            public readonly int FullPdBoxes;
            public readonly int FullSpinalRounds;
            public readonly int FullTorpedoes;
            public readonly int DecoysCap;
            public readonly bool ScreenStopsLoneSalvoDefault;

            public SpaceFitOrdnanceSpec(
                string fitId, string label, int rotaryCount, int pdcRoundsCap,
                int fullPdBoxes, int fullSpinalRounds, int fullTorpedoes,
                int decoysCap, bool screenStopsLoneSalvoDefault)
            {
                FitId = fitId;
                Label = label;
                RotaryCount = rotaryCount;
                PdcRoundsCap = pdcRoundsCap;
                FullPdBoxes = fullPdBoxes;
                FullSpinalRounds = fullSpinalRounds;
                FullTorpedoes = fullTorpedoes;
                DecoysCap = decoysCap;
                ScreenStopsLoneSalvoDefault = screenStopsLoneSalvoDefault;
            }
        }

        /// <summary>A fit's own magazines and mounts. Whether its screen stops a lone salvo is what the simulator's runs of it showed.</summary>
        private static SpaceFitOrdnanceSpec SpaceFit(string id, string label, bool screenStopsLoneSalvo) => new SpaceFitOrdnanceSpec(
            id, label, Ref.Fit(id, "pd_mounts"), Ref.Fit(id, "pd_rounds"), Ref.PdBoxes(id), Ref.Fit(id, "spinal_rounds"),
            Ref.Fit(id, "torpedoes"), Ref.Fit(id, "decoys"), screenStopsLoneSalvo);

        private static readonly SpaceFitOrdnanceSpec SpaceFitDray = SpaceFit("dray", "Dray Bulk Hauler", false);
        private static readonly SpaceFitOrdnanceSpec SpaceFitDrayP = SpaceFit("dray_p", "Dray-P Prospector", false);
        private static readonly SpaceFitOrdnanceSpec SpaceFitCorvette = SpaceFit("corvette", "Republic Customs Corvette", true);
        private static readonly SpaceFitOrdnanceSpec SpaceFitRaider = SpaceFit("raider_heavy", "Belt Raider", true);
        private static readonly SpaceFitOrdnanceSpec SpaceFitHalcyon = SpaceFit("halcyon", "Halcyon Cruiser", true);

        private static readonly SpaceFitOrdnanceSpec[] SpaceFits = { SpaceFitDray, SpaceFitDrayP, SpaceFitCorvette, SpaceFitRaider, SpaceFitHalcyon };

        /// <summary>
        /// The player's ship, by the last word of her unit id (`dray_p`). The class is a word for people, "Dray-P",
        /// and stands in only when the server sent no unit. Empty without a ship.
        /// </summary>
        public static string ShipUnitKey(TacSimTradeAndShipState trade)
        {
            string unit = (trade?.ShipUnitId ?? string.Empty).Trim().ToLowerInvariant();
            return unit.Length > 0
                ? unit.Substring(unit.LastIndexOf('.') + 1)
                : (trade?.ShipHullClass ?? string.Empty).Trim().ToLowerInvariant().Replace('-', '_');
        }

        private static string ShipUnitKeyOrDray(TacSimTradeAndShipState trade) =>
            ShipUnitKey(trade) is { Length: > 0 } key ? key : "dray";

        public static SpaceOrdnanceReadinessPlan BuildSpaceOrdnanceReadinessAdvisor(TacSimTradeAndShipState trade)
        {
            string ship = ShipUnitKey(trade);
            var fit = SpaceFits[Math.Max(0, Array.FindIndex(SpaceFits, f => f.FitId == ship))];
            var plan = new SpaceOrdnanceReadinessPlan
            {
                FitId = fit.FitId,
                FitLabel = fit.Label,
                RotaryCount = fit.RotaryCount,
                PdcRoundsCap = fit.PdcRoundsCap,
                DecoysCap = fit.DecoysCap,
                ScreenStopsLoneSalvoDefault = fit.ScreenStopsLoneSalvoDefault
            };

            var stowed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        stowed[s] = stowed.TryGetValue(s, out int p) ? p + q : q;
                }
            }
            if (trade?.PortLockerItems != null)
            {
                for (int i = 0; i < trade.PortLockerItems.Count; i++)
                {
                    var c = trade.PortLockerItems[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        stowed[s] = stowed.TryGetValue(s, out int p) ? p + q : q;
                }
            }

            long sharedBatchInputMinor =
                CostOfNeed(trade, "structural_alloys", 1) + CostOfNeed(trade, "carbon_ore", 1) + CostOfNeed(trade, "volatiles", 1);

            var reqs = new (string Slug, string Label, int FullUnits, int BatchUnits, int Wu)[]
            {
                ("pd_box", "PD Rotary Boxes (500 rds)", fit.FullPdBoxes, 24, 122),
                ("spinal_round", "Spinal Gun Rounds", fit.FullSpinalRounds, 10, 122),
                ("torpedo", "Strike Torpedoes", fit.FullTorpedoes, 2, 168)
            };

            long fullCost = 0L;
            long missCost = 0L;
            int totReq = 0;
            int totCov = 0;

            for (int i = 0; i < reqs.Length; i++)
            {
                var r = reqs[i];
                if (r.FullUnits <= 0) continue;
                int have = stowed.TryGetValue(r.Slug, out int hv) ? hv : 0;
                int miss = Math.Max(0, r.FullUnits - have);
                long fc = CostOfNeed(trade, r.Slug, r.FullUnits);
                long mc = CostOfNeed(trade, r.Slug, miss);

                fullCost += fc;
                missCost += mc;
                totReq += r.FullUnits;
                totCov += Math.Min(have, r.FullUnits);

                plan.Lines.Add(new SpaceOrdnanceLineRow
                {
                    GoodSlug = r.Slug,
                    Label = r.Label,
                    FullLoadUnits = r.FullUnits,
                    StowedUnits = have,
                    MissingUnits = miss,
                    MissingBuyCostMinor = mc,
                    WorksBatchUnits = r.BatchUnits,
                    WorksBatchWu = r.Wu,
                    WorksBatchInputMinor = sharedBatchInputMinor,
                    BuyPreviewCommand = miss > 0 ? $"+market/buy {r.Slug} {miss}" : string.Empty,
                    WorksQuoteCommand = $"+works/quote {r.Slug}"
                });
            }

            int covPct = totReq > 0 ? TacSimTradeAndShipState.RoundHalfUpInt((totCov * 100.0) / totReq) : 100;
            SpaceOrdnanceLineRow topMissing = null;
            for (int i = 0; i < plan.Lines.Count; i++)
            {
                var l = plan.Lines[i];
                if (l.MissingUnits > 0 && (topMissing == null || l.MissingBuyCostMinor > topMissing.MissingBuyCostMinor))
                    topMissing = l;
            }
            var topCraft = topMissing ?? (plan.Lines.Count > 0 ? plan.Lines[0] : null);

            string magazine = (fit.PdcRoundsCap / fit.RotaryCount).ToString("N0", CultureInfo.InvariantCulture);
            string screenAdv = fit.ScreenStopsLoneSalvoDefault
                ? (fit.FitId == "halcyon"
                    ? $"{fit.RotaryCount}x rotary PDCs ({fit.PdcRoundsCap.ToString("N0", CultureInfo.InvariantCulture)} rds) stop a lone 2-torpedo salvo with both lasers in offense."
                    : $"Warship screen ({Ref.Fit(fit.FitId, "defending_lasers")} defense laser + {fit.RotaryCount}x {magazine}-rd rotaries) stops a lone 2-torpedo salvo.")
                : $"Hauler screen warning: {fit.RotaryCount}x {magazine}-rd rotaries alone leak 1 of 2 torpedoes in a salvo — switch 1 laser to defense ({Mount("laser", "defence_range_m") / 1000} km) in hostile corridors.";

            plan.ScreenAdvisory = screenAdv;
            plan.FullReloadBuyCostMinor = fullCost;
            plan.MissingReloadBuyCostMinor = missCost;
            plan.ReloadCoveragePct = covPct;
            plan.TopBuyPreviewCommand = topMissing != null ? topMissing.BuyPreviewCommand : string.Empty;
            plan.TopCraftQuoteCommand = topCraft != null ? topCraft.WorksQuoteCommand : "+works/quote pd_box";

            if (missCost > 0L && topMissing != null)
            {
                plan.Status = "restock_needed";
                plan.StatusLabel = $"Restock {FormatMinorCreditsCompact(missCost)} ({covPct}%)";
                plan.AdvisoryNote = $"{fit.Label} missing {topMissing.MissingUnits} {topMissing.GoodSlug} ({FormatMinorCreditsCompact(missCost)} to buy full reload; Works batch of {topMissing.WorksBatchUnits} inputs {FormatMinorCreditsCompact(topMissing.WorksBatchInputMinor)}, {BeforeWorksFee}). {screenAdv}";
            }
            else if (!fit.ScreenStopsLoneSalvoDefault)
            {
                plan.Status = "hauler_screen_warn";
                plan.StatusLabel = $"Screen Alert ({covPct}% Reload)";
                plan.AdvisoryNote = $"{fit.Label} PD reload stowed ({fit.FullPdBoxes} boxes / {fit.PdcRoundsCap} rds). {screenAdv}";
            }
            else
            {
                plan.Status = "reload_ready";
                plan.StatusLabel = "Reload Stowed (100%)";
                plan.AdvisoryNote = $"{fit.Label} full reload ({FormatMinorCreditsCompact(fullCost)}) stowed. {screenAdv}";
            }

            return plan;
        }

        // ── Wave PR: Orbital Asteroid Cluster Mining & Bloom-Heat Yield Planner + Refit Power-Plant & Mind Core Budget Matrix ──

        private static readonly int OrbitalDrayPHoldTonnes = Ref.HullTonnes("dray_p", "cargo_kg");
        private static readonly int OrbitalLaserCycleSecs = Ref.Constant("mining_laser_ic_secs");
        private static readonly int OrbitalLaserYieldTonnes = Ref.Constant("mining_laser_t");
        private static readonly int OrbitalLaserBaseHeat = Ref.Constant("mining_laser_heat");
        private static readonly int OrbitalFrontierBloomHeat = Ref.Constant("mining_laser_frontier_heat");
        private static readonly int OrbitalMaxCollectorDrones = Ref.Constant("max_collector_drones");

        private readonly struct OrbitalClusterSpec
        {
            public readonly string Id;
            public readonly string Label;
            public readonly string Zone;
            public readonly string AnchorBody;
            public readonly int RockCount;
            public readonly string SpectralSummary;
            public readonly string BestOreSlug;
            public readonly bool HasMTypeStrategic;
            public readonly bool HasOpenStrategicRock;
            public readonly int SyndicateClaimedRocks;

            public OrbitalClusterSpec(
                string id, string label, string zone, string anchorBody, int rockCount,
                string spectralSummary, string bestOreSlug, bool hasMTypeStrategic,
                bool hasOpenStrategicRock, int syndicateClaimedRocks)
            {
                Id = id;
                Label = label;
                Zone = zone;
                AnchorBody = anchorBody;
                RockCount = rockCount;
                SpectralSummary = spectralSummary;
                BestOreSlug = bestOreSlug;
                HasMTypeStrategic = hasMTypeStrategic;
                HasOpenStrategicRock = hasOpenStrategicRock;
                SyndicateClaimedRocks = syndicateClaimedRocks;
            }
        }

        private static readonly OrbitalClusterSpec[] WavePROrbitalClusters = Ref.At("clusters").AsArray().ConvertAll(OrbitalCluster).ToArray();

        private static OrbitalClusterSpec OrbitalCluster(JsonNode cluster)
        {
            var rocks = cluster["rocks"].AsArray();
            string first = rocks[0]["tenure"].AsString();
            bool alike = rocks.TrueForAll(rock => rock["tenure"].AsString() == first);
            var letters = rocks.ConvertAll(rock =>
            {
                string tenure = rock["tenure"].AsString();
                return $"{rock["letter"].AsString()}:{rock["spectral"].AsString()[0]}" + (alike ? string.Empty : tenure == "held" ? "(Syn)" : $"({tenure})");
            });
            string tail = !alike ? string.Empty : first == "commons" ? " (commons)" : " (all open)";
            // Only a rock of type M holds strategic ore, and one of type S metal ore.
            bool hasM = rocks.Exists(rock => rock["spectral"].AsString() == "M-TYPE");
            return new OrbitalClusterSpec(
                cluster["id"].AsString(), cluster["label"].AsString(), cluster["zone"].AsString(), cluster["anchor_body"].AsString(), rocks.Count,
                string.Join(" ", letters) + tail, hasM ? "strategic_ore" : "metal_ore", hasM,
                rocks.Exists(rock => rock["spectral"].AsString() == "M-TYPE" && rock["tenure"].AsString() != "held"),
                rocks.FindAll(rock => rock["tenure"].AsString() == "held").Count);
        }

        public static OrbitalClusterMiningPlan BuildOrbitalClusterMiningPlanner(TacSimTradeAndShipState trade)
        {
            bool isProspector = ShipUnitKey(trade) == "dray_p";

            int laserCycles = (int)Math.Ceiling(OrbitalDrayPHoldTonnes / (double)OrbitalLaserYieldTonnes);
            int laserMins = (int)Math.Ceiling((laserCycles * OrbitalLaserCycleSecs) / 60.0);

            var plan = new OrbitalClusterMiningPlan
            {
                IsProspectorHull = isProspector,
                MaxCollectorDrones = OrbitalMaxCollectorDrones
            };

            for (int i = 0; i < WavePROrbitalClusters.Length; i++)
            {
                var spec = WavePROrbitalClusters[i];
                var oreBid = ResolveGoodBestBidMinorWithRef(trade, spec.BestOreSlug, OrbitalDrayPHoldTonnes);
                long bidMinor = oreBid.BidMinor;
                int? bidTakes = oreBid.IsLive ? Math.Min(OrbitalDrayPHoldTonnes, oreBid.BidQty) : (int?)null;
                long fullHoldGross = (bidTakes ?? 0) * bidMinor;
                long crPerIcHr = (fullHoldGross * 60L) / Math.Max(1, laserMins);
                int heatClaimed = OrbitalLaserBaseHeat;
                int heatUnclaimed = spec.Zone == "Frontier" ? OrbitalLaserBaseHeat + OrbitalFrontierBloomHeat : OrbitalLaserBaseHeat;

                plan.Rows.Add(new OrbitalClusterMiningRow
                {
                    ClusterId = spec.Id,
                    Label = spec.Label,
                    Zone = spec.Zone,
                    AnchorBody = spec.AnchorBody,
                    RockCount = spec.RockCount,
                    SpectralSummary = spec.SpectralSummary,
                    BestOreSlug = spec.BestOreSlug,
                    BestOreBidMinor = bidMinor,
                    HasMTypeStrategic = spec.HasMTypeStrategic,
                    HasOpenStrategicRock = spec.HasOpenStrategicRock,
                    SyndicateClaimedRocks = spec.SyndicateClaimedRocks,
                    HeatPerCycleClaimed = heatClaimed,
                    HeatPerCycleUnclaimed = heatUnclaimed,
                    HoldCapacityTonnes = OrbitalDrayPHoldTonnes,
                    BidTakesTonnes = bidTakes,
                    LaserCyclesToFill = laserCycles,
                    LaserIcMinutesToFill = laserMins,
                    FullHoldGrossMinor = fullHoldGross,
                    CreditsPerIcHourMinor = crPerIcHr,
                    AutopilotCommand = $"+helm/autopilot {spec.Id}"
                });
            }

            plan.Rows.Sort((a, b) =>
            {
                if (a.HasOpenStrategicRock != b.HasOpenStrategicRock) return a.HasOpenStrategicRock ? -1 : 1;
                int cmp = b.FullHoldGrossMinor.CompareTo(a.FullHoldGrossMinor);
                if (cmp != 0) return cmp;
                cmp = a.SyndicateClaimedRocks.CompareTo(b.SyndicateClaimedRocks);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.ClusterId, b.ClusterId);
            });

            OrbitalClusterMiningRow bestStrat = null;
            OrbitalClusterMiningRow safestCore = null;
            for (int i = 0; i < plan.Rows.Count; i++)
            {
                if (bestStrat == null && plan.Rows[i].HasOpenStrategicRock) bestStrat = plan.Rows[i];
                if (safestCore == null && plan.Rows[i].Zone == "Core") safestCore = plan.Rows[i];
            }
            if (bestStrat == null && plan.Rows.Count > 0) bestStrat = plan.Rows[0];

            plan.BestStrategicCluster = bestStrat;
            plan.SafestCoreCluster = safestCore;
            var topTarget = bestStrat ?? safestCore;
            plan.TopAutopilotCommand = topTarget != null ? topTarget.AutopilotCommand : "+helm/autopilot ceres_halo";

            string orePrice = $"{(topTarget?.BidTakesTonnes == null ? "reference price " : string.Empty)}{FormatMinorCreditsCompact(topTarget?.BestOreBidMinor ?? Ref.GoodPrice("strategic_ore"))}/t";
            string oreSale = topTarget?.BidTakesTonnes != null
                ? $"the best bid takes {topTarget.BidTakesTonnes} t for {FormatMinorCreditsCompact(topTarget.FullHoldGrossMinor)}"
                : $"no bid in view, {orePrice}";
            if (isProspector)
            {
                plan.Status = "prospector_ready";
                plan.StatusLabel = $"Dray-P Ready ({OrbitalDrayPHoldTonnes}t · {OrbitalMaxCollectorDrones} Drones)";
                plan.AdvisoryNote = $"Best open M-TYPE target: {(topTarget?.Label ?? "Kirkwood 3:1 Gap")} Rock B ({oreSale}; {laserCycles} laser cycles fill the {OrbitalDrayPHoldTonnes}t hold; stake before mining to avoid +{OrbitalFrontierBloomHeat} frontier bloom heat). Name the ore, as in +mine/laser B strategic: without a name the laser and the drones take metal ore. Safe Core option: Ceres Halo (+{OrbitalLaserBaseHeat} heat, commons).";
            }
            else
            {
                plan.Status = "need_dray_p_refit";
                plan.StatusLabel = "Refit to Dray-P for Ore";
                plan.AdvisoryNote = $"Standard Dray holds reject raw stow.ore — refit to Dray-P ({OrbitalDrayPHoldTonnes}t ore hold, {OrbitalMaxCollectorDrones} collector drones) to mine {(topTarget?.Label ?? "Kirkwood 3:1 Gap")} M-TYPE strategic ore ({orePrice}) or Ceres Halo commons.";
            }

            return plan;
        }

        private readonly struct RefitPlantSpec
        {
            public readonly string RecipeId;
            public readonly string PartId;
            public readonly string Label;
            public readonly int MassKg;
            public readonly long RetailMinor;
            public readonly string FitsHulls;
            public readonly int AlloysQty;
            public readonly int PartsQty;
            public readonly int CarbonOreQty;
            public readonly int OutputUnits;
            public readonly int WorkUnits;

            public RefitPlantSpec(
                string recipeId, string partId, string label, int massKg, long retailMinor,
                string fitsHulls, int alloysQty, int partsQty, int carbonOreQty, int outputUnits, int workUnits)
            {
                RecipeId = recipeId;
                PartId = partId;
                Label = label;
                MassKg = massKg;
                RetailMinor = retailMinor;
                FitsHulls = fitsHulls;
                AlloysQty = alloysQty;
                PartsQty = partsQty;
                CarbonOreQty = carbonOreQty;
                OutputUnits = outputUnits;
                WorkUnits = workUnits;
            }
        }

        private static readonly RefitPlantSpec[] WavePRPlantSpecs =
        {
            RefitPlant("plant_light", "Light Plant", "Prospector, Scout, Drone"),
            RefitPlant("plant_vehicle", "Vehicle Plant", "Line Tank, Escort, Heavy, Carrier"),
            RefitPlant("plant_walker", "Walker Plant", "Biped Mk1, Biped Mk2"),
            RefitPlant("plant_hauler", "Hauler Plant", "Dray, Dray-P")
        };

        private static RefitPlantSpec RefitPlant(string recipeId, string name, string fitsHulls)
        {
            var recipe = Ref.RecipeOf(recipeId);
            int kg = recipe.PartMassKg;
            string mass = kg < 1000 ? $"{kg} kg" : (kg / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " t";
            return new RefitPlantSpec(
                recipeId, recipe.Output, $"{name} ({mass})", kg, recipe.PartPrice, fitsHulls, recipe.Alloys, recipe.Parts, recipe.CarbonOre, recipe.OutputQty, recipe.WorkUnits);
        }

        public static RefitPlantAndCoreBudgetPlan BuildRefitPlantAndCoreBudgetAdvisor(TacSimTradeAndShipState trade)
        {
            var plan = new RefitPlantAndCoreBudgetPlan();
            foreach (var (coreClass, name, fitsHulls) in new[] { ("I", "Doctrine Core", "Scout, Drone"), ("II", "Line Core", "Line Tanks, Bipeds"), ("III", "Command Core", "Heavy Tank") })
                plan.CoreTiers.Add(new MindCoreTierSpec
                {
                    CoreClass = coreClass,
                    Label = $"{name} (Class {coreClass})",
                    ThinkCadenceMs = Ref.Int("cores", coreClass, "think_ms"),
                    OpsPerThink = Ref.Int("cores", coreClass, "ops_per_think"),
                    ContactRows = Ref.Int("cores", coreClass, "contact_rows"),
                    OddsRows = Ref.Int("cores", coreClass, "odds_rows"),
                    ConditionSlots = Ref.Int("cores", coreClass, "condition_slots"),
                    MemoryKeys = Ref.Int("cores", coreClass, "memory_keys"),
                    FitsHulls = fitsHulls
                });

            var stowed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        stowed[s] = stowed.TryGetValue(s, out int p) ? p + q : q;
                }
            }
            if (trade?.PortLockerItems != null)
            {
                for (int i = 0; i < trade.PortLockerItems.Count; i++)
                {
                    var c = trade.PortLockerItems[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        stowed[s] = stowed.TryGetValue(s, out int p) ? p + q : q;
                }
            }

            int haveAlloys = stowed.TryGetValue("structural_alloys", out int ha) ? ha : 0;
            int haveParts = stowed.TryGetValue("industrial_parts", out int hp) ? hp : 0;
            int haveCarbon = stowed.TryGetValue("carbon_ore", out int hc) ? hc : 0;

            int craftableNow = 0;
            for (int i = 0; i < WavePRPlantSpecs.Length; i++)
            {
                var spec = WavePRPlantSpecs[i];
                long batchInput = CostOfNeed(trade, "structural_alloys", spec.AlloysQty)
                    + CostOfNeed(trade, "industrial_parts", spec.PartsQty) + CostOfNeed(trade, "carbon_ore", spec.CarbonOreQty);
                long unitCraft = batchInput / spec.OutputUnits;
                long unitSav = Math.Max(0L, spec.RetailMinor - unitCraft);
                long batchSav = Math.Max(0L, spec.RetailMinor * spec.OutputUnits - batchInput);
                long savPerWu = batchSav / Math.Max(1, spec.WorkUnits);
                bool canCraft = haveAlloys >= spec.AlloysQty && haveParts >= spec.PartsQty && haveCarbon >= spec.CarbonOreQty;
                if (canCraft) craftableNow++;

                plan.PlantRows.Add(new RefitPlantBudgetRow
                {
                    RecipeId = spec.RecipeId,
                    PartId = spec.PartId,
                    Label = spec.Label,
                    MassKg = spec.MassKg,
                    FitsHulls = spec.FitsHulls,
                    OutputUnits = spec.OutputUnits,
                    WorkUnits = spec.WorkUnits,
                    BatchInputCostMinor = batchInput,
                    UnitCraftInputMinor = unitCraft,
                    UnitRetailMinor = spec.RetailMinor,
                    UnitCraftSavingsMinor = unitSav,
                    BatchSavingsMinor = batchSav,
                    SavingsPerWuMinor = savPerWu,
                    CanCraftFromStowed = canCraft,
                    WorksQuoteCommand = $"+works/quote {spec.RecipeId}"
                });
            }

            plan.PlantRows.Sort((a, b) =>
            {
                int cmp = b.SavingsPerWuMinor.CompareTo(a.SavingsPerWuMinor);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.RecipeId, b.RecipeId);
            });

            var top = plan.PlantRows.Count > 0 ? plan.PlantRows[0] : null;
            plan.TopPlantCraftRow = top;
            plan.CraftableNowCount = craftableNow;
            plan.TopPlantQuoteCommand = top != null ? top.WorksQuoteCommand : "+works/quote plant_light";
            plan.Status = craftableNow > 0 ? "inputs_ready" : "buy_inputs";
            plan.StatusLabel = craftableNow > 0
                ? $"Inputs Stowed for {craftableNow}/4 Plants"
                : $"Top {FormatMinorCreditsCompact(top?.SavingsPerWuMinor ?? 0L)}/WU {BeforeWorksFee}";
            plan.AdvisoryNote = top != null
                ? $"Top plant by work unit: {top.Label} ({FormatMinorCreditsCompact(top.BatchInputCostMinor)} inputs -> {top.OutputUnits}x {FormatMinorCreditsCompact(top.UnitRetailMinor)} retail, {FormatMinorCreditsCompact(top.SavingsPerWuMinor)}/WU {BeforeWorksFee}). Cores: {string.Join(" / ", plan.CoreTiers.ConvertAll(core => $"Class {core.CoreClass} {(core.OpsPerThink / 1000.0).ToString("0.#", CultureInfo.InvariantCulture)}k ops"))} (mind license caps effective tier)."
                : "Compare buildable power plants against retail spares and match mind license rating to Class I-III compute cores.";

            return plan;
        }

        // ── Wave PS: NPC Hauler Competition Radar + Facility Ownership Upkeep & Mothball Reserve Calculator ──

        /// <summary>The Vesta Carrying Company's own ships: what a run carries, and the least margin that starts one.</summary>
        private static readonly int VestaHaulerLotTonnes = Ref.Int("hauler", "lot_t");
        private static readonly int VestaHaulerMarginPermille = Ref.Int("hauler", "margin_permille");
        private static readonly int VestaHaulerHullCount = Ref.Int("hauler", "hulls");

        private static readonly List<string> VestaHaulerGoods = Ref.At("hauler", "goods").AsArray().ConvertAll(good => good.AsString());

        public static NpcHaulerCompetitionPlan BuildNpcHaulerCompetitionAdvisor(TacSimTradeAndShipState trade)
        {
            var plan = new NpcHaulerCompetitionPlan
            {
                VestaHullCount = VestaHaulerHullCount,
                VestaMarginFloorPermille = VestaHaulerMarginPermille
            };

            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            string localPortName = HereName(trade);

            var asksByGood = new Dictionary<string, List<(string PortId, string PortName, long UnitMinor, int Qty)>>(StringComparer.OrdinalIgnoreCase);
            var bidsByGood = new Dictionary<string, List<(string PortId, string PortName, long UnitMinor, int Qty)>>(StringComparer.OrdinalIgnoreCase);

            void PushAsk(string slug, string pid, string pname, long unit, int qty)
            {
                if (string.IsNullOrEmpty(slug) || string.IsNullOrEmpty(pid) || unit <= 0L) return;
                if (!asksByGood.TryGetValue(slug, out var list))
                {
                    list = new List<(string, string, long, int)>();
                    asksByGood[slug] = list;
                }
                int idx = list.FindIndex(x => string.Equals(x.PortId, pid, StringComparison.OrdinalIgnoreCase));
                if (idx < 0) list.Add((pid, pname, unit, Math.Max(0, qty)));
                else if (unit < list[idx].UnitMinor) list[idx] = (pid, pname, unit, Math.Max(0, qty));
            }

            void PushBid(string slug, string pid, string pname, long unit, int qty)
            {
                if (string.IsNullOrEmpty(slug) || string.IsNullOrEmpty(pid) || unit <= 0L) return;
                if (!bidsByGood.TryGetValue(slug, out var list))
                {
                    list = new List<(string, string, long, int)>();
                    bidsByGood[slug] = list;
                }
                int idx = list.FindIndex(x => string.Equals(x.PortId, pid, StringComparison.OrdinalIgnoreCase));
                if (idx < 0) list.Add((pid, pname, unit, Math.Max(0, qty)));
                else if (unit > list[idx].UnitMinor) list[idx] = (pid, pname, unit, Math.Max(0, qty));
            }

            if (trade?.Listings != null)
            {
                string lpid = string.IsNullOrEmpty(localPortId) ? "local" : localPortId;
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var l = trade.Listings[i];
                    if (l.UnitPriceMinor <= 0L) continue;
                    string s = (l.GoodCode ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (l.IsWantedBid && l.IsFunded) PushBid(s, lpid, localPortName, l.UnitPriceMinor, l.Quantity);
                    else if (!l.IsWantedBid && l.Quantity > 0) PushAsk(s, lpid, localPortName, l.UnitPriceMinor, l.Quantity);
                }
            }

            if (trade?.BulletinByGood != null)
            {
                foreach (var kv in trade.BulletinByGood)
                {
                    string s = (kv.Key ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    var quotes = kv.Value;
                    if (string.IsNullOrEmpty(s) || quotes == null) continue;
                    for (int i = 0; i < quotes.Count; i++)
                    {
                        var q = quotes[i];
                        string pid = NormalizeSpreadPortKey(q.PortId, q.PortName);
                        string pname = !string.IsNullOrWhiteSpace(q.PortName) ? q.PortName.Trim() : (!string.IsNullOrWhiteSpace(q.PortId) ? q.PortId.Trim() : pid);
                        if (q.BestAskMinor.HasValue && q.BestAskMinor.Value > 0L) PushAsk(s, pid, pname, q.BestAskMinor.Value, q.AskQuantity);
                        if (q.BestBidMinor.HasValue && q.BestBidMinor.Value > 0L) PushBid(s, pid, pname, q.BestBidMinor.Value, q.BidQuantity);
                    }
                }
            }

            int contestedCount = 0;
            int uncontestedCount = 0;

            foreach (var kv in asksByGood)
            {
                string slug = kv.Key;
                var asks = kv.Value;
                if (!bidsByGood.TryGetValue(slug, out var bids) || bids.Count == 0) continue;

                bool found = false;
                (string PortId, string PortName, long UnitMinor, int Qty) bestAsk = default;
                (string PortId, string PortName, long UnitMinor, int Qty) bestBid = default;
                long bestSpread = 0L;
                int lotTonnes = 0;

                for (int i = 0; i < asks.Count; i++)
                {
                    for (int j = 0; j < bids.Count; j++)
                    {
                        if (string.Equals(asks[i].PortId, bids[j].PortId, StringComparison.OrdinalIgnoreCase)) continue;
                        long sp = bids[j].UnitMinor - asks[i].UnitMinor;
                        int lot = Math.Min(VestaHaulerLotTonnes, Math.Min(asks[i].Qty, bids[j].Qty));
                        if (sp * lot > bestSpread * lotTonnes)
                        {
                            bestSpread = sp;
                            lotTonnes = lot;
                            bestAsk = asks[i];
                            bestBid = bids[j];
                            found = true;
                        }
                    }
                }
                if (!found || bestSpread <= 0L) continue;

                int marginPermille = (int)((bestSpread * 1000L) / bestAsk.UnitMinor);
                long lotProfit = bestSpread * lotTonnes;
                bool isVesta = VestaHaulerGoods.Contains(slug);

                string tier = "player_uncontested";
                string tierLbl = "Player Niche (No NPC)";
                int pct = TacSimTradeAndShipState.RoundHalfUpInt(marginPermille / 10.0);
                if (isVesta && marginPermille >= VestaHaulerMarginPermille)
                {
                    tier = "npc_contested";
                    tierLbl = $"Vesta NPC Active ({pct}%)";
                    contestedCount++;
                }
                else if (isVesta)
                {
                    tier = "npc_watch";
                    tierLbl = $"Below Vesta 10% ({pct}%)";
                }
                else
                {
                    uncontestedCount++;
                }


                plan.Rows.Add(new NpcHaulerLaneRow
                {
                    GoodSlug = slug,
                    OriginPortId = bestAsk.PortId,
                    OriginPortName = bestAsk.PortName,
                    DestPortId = bestBid.PortId,
                    DestPortName = bestBid.PortName,
                    AskUnitMinor = bestAsk.UnitMinor,
                    BidUnitMinor = bestBid.UnitMinor,
                    UnitSpreadMinor = bestSpread,
                    GrossMarginPermille = marginPermille,
                    LotTonnes = lotTonnes,
                    LotProfitMinor = lotProfit,
                    IsVestaManifestGood = isVesta,
                    CompetitionTier = tier,
                    TierLabel = tierLbl,
                    PlanDestCommand = PlanTo(trade, bestBid.PortId)
                });
            }

            plan.Rows.Sort((a, b) =>
            {
                int cmp = b.LotProfitMinor.CompareTo(a.LotProfitMinor);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.GoodSlug, b.GoodSlug);
            });

            NpcHaulerLaneRow topContested = null;
            NpcHaulerLaneRow topUncontested = null;
            for (int i = 0; i < plan.Rows.Count; i++)
            {
                if (topContested == null && plan.Rows[i].CompetitionTier == "npc_contested") topContested = plan.Rows[i];
                if (topUncontested == null && plan.Rows[i].CompetitionTier == "player_uncontested") topUncontested = plan.Rows[i];
            }
            var topAct = topUncontested ?? topContested ?? (plan.Rows.Count > 0 ? plan.Rows[0] : null);

            plan.NpcContestedCount = contestedCount;
            plan.PlayerUncontestedCount = uncontestedCount;
            plan.TopContestedRow = topContested;
            plan.TopUncontestedRow = topUncontested;
            plan.TopPlanCommand = topAct != null ? topAct.PlanDestCommand : string.Empty;

            if (topContested != null)
            {
                plan.Status = "npc_front_run_alert";
                plan.StatusLabel = $"{contestedCount} NPC-Contested Lane(s)";
                string nicheHint = topUncontested != null
                    ? $" Uncontested niche: {topUncontested.GoodSlug} -> {topUncontested.DestPortName} (+{FormatMinorCreditsCompact(topUncontested.LotProfitMinor)} / {topUncontested.LotTonnes}t)."
                    : string.Empty;
                int cPct = TacSimTradeAndShipState.RoundHalfUpInt(topContested.GrossMarginPermille / 10.0);
                plan.AdvisoryNote = $"Vesta VCC-01/02/03 target {topContested.GoodSlug} ({topContested.OriginPortName} -> {topContested.DestPortName}, +{cPct}% >= 10% hurdle) — lock cargo early.{nicheHint}";
            }
            else if (topUncontested != null)
            {
                plan.Status = "player_niche_open";
                plan.StatusLabel = $"{uncontestedCount} Player-Only Lane(s)";
                plan.AdvisoryNote = $"{topUncontested.GoodSlug} ({topUncontested.OriginPortName} -> {topUncontested.DestPortName}, +{FormatMinorCreditsCompact(topUncontested.LotProfitMinor)} / {topUncontested.LotTonnes}t) is outside Vesta Carriers' manifest — zero NPC bid drain.";
            }
            else
            {
                plan.Status = "no_active_spreads";
                plan.StatusLabel = "No Active Spreads";
                plan.AdvisoryNote = $"Load cross-port bulletins to detect Vesta Carrying Company ({VestaHaulerHullCount} Drays, {VestaHaulerLotTonnes}t lots >= {VestaHaulerMarginPermille / 10}% margin on {string.Join(", ", VestaHaulerGoods)}) vs uncontested player niches.";
            }

            return plan;
        }

        /// <summary>What an owner pays for a shop that stands idle, and how many days of it reopen a closed one.</summary>
        private static readonly int FacilityIdlePermille = Ref.Constant("facility_idle_permille");
        private static readonly int FacilityReopenDays = Ref.Constant("facility_reopen_days");
        private static readonly long FacilityDaysPerYear = Ref.Constant("days_per_year");
        private static readonly int FacilityWorkUnitsPerDay = Ref.Constant("work_units_per_day");

        private readonly struct PortFacilityCostSpec
        {
            public readonly string Id;
            public readonly string Label;
            public readonly string Operator;
            public readonly int Slots;
            public readonly long CapitalMajor;
            public readonly int LifetimeYears;
            public readonly int UpkeepPermille;
            public readonly int Staff;
            public readonly long WageMajor;
            public readonly int MarginPermille;

            public PortFacilityCostSpec(
                string id, string label, string op, int slots, long capitalMajor,
                int lifetimeYears, int upkeepPermille, int staff, long wageMajor, int marginPermille)
            {
                Id = id;
                Label = label;
                Operator = op;
                Slots = slots;
                CapitalMajor = capitalMajor;
                LifetimeYears = lifetimeYears;
                UpkeepPermille = upkeepPermille;
                Staff = staff;
                WageMajor = wageMajor;
                MarginPermille = marginPermille;
            }
        }

        /// <summary>The shops at Ceres that have an owner and a cost.</summary>
        private static readonly PortFacilityCostSpec[] WavePSCeresFacilities =
        {
            CeresShop("workshop", "Occator Workshop", "Berth"),
            CeresShop("refinery", "Occator Refinery", "Slot"),
            CeresShop("works", "Freeport Works", "Slot"),
            CeresShop("yard", "Freeport Shipyard", "Slot"),
            CeresShop("recovery", "Tycho Recovery", "Slot")
        };

        private static PortFacilityCostSpec CeresShop(string kind, string name, string place)
        {
            int Of(string figure) => Ref.Shop("ceres", kind, figure);
            int slots = Of("slots");
            return new PortFacilityCostSpec(
                kind, $"{name} ({slots} {place}{(slots == 1 ? string.Empty : "s")})", Ref.Text("ports", "ceres", "facilities", kind, "operator"), slots,
                Of("capital_major"), Of("lifetime_years"), Of("upkeep_permille"), Of("staff"), Of("wage_major"), Of("margin_permille"));
        }

        public static FacilityUpkeepOwnershipPlan BuildFacilityUpkeepOwnershipAdvisor(TacSimTradeAndShipState trade)
        {
            long cashMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;
            var plan = new FacilityUpkeepOwnershipPlan { CashMinor = cashMinor };
            int coversCount = 0;

            for (int i = 0; i < WavePSCeresFacilities.Length; i++)
            {
                var spec = WavePSCeresFacilities[i];
                long capMinor = spec.CapitalMajor * 100L;
                long lifeDays = Math.Max(1L, spec.LifetimeYears * FacilityDaysPerYear);
                long writeOff = (capMinor + lifeDays - 1L) / lifeDays;
                long upkeepDenom = 1000L * FacilityDaysPerYear;
                long upkeep = (capMinor * spec.UpkeepPermille + upkeepDenom - 1L) / upkeepDenom;
                long payroll = spec.Staff * spec.WageMajor * 100L;
                long dailyCost = writeOff + upkeep + payroll;
                long idleDaily = (dailyCost * FacilityIdlePermille) / 1000L;
                long reopen7d = idleDaily * FacilityReopenDays;
                long slotHrsDay = Math.Max(1, spec.Slots) * FacilityWorkUnitsPerDay;
                long slotHrBase = dailyCost / slotHrsDay;
                long feeDenom = slotHrsDay * 1000L * 100L;
                long slotHrFee = ((dailyCost * (1000L + spec.MarginPermille) + feeDenom - 1L) / feeDenom) * 100L;
                bool covers = cashMinor >= reopen7d;
                if (covers) coversCount++;

                plan.Rows.Add(new FacilityUpkeepRow
                {
                    FacilityId = spec.Id,
                    Label = spec.Label,
                    Operator = spec.Operator,
                    Slots = spec.Slots,
                    CapitalMinor = capMinor,
                    DailyCostMinor = dailyCost,
                    IdleDailyCostMinor = idleDaily,
                    ReopenReserve7dMinor = reopen7d,
                    SlotHourBaseMinor = slotHrBase,
                    SlotHourFeeWithMarginMinor = slotHrFee,
                    MarginPermille = spec.MarginPermille,
                    CashCoversReopen7d = covers
                });
            }

            plan.Rows.Sort((a, b) => a.DailyCostMinor.CompareTo(b.DailyCostMinor));
            var lowest = plan.Rows.Count > 0 ? plan.Rows[0] : null;
            plan.CashCoversReopenCount = coversCount;
            plan.LowestUpkeepFacility = lowest;
            plan.Status = coversCount > 0 ? "reserve_funded" : "build_reserve";
            plan.StatusLabel = coversCount > 0
                ? $"7d Reserve Covers {coversCount}/{plan.Rows.Count}"
                : $"Need {FormatMinorCreditsCompact(lowest?.ReopenReserve7dMinor ?? 0L)} Reserve";
            plan.AdvisoryNote = lowest != null
                ? $"Lowest Ceres burn: {lowest.Label} at {FormatMinorCreditsCompact(lowest.DailyCostMinor)}/d full ({FormatMinorCreditsCompact(lowest.IdleDailyCostMinor)}/d 10% idle, {FormatMinorCreditsCompact(lowest.ReopenReserve7dMinor)} 7d reopen buffer; {FormatMinorCreditsCompact(lowest.SlotHourFeeWithMarginMinor)}/WU fee). Mothballed owners suffer +10%/wk ask throttle & frozen bids."
                : "Track daily facility upkeep, 10% idle slot share, and 7-day mothball reopen reserves.";

            return plan;
        }

        // ── Wave PT: Surface Mining Site Directory & Bonded Paper Planner + Hull Resale Admission Checklist ──

        private readonly struct SurfaceSiteSpec
        {
            public readonly string PortWord;
            public readonly string Name;
            public readonly string TenureTier;
            public readonly long StakeMinor;
            public readonly long BondMinor;
            public readonly int WorkFloorTonnes;
            public readonly int PreWorkedPct;
            public readonly string PaperContract;
            public readonly string Note;

            public SurfaceSiteSpec(
                string portWord, string name, string tenureTier, long stakeMinor, long bondMinor,
                int workFloorTonnes, int preWorkedPct, string paperContract, string note)
            {
                PortWord = portWord;
                Name = name;
                TenureTier = tenureTier;
                StakeMinor = stakeMinor;
                BondMinor = bondMinor;
                WorkFloorTonnes = workFloorTonnes;
                PreWorkedPct = preWorkedPct;
                PaperContract = paperContract;
                Note = note;
            }
        }

        private static readonly long ProspectingLicenseFeeMinor = Ref.Constant("license_fee_minor");

        /// <summary>The mining sites: free commons, open blocks of the Registry, and Occator Rim's blocks, which take a bond for their paper.</summary>
        private static readonly SurfaceSiteSpec[] WavePTSurfaceSites = Array.ConvertAll(EscortFieldSites, id =>
        {
            var site = Ref.At("ports", id, "site");
            bool commons = site["tenure"].AsString() == "commons";
            string paper = site["paper"].AsString(string.Empty);
            long stake = commons ? 0L : ClaimStakeFeeMinor;
            long bond = site["paper_bond_minor"].AsLong();
            int floorT = commons ? 0 : paper.Length > 0 ? ClaimRegistrarPaperFloorT : ClaimStandardFloorT;
            int workedPct = site["worked_permille"].AsInt() / 10;
            string note = commons
                ? (workedPct > 0 ? $"Every block {workedPct}% pre-worked; free starter commons." : "Fresh unworked commons; zero stake required.")
                : paper.Length > 0
                    ? $"Bonded Syndicate blocks ({Ref.Credits(bond)} bond + {Ref.Credits(stake)} stake, {floorT}t work floor, higher prospectivity)."
                    : $"Open Registry blocks ({Ref.Credits(stake)} stake, {floorT}t work floor).";
            return new SurfaceSiteSpec(
                id, Ref.PortName(id), commons ? "commons" : paper.Length > 0 ? "bonded_paper" : "open_claim", stake, bond, floorT, workedPct, paper, note);
        });

        public static SurfaceMiningSiteDirectoryPlan BuildSurfaceMiningSiteDirectoryAdvisor(
            TacSimTradeAndShipState trade,
            string licenseState = null)
        {
            long cashMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;
            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            var lic = ParseWavePpLicenseState(licenseState);

            var plan = new SurfaceMiningSiteDirectoryPlan
            {
                CashMinor = cashMinor,
                LicenseValid = lic.Valid
            };

            int affordableCount = 0;
            SurfaceMiningSiteRow occatorRow = null;
            SurfaceMiningSiteRow ahunaRow = null;
            SurfaceMiningSiteRow rheasilviaRow = null;

            for (int i = 0; i < WavePTSurfaceSites.Length; i++)
            {
                var spec = WavePTSurfaceSites[i];
                long upfront = spec.StakeMinor + spec.BondMinor;
                // A claim needs the license, the commons do not. Until a license is read, its fee counts (53a B-240, B-280).
                long totalWithLic = lic.Valid == true || spec.TenureTier == "commons" ? upfront : upfront + ProspectingLicenseFeeMinor;
                bool affordable = cashMinor >= totalWithLic;
                if (affordable) affordableCount++;
                bool isCurrent = string.Equals(localPortId, spec.PortWord, StringComparison.OrdinalIgnoreCase);
                string tierLbl = spec.TenureTier == "bonded_paper"
                    ? $"Bonded Paper ({upfront / 100000L}k cr)"
                    : (spec.TenureTier == "open_claim" ? $"Open Claim ({upfront / 100000L}k cr)" : "Free Commons");

                var row = new SurfaceMiningSiteRow
                {
                    PortWord = spec.PortWord,
                    Name = spec.Name,
                    TenureTier = spec.TenureTier,
                    TierLabel = tierLbl,
                    StakeMinor = spec.StakeMinor,
                    BondMinor = spec.BondMinor,
                    UpfrontMinor = upfront,
                    TotalWithLicenseMinor = totalWithLic,
                    WorkFloorTonnes = spec.WorkFloorTonnes,
                    PreWorkedPct = spec.PreWorkedPct,
                    PaperContract = spec.PaperContract,
                    AffordableNow = affordable,
                    IsCurrentSite = isCurrent,
                    PlanCommand = PlanTo(trade, spec.PortWord),
                    Note = spec.Note
                };
                plan.Rows.Add(row);
                if (spec.PortWord == "occator") occatorRow = row;
                else if (spec.PortWord == "ahuna") ahunaRow = row;
                else if (spec.PortWord == "rheasilvia") rheasilviaRow = row;
            }

            plan.AffordableCount = affordableCount;
            var rec = rheasilviaRow ?? (plan.Rows.Count > 0 ? plan.Rows[0] : null);
            plan.Status = "commons_starter";
            plan.StatusLabel = "Commons Tier (0cr Stake)";
            plan.AdvisoryNote = $"Start at Rheasilvia Commons (fresh) or Freeport Commons (every block {Ref.Int("ports", "commons", "site", "worked_permille") / 10}% worked) with 0cr stake; save {Ref.Credits(ClaimStakeFeeMinor)} for open Registry claims or {Ref.Credits(occatorRow?.UpfrontMinor ?? 0L)} for Occator Rim bonded blocks.";

            if (lic.Valid != false && occatorRow != null && cashMinor >= occatorRow.TotalWithLicenseMinor)
            {
                rec = occatorRow;
                plan.Status = "bonded_tier_ready";
                plan.StatusLabel = $"Bonded Occator Ready ({plan.Rows.Count}/{plan.Rows.Count} Sites)";
                plan.AdvisoryNote = $"Bankroll ({FormatMinorCreditsCompact(cashMinor)}) covers Occator Rim bonded papered blocks ({Ref.Credits(occatorRow.BondMinor)} {occatorRow.PaperContract} bond + {Ref.Credits(occatorRow.StakeMinor)} stake, {occatorRow.WorkFloorTonnes}t work floor, higher prospectivity) plus all {plan.Rows.FindAll(r => r.TenureTier == "open_claim").Count} open {ClaimStandardFloorT}t sites and {plan.Rows.FindAll(r => r.TenureTier == "commons").Count} free commons.";
            }
            else if (lic.Valid != false && ahunaRow != null && cashMinor >= ahunaRow.TotalWithLicenseMinor)
            {
                rec = ahunaRow;
                plan.Status = "open_claim_ready";
                plan.StatusLabel = $"Open Claims Ready ({affordableCount}/{plan.Rows.Count} Sites)";
                plan.AdvisoryNote = $"Bankroll ({FormatMinorCreditsCompact(cashMinor)}) covers {Ref.Credits(ClaimStakeFeeMinor)} Registry claims at Ahuna Flank, Kerwan Floor, Juling Shadow, or Urvara Reach ({ClaimStandardFloorT}t work floor); need {FormatMinorCreditsCompact(Math.Max(0L, (occatorRow?.TotalWithLicenseMinor ?? 0L) - cashMinor))} more for Occator Rim bonded blocks.";
            }
            if (lic.Valid == null)
                plan.AdvisoryNote += $" Your license is not read yet (+license), so its {FormatMinorCreditsCompact(ProspectingLicenseFeeMinor)} fee is counted.";

            plan.RecommendedSite = rec;
            plan.RecommendedPlanCommand = rec != null ? rec.PlanCommand : string.Empty;
            return plan;
        }

        // ── Wave PU: System Export Faucet Demand Sinks + Surface Landing TWR & Brachistochrone Throttle Optimizer ──

        private readonly struct ExportFaucetSinkSpec
        {
            public readonly string PortId;
            public readonly string PortName;
            public readonly string OrgName;
            public readonly string GoodSlug;
            public readonly int PerIcDay;
            public readonly long AuthoredBidMinor;
            public readonly long ExportMinorPerDay;
            public readonly int IntakeCap;

            public ExportFaucetSinkSpec(
                string portId, string portName, string orgName, string goodSlug,
                int perIcDay, long authoredBidMinor, long exportMinorPerDay, int intakeCap)
            {
                PortId = portId;
                PortName = portName;
                OrgName = orgName;
                GoodSlug = goodSlug;
                PerIcDay = perIcDay;
                AuthoredBidMinor = authoredBidMinor;
                ExportMinorPerDay = exportMinorPerDay;
                IntakeCap = intakeCap;
            }
        }

        /// <summary>The houses that use up what they buy, and so go on buying. Luna's board also uses provisions, but it makes them itself.</summary>
        private static readonly ExportFaucetSinkSpec[] WavePUExportSinks = ListExportSinks();

        private static ExportFaucetSinkSpec[] ListExportSinks()
        {
            var sinks = new List<ExportFaucetSinkSpec>();
            foreach (string port in Ref.MarketPortIds)
            {
                var bids = Ref.PostedBids(port);
                foreach (var sink in Ref.At("ports", port, "exports").AsArray())
                {
                    var bid = bids.Find(row => row.Org == sink["org"].AsString() && row.Good == sink["good"].AsString());
                    if (bid == null) continue;
                    sinks.Add(new ExportFaucetSinkSpec(
                        port, Ref.PortName(port), bid.Buyer, bid.Good, sink["per_ic_day"].AsInt(), bid.PriceMinor, sink["export_minor_per_ic_day"].AsLong(), bid.Cap));
                }
            }
            return sinks.ToArray();
        }

        /// <summary>
        /// What one port pays for a good, and for how much of it: the posted bid only while no bulletin is read, else null without a quote.
        /// </summary>
        private static PricedUnits? BidAtPort(TacSimTradeAndShipState trade, string portId, string goodSlug, PricedUnits posted)
        {
            if (trade == null || !trade.HasMarketBulletin) return posted;
            var quotes = trade.GetBulletinQuotesForGood(goodSlug);
            for (int i = 0; quotes != null && i < quotes.Count; i++)
            {
                var q = quotes[i];
                if (string.Equals(NormalizeSpreadPortKey(q.PortId, q.PortName), portId, StringComparison.OrdinalIgnoreCase) &&
                    q.BestBidMinor.HasValue && q.BestBidMinor.Value > 0L && q.BidQuantity > 0)
                    return new PricedUnits(q.BestBidMinor.Value, q.BidQuantity);
            }
            return null;
        }

        public static ExportFaucetDemandSinkPlan BuildExportFaucetDemandSinkAdvisor(TacSimTradeAndShipState trade)
        {
            var plan = new ExportFaucetDemandSinkPlan();
            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);

            var stowed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        stowed[s] = stowed.TryGetValue(s, out int p) ? p + q : q;
                }
            }
            if (trade?.PortLockerItems != null)
            {
                for (int i = 0; i < trade.PortLockerItems.Count; i++)
                {
                    var c = trade.PortLockerItems[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        stowed[s] = stowed.TryGetValue(s, out int p) ? p + q : q;
                }
            }

            long totalFaucet = 0L;
            for (int i = 0; i < WavePUExportSinks.Length; i++)
            {
                var spec = WavePUExportSinks[i];
                totalFaucet += spec.ExportMinorPerDay;
                if (!(BidAtPort(trade, spec.PortId, spec.GoodSlug, new PricedUnits(spec.AuthoredBidMinor, spec.IntakeCap)) is PricedUnits sinkBid)) continue;
                long effBid = sinkBid.UnitMinor;
                long cheapAsk = SourceUnitMinor(trade, spec.GoodSlug, spec.PerIcDay) ?? Ref.GoodPrice(spec.GoodSlug);
                long unitMargin = effBid - cheapAsk;
                long dailyMargin = unitMargin > 0L ? unitMargin * spec.PerIcDay : 0L;
                int heldQty = stowed.TryGetValue(spec.GoodSlug, out int hq) ? hq : 0;
                long stowedVal = Math.Min(heldQty, sinkBid.Quantity) * effBid;

                plan.Rows.Add(new ExportFaucetSinkRow
                {
                    PortId = spec.PortId,
                    PortName = spec.PortName,
                    OrgName = spec.OrgName,
                    GoodSlug = spec.GoodSlug,
                    PerIcDay = spec.PerIcDay,
                    IntakeCap = spec.IntakeCap,
                    EffectiveBidMinor = effBid,
                    ExportMinorPerDay = spec.ExportMinorPerDay,
                    CheapestAskMinor = cheapAsk,
                    UnitMarginMinor = unitMargin,
                    DailyMarginMinor = dailyMargin,
                    PlayerStowedQty = heldQty,
                    StowedSinkValueMinor = stowedVal,
                    PlanSinkCommand = PlanTo(trade, spec.PortId)
                });
            }

            plan.Rows.Sort((a, b) =>
            {
                int cmp = b.DailyMarginMinor.CompareTo(a.DailyMarginMinor);
                if (cmp != 0) return cmp;
                cmp = b.ExportMinorPerDay.CompareTo(a.ExportMinorPerDay);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.PortId, b.PortId);
            });

            var topSink = plan.Rows.Count > 0 ? plan.Rows[0] : null;
            ExportFaucetSinkRow matched = null;
            for (int i = 0; i < plan.Rows.Count; i++)
            {
                var r = plan.Rows[i];
                if (r.PlayerStowedQty > 0 && (matched == null || r.StowedSinkValueMinor > matched.StowedSinkValueMinor))
                    matched = r;
            }

            plan.TotalSystemFaucetMinorPerDay = totalFaucet;
            plan.TopFaucetSink = topSink;
            plan.MatchedStowedSink = matched;
            var target = matched ?? topSink;
            plan.TopPlanCommand = target != null ? target.PlanSinkCommand : string.Empty;

            if (matched != null)
            {
                plan.Status = "stowed_sink_match";
                plan.StatusLabel = $"Stowed Sink Match ({FormatMinorCreditsCompact(matched.StowedSinkValueMinor)})";
                plan.AdvisoryNote = $"Your {matched.PlayerStowedQty}u {matched.GoodSlug} feeds {matched.OrgName} at {matched.PortName} ({matched.PerIcDay}/IC day permanent faucet @ {FormatMinorCreditsCompact(matched.EffectiveBidMinor)} = {FormatMinorCreditsCompact(matched.StowedSinkValueMinor)}). System faucet total: {FormatMinorCreditsCompact(totalFaucet)}/day.";
            }
            else
            {
                plan.Status = "faucet_routes_open";
                plan.StatusLabel = $"Faucet {FormatMinorCreditsCompact(totalFaucet)}/day";
                plan.AdvisoryNote = topSink != null
                    ? $"Top permanent export faucet: {topSink.OrgName} at {topSink.PortName} consumes {topSink.PerIcDay}/d {topSink.GoodSlug} ({FormatMinorCreditsCompact(topSink.DailyMarginMinor)}/d margin; {FormatMinorCreditsCompact(totalFaucet)}/d system-wide credit inflow)."
                    : $"No house that uses up what it buys has a bid in the bulletin now. System faucet total: {FormatMinorCreditsCompact(totalFaucet)}/day.";
            }

            return plan;
        }

        /// <summary>A Dray's landing (`passage.rs`): the thrust that it lands on, for the weight that it may have.</summary>
        private static readonly long DrayDryMassKg = Ref.Hull("dray", "dry_mass_kg");
        private static readonly long DrayPayloadCeilingKg = Ref.Hull("dray", "payload_ceiling_kg");
        private static readonly long DrayLandingAccelMg = Ref.Hull("dray", "landing_accel_mg");
        private static readonly long LandingTwrMinPermille = Ref.Constant("landing_twr_permille");

        private readonly struct GravityBodySpec
        {
            public readonly string BodyId;
            public readonly string Label;
            public readonly int SurfaceMg;
            public readonly int AscentMps;

            public GravityBodySpec(string bodyId, string label, int surfaceMg, int ascentMps)
            {
                BodyId = bodyId;
                Label = label;
                SurfaceMg = surfaceMg;
                AscentMps = ascentMps;
            }
        }

        private static readonly GravityBodySpec[] WavePUGravityBodies = Array.ConvertAll(
            new[] { ("ceres", "Ceres Surface"), ("vesta", "Vesta Surface"), ("pallas", "Pallas Surface"), ("luna", "Luna Surface (Orbital Dock Only)") },
            body => new GravityBodySpec(body.Item1, body.Item2, Ref.Int("bodies", body.Item1, "surface_mg"), Ref.Int("bodies", body.Item1, "ascent_mps")));

        public static LandingTwrAndThrottlePlan BuildLandingTwrAndThrottleOptimizer(TacSimTradeAndShipState trade)
        {
            long cargoKg = trade != null
                ? (trade.HoldMassKg > 0L ? trade.HoldMassKg : Math.Max(0, trade.HoldMassTonnes) * 1000L)
                : 0L;
            long propKg = trade != null ? Math.Max(0, trade.TankTonnes) * 1000L : 0L;
            long provKg = trade != null ? (long)Math.Max(0, trade.StoresCrewDays) * Ref.GoodMassKg("provisions") : 0L;
            long payloadKg = Math.Min(DrayPayloadCeilingKg, cargoKg + propKg + provKg + Ref.Hull("dray", "occupant_kg"));
            long totalMassKg = DrayDryMassKg + payloadKg;
            long ratedMassKg = DrayDryMassKg + DrayPayloadCeilingKg;
            long perThrottle = DrayLandingAccelMg * ratedMassKg;

            var plan = new LandingTwrAndThrottlePlan
            {
                PayloadKg = payloadKg,
                TotalDepartureMassKg = totalMassKg
            };

            int ceresMin = MaxDepartThrottlePermille;
            int vestaMin = MaxDepartThrottlePermille;

            for (int i = 0; i < WavePUGravityBodies.Length; i++)
            {
                var b = WavePUGravityBodies[i];
                long denom = totalMassKg * b.SurfaceMg;
                int twrFull = denom > 0L ? (int)((perThrottle * MaxDepartThrottlePermille) / denom) : 0;
                long need = LandingTwrMinPermille * denom;
                int rawFloor = Math.Max(MinDepartThrottlePermille, (int)((need + perThrottle - 1L) / perThrottle));
                bool canLand = rawFloor <= MaxDepartThrottlePermille;
                if (b.BodyId == "ceres" && canLand) ceresMin = rawFloor;
                if (b.BodyId == "vesta" && canLand) vestaMin = rawFloor;

                plan.BodyRows.Add(new BodyLandingTwrRow
                {
                    BodyId = b.BodyId,
                    Label = b.Label,
                    SurfaceMg = b.SurfaceMg,
                    AscentMps = b.AscentMps,
                    TwrAtFullPermille = twrFull,
                    MinSafeThrottlePermille = canLand ? (int?)rawFloor : null,
                    CanLand = canLand
                });
            }

            foreach (int t in DepartThrottlePresets)
            {
                double ratio = t / 1000.0;
                int timeMultPct = TacSimTradeAndShipState.RoundHalfUpInt(100.0 / Math.Sqrt(ratio));
                int fuelBurnPct = TacSimTradeAndShipState.RoundHalfUpInt(Math.Sqrt(ratio) * 100.0);
                plan.ThrottleTiers.Add(new ThrottleTradeoffTier
                {
                    ThrottlePermille = t,
                    TimeMultiplierPct = timeMultPct,
                    FuelBurnPct = fuelBurnPct,
                    FuelSavedPct = Math.Max(0, 100 - fuelBurnPct),
                    CeresLandingSafe = t >= ceresMin,
                    VestaLandingSafe = t >= vestaMin
                });
            }

            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);

            plan.CeresMinThrottlePermille = ceresMin;
            plan.VestaMinThrottlePermille = vestaMin;
            plan.Status = ceresMin >= 550 ? "heavy_throttle_floor" : "light_eco_ready";
            plan.StatusLabel = $"Ceres Min {ceresMin}‰ · Vesta {vestaMin}‰";
            string WithThrottle(string planned, int permille) => planned.Length > 0 ? $"{planned} throttle={permille}" : string.Empty;
            plan.PlanCeresSafeCommand = WithThrottle(PlanTo(trade, "ahuna", "occator"), ceresMin);
            plan.PlanEcoOrbitalCommand = WithThrottle(PlanTo(trade, localPortId == "stickney" ? "ceres" : "stickney"), MinDepartThrottlePermille);
            plan.AdvisoryNote = $"At {TacSimTradeAndShipState.RoundHalfUpInt(payloadKg / 1000.0)}t payload ({TacSimTradeAndShipState.RoundHalfUpInt(totalMassKg / 1000.0)}t gross), {(LandingTwrMinPermille / 1000.0).ToString("0.00", CultureInfo.InvariantCulture)}x landing TWR requires >= {ceresMin}‰ throttle on Ceres ({plan.BodyRows[0].SurfaceMg} mg, {plan.BodyRows[0].AscentMps} m/s ascent) and >= {vestaMin}‰ on Vesta ({plan.BodyRows[1].SurfaceMg} mg, {plan.BodyRows[1].AscentMps} m/s). Orbital station runs allow {MinDepartThrottlePermille}‰ cruise (-50% fuel at 2.0x transit time).";

            return plan;
        }

        // ── Wave PV: Entanglement Relay Service Tariff Economics + Passenger Cabin Berth & Provisions Margin Advisor ──

        /// <summary>What the public relay asks for a message, and for a day of each subscription.</summary>
        private static readonly long RelayRetailStandardMinor = Ref.Long("relays", "standard_minor");
        private static readonly long RelayRetailPriorityMinor = Ref.Long("relays", "priority_minor");
        private static readonly long RelayBillingStandardDailyMinor = Ref.Long("relays", "standard_daily_minor");
        private static readonly long RelayBillingPriorityDailyMinor = Ref.Long("relays", "priority_daily_minor");
        private static readonly long RelayBillingSovereignDailyMinor = Ref.Long("relays", "sovereign_daily_minor");

        public static RelayServiceTariffPlan BuildRelayServiceTariffAdvisor(TacSimTradeAndShipState trade)
        {
            long pairBom = RelayInputCosts(trade).PairInput;

            var plan = new RelayServiceTariffPlan
            {
                PairInputBomMinor = pairBom,
                RetailStandardMinor = RelayRetailStandardMinor,
                RetailPriorityMinor = RelayRetailPriorityMinor,
                GovernmentAnchorCount = Ref.Int("relays", "governments")
            };

            plan.Tiers.Add(new RelayTariffTierRow { TierId = "sovereign", Label = $"Sovereign Institutional ({Ref.Credits(RelayBillingSovereignDailyMinor)}/d)", DailyRevenueMinor = RelayBillingSovereignDailyMinor });
            plan.Tiers.Add(new RelayTariffTierRow { TierId = "priority", Label = $"Priority Subscription ({Ref.Credits(RelayBillingPriorityDailyMinor)}/d)", DailyRevenueMinor = RelayBillingPriorityDailyMinor });
            plan.Tiers.Add(new RelayTariffTierRow { TierId = "standard", Label = $"Standard Subscription ({Ref.Credits(RelayBillingStandardDailyMinor)}/d)", DailyRevenueMinor = RelayBillingStandardDailyMinor });

            plan.StatusLabel = $"Pair BOM {FormatMinorCreditsCompact(pairBom)}, {BeforeWorksFee}";
            plan.AdvisoryNote = $"Relay pair BOM {FormatMinorCreditsCompact(pairBom)} {BeforeWorksFee}. A Sovereign anchor pays {Ref.Credits(RelayBillingSovereignDailyMinor)}/d, Priority {Ref.Credits(RelayBillingPriorityDailyMinor)}/d, Standard {Ref.Credits(RelayBillingStandardDailyMinor)}/d, and a retail Priority dispatch {Ref.Credits(RelayRetailPriorityMinor)}/msg ({plan.GovernmentAnchorCount} institutional government ports).";

            return plan;
        }

        private readonly struct CorridorPassengerSpec
        {
            public readonly string Id;
            public readonly string Name;
            public readonly string OriginPort;
            public readonly string DestPort;
            public readonly string RoomLabel;
            public readonly long OpeningFareMinor;
            public readonly long MaxFareMinor;
            public readonly bool HasFollowUpQuest;

            public CorridorPassengerSpec(
                string id, string name, string originPort, string destPort, string roomLabel,
                long openingFareMinor, long maxFareMinor, bool hasFollowUpQuest)
            {
                Id = id;
                Name = name;
                OriginPort = originPort;
                DestPort = destPort;
                RoomLabel = roomLabel;
                OpeningFareMinor = openingFareMinor;
                MaxFareMinor = maxFareMinor;
                HasFollowUpQuest = hasFollowUpQuest;
            }
        }

        /// <summary>The two travelers who look for a passage, each at their own bar.</summary>
        private static readonly CorridorPassengerSpec[] WavePVCorridorPassengers = Ref.At("travelers").AsArray().ConvertAll(traveler =>
        {
            string id = traveler["id"].AsString().Replace("passenger.", string.Empty);
            string from = traveler["from"].AsString();
            string to = traveler["to"].AsString();
            return new CorridorPassengerSpec(
                id, traveler["name"].AsString(), from, to, from == "ceres" ? "The Slack Line" : "The Shift Board",
                traveler["opening_fare_minor"].AsLong(), traveler["max_fare_minor"].AsLong(), id == "leila");
        }).ToArray();

        private static readonly int DrayTotalBerths = Ref.Hull("dray", "berths");
        private static readonly int DraySparePassengerBerths = DrayTotalBerths - 1;
        private static readonly int DrayOccupantAllowanceKg = Ref.Hull("dray", "occupant_kg");

        /// <summary>The days of stores for one passenger and what they cost, or nulls for a passage that the chart in view does not show.</summary>
        private static (int? Days, long? CostMinor) PassengerStores(TacSimTradeAndShipState trade, string from, string to)
        {
            var passage = trade?.PassageInView(from, to);
            return passage.HasValue ? (passage.Value.SoloDays, CostOfNeed(trade, "provisions", passage.Value.SoloDays)) : ((int?)null, (long?)null);
        }

        /// <summary>What a fare card says of a passage that is not in view.</summary>
        private const string StoresUnknown = "The chart shows no passage from here now, so the stores for the trip are not counted.";

        public static PassengerBerthEconomicsPlan BuildPassengerBerthEconomicsAdvisor(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            int storesAboard = trade != null ? Math.Max(0, trade.StoresCrewDays) : 0;

            var plan = new PassengerBerthEconomicsPlan
            {
                TotalBerths = DrayTotalBerths,
                SparePassengerBerths = DraySparePassengerBerths,
                OccupantAllowanceKg = DrayOccupantAllowanceKg,
                StoresCrewDaysAboard = storesAboard
            };

            PassengerFareRow localTrav = null;
            for (int i = 0; i < WavePVCorridorPassengers.Length; i++)
            {
                var p = WavePVCorridorPassengers[i];
                var (tripDaysHere, extraProv) = PassengerStores(trade, p.OriginPort, p.DestPort);
                bool isHere = string.Equals(localPortId, p.OriginPort, StringComparison.OrdinalIgnoreCase);
                var row = new PassengerFareRow
                {
                    Id = p.Id,
                    Name = p.Name,
                    OriginPort = p.OriginPort,
                    DestPort = p.DestPort,
                    RoomLabel = p.RoomLabel,
                    OpeningFareMinor = p.OpeningFareMinor,
                    MaxFareMinor = p.MaxFareMinor,
                    EstTripDays = tripDaysHere,
                    ExtraProvisionsCostMinor = extraProv,
                    OpeningNetMarginMinor = p.OpeningFareMinor - extraProv,
                    MaxNetMarginMinor = p.MaxFareMinor - extraProv,
                    IsAtCurrentPort = isHere,
                    HasFollowUpQuest = p.HasFollowUpQuest
                };
                plan.Rows.Add(row);
                if (isHere && localTrav == null) localTrav = row;
            }

            int? tripDays = localTrav?.EstTripDays;
            int? reqTwoSoul = tripDays * DrayTotalBerths;
            int missingProv = Math.Max(0, (reqTwoSoul ?? 0) - storesAboard);

            plan.LocalTraveler = localTrav;
            plan.RequiredTwoSoulDays = reqTwoSoul;
            plan.MissingProvisionsDays = missingProv;
            plan.BuyProvisionsPreviewCommand = missingProv > 0 ? $"+market/buy provisions {missingProv}" : string.Empty;

            if (localTrav != null && !tripDays.HasValue)
            {
                plan.Status = "passage_unknown";
                plan.StatusLabel = $"{localTrav.Name} ({FormatMinorCreditsCompact(localTrav.MaxFareMinor)} Max Fare)";
                plan.AdvisoryNote = $"{localTrav.Name} at {localTrav.RoomLabel} seeks passage to {localTrav.DestPort}: negotiate {FormatMinorCreditsCompact(localTrav.OpeningFareMinor)}-{FormatMinorCreditsCompact(localTrav.MaxFareMinor)}. {StoresUnknown}";
            }
            else if (localTrav != null && missingProv > 0)
            {
                plan.Status = "top_up_provisions";
                plan.StatusLabel = $"Need +{missingProv}d Stores";
                plan.AdvisoryNote = $"{localTrav.Name} ({localTrav.RoomLabel} -> {localTrav.DestPort}) pays {FormatMinorCreditsCompact(localTrav.OpeningFareMinor)}-{FormatMinorCreditsCompact(localTrav.MaxFareMinor)} ({FormatMinorCreditsCompact(localTrav.OpeningNetMarginMinor.Value)}-{FormatMinorCreditsCompact(localTrav.MaxNetMarginMinor.Value)} net) — top up +{missingProv} crew-days of provisions before boarding.";
            }
            else if (localTrav != null)
            {
                plan.Status = "local_traveler_ready";
                plan.StatusLabel = $"{localTrav.Name} ({FormatMinorCreditsCompact(localTrav.MaxNetMarginMinor.Value)} Max Net)";
                string questHint = localTrav.HasFollowUpQuest ? " Unlocks follow-up quest at Ceres." : string.Empty;
                plan.AdvisoryNote = $"{localTrav.Name} at {localTrav.RoomLabel} seeks passage to {localTrav.DestPort}: negotiate {FormatMinorCreditsCompact(localTrav.OpeningFareMinor)}-{FormatMinorCreditsCompact(localTrav.MaxFareMinor)} ({FormatMinorCreditsCompact(localTrav.OpeningNetMarginMinor.Value)}-{FormatMinorCreditsCompact(localTrav.MaxNetMarginMinor.Value)} net over {localTrav.EstTripDays}d stores; {storesAboard}d aboard ready).{questHint}";
            }
            else
            {
                plan.Status = "no_local_traveler";
                plan.StatusLabel = $"{DraySparePassengerBerths} Spare Berth Open";
                plan.AdvisoryNote = $"Dray carries {DrayTotalBerths} berths ({DraySparePassengerBerths} spare passenger bunk, +{DrayOccupantAllowanceKg} kg allowance). Corridor travelers at Ceres (Nadia -> Stickney) & Stickney (Leila -> Ceres) pay {FormatMinorCreditsCompact(plan.Rows[0].OpeningFareMinor)}-{FormatMinorCreditsCompact(plan.Rows[0].MaxFareMinor)} before their stores.";
            }

            return plan;
        }

        // ── Wave PW: Surface Sortie Crew & Tender Support Roster + Port Release Fee, Locker Arrears & Workshop Tariff Advisor ──

        private readonly struct AuthoredCrewOfferSpec
        {
            public readonly string Id;
            public readonly string Name;
            public readonly string PortId;
            public readonly string RoomLabel;
            public readonly string MissionScope;
            public readonly string[] Duties;
            public readonly long HiringFeeMinor;
            public readonly string Note;

            public AuthoredCrewOfferSpec(
                string id, string name, string portId, string roomLabel,
                string missionScope, string[] duties, long hiringFeeMinor, string note)
            {
                Id = id;
                Name = name;
                PortId = portId;
                RoomLabel = roomLabel;
                MissionScope = missionScope;
                Duties = duties;
                HiringFeeMinor = hiringFeeMinor;
                Note = note;
            }
        }

        /// <summary>The people for hire at the Slack Line. They take no money at the hiring.</summary>
        private static readonly AuthoredCrewOfferSpec[] WavePWCrewOffers = Ref.At("crew").AsArray().ConvertAll(person =>
        {
            string scope = person["scope"].AsString();
            var duties = person["duties"].AsArray().ConvertAll(duty => duty.AsString());
            string note = duties.Contains("combat")
                ? "Armed escort driver/gunner; takes combat contracts only (no mining)."
                : scope == "detachment_commander"
                    ? "Field forewoman; accepts detachment command for mining & recovery."
                    : "Subordinate rig operator for leased prospectors & recovery.";
            return new AuthoredCrewOfferSpec(
                person["id"].AsString(), person["name"].AsString(), person["port"].AsString(), "The Slack Line", scope, duties.ToArray(), 0L, note);
        }).ToArray();

        private readonly struct SupportVehicleLeaseSpec
        {
            public readonly string Word;
            public readonly string Label;
            public readonly int Pool;
            public readonly long FeeMinor;
            public readonly long DepositMinor;
            public readonly int TermIcDays;
            public readonly int DryMassTonnes;
            public readonly int TowRatingTonnes;
            public readonly int StoresKg;
            public readonly int StoresLiters;
            public readonly bool Gated;

            public SupportVehicleLeaseSpec(
                string word, string label, int pool, long feeMinor, long depositMinor,
                int termIcDays, int dryMassTonnes, int towRatingTonnes, int storesKg, int storesLiters, bool gated)
            {
                Word = word;
                Label = label;
                Pool = pool;
                FeeMinor = feeMinor;
                DepositMinor = depositMinor;
                TermIcDays = termIcDays;
                DryMassTonnes = dryMassTonnes;
                TowRatingTonnes = towRatingTonnes;
                StoresKg = storesKg;
                StoresLiters = storesLiters;
                Gated = gated;
            }
        }

        /// <summary>Occator's vehicles for rent.</summary>
        private static readonly SupportVehicleLeaseSpec[] WavePWOccatorFleet = Array.ConvertAll(
            new[] { ("prospector", "Prospector Rig"), ("tender", "Tender Support TV"), ("wrecker", "Wrecker Recovery TV"), ("escort", "Armed Escort TV") },
            vehicle =>
            {
                var lease = Ref.Lease(vehicle.Item1);
                string unit = lease["unit"].AsString();
                return new SupportVehicleLeaseSpec(
                    vehicle.Item1, vehicle.Item2, lease["pool"].AsInt(), lease["fee_minor"].AsLong(), lease["deposit_minor"].AsLong(),
                    lease["term_ic_days"].AsInt(), Ref.HullTonnes(unit), Ref.HullTonnes(unit, "tow_kg"), Ref.Hull(unit, "stores_kg"),
                    Ref.Hull(unit, "stores_l"), lease["needs_escort_job"].AsBool());
            });

        public static SortieCrewAndSupportPlan BuildSortieCrewAndSupportAdvisor(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            bool isAtCeres = string.Equals(localPortId, "ceres", StringComparison.OrdinalIgnoreCase);
            long cashMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;

            var plan = new SortieCrewAndSupportPlan
            {
                IsAtCeres = isAtCeres,
                CashMinor = cashMinor,
                TenderServiceReachMeters = Ref.Hull("tv_tender", "service_reach_cm") / 100
            };

            int miningCrew = 0;
            int combatCrew = 0;
            for (int i = 0; i < WavePWCrewOffers.Length; i++)
            {
                var c = WavePWCrewOffers[i];
                var row = new SortieCrewRosterRow
                {
                    Id = c.Id,
                    Name = c.Name,
                    PortId = c.PortId,
                    RoomLabel = c.RoomLabel,
                    MissionScope = c.MissionScope,
                    HiringFeeMinor = c.HiringFeeMinor,
                    IsAtCurrentPort = string.Equals(localPortId, c.PortId, StringComparison.OrdinalIgnoreCase),
                    Note = c.Note
                };
                bool hasMining = false;
                bool hasCombat = false;
                for (int d = 0; d < c.Duties.Length; d++)
                {
                    row.Duties.Add(c.Duties[d]);
                    if (c.Duties[d] == "mining") hasMining = true;
                    if (c.Duties[d] == "combat") hasCombat = true;
                }
                if (hasMining) miningCrew++;
                if (hasCombat) combatCrew++;
                plan.CrewRows.Add(row);
            }

            int affordableFleet = 0;
            SupportVehicleLeaseRow tenderRow = null;
            SupportVehicleLeaseRow wreckerRow = null;
            for (int i = 0; i < WavePWOccatorFleet.Length; i++)
            {
                var v = WavePWOccatorFleet[i];
                long upfront = v.FeeMinor + v.DepositMinor;
                bool affordable = cashMinor >= upfront;
                if (affordable) affordableFleet++;
                var row = new SupportVehicleLeaseRow
                {
                    Word = v.Word,
                    Label = v.Label,
                    Pool = v.Pool,
                    FeeMinor = v.FeeMinor,
                    DepositMinor = v.DepositMinor,
                    UpfrontTotalMinor = upfront,
                    TermIcDays = v.TermIcDays,
                    DryMassTonnes = v.DryMassTonnes,
                    TowRatingTonnes = v.TowRatingTonnes,
                    StoresKg = v.StoresKg,
                    StoresLiters = v.StoresLiters,
                    Gated = v.Gated,
                    AffordableNow = affordable
                };
                plan.FleetRows.Add(row);
                if (v.Word == "tender") tenderRow = row;
                if (v.Word == "wrecker") wreckerRow = row;
            }

            long tenderUpfront = tenderRow.UpfrontTotalMinor;
            bool canAffordTender = tenderRow.AffordableNow;
            string tenderStores = $"{Tonnes(tenderRow.StoresKg)}t/{Tonnes(tenderRow.StoresLiters)}kL";

            plan.MiningCrewCount = miningCrew;
            plan.CombatCrewCount = combatCrew;
            plan.AffordableFleetCount = affordableFleet;
            plan.CanAffordTender = canAffordTender;
            plan.TenderUpfrontMinor = tenderUpfront;

            if (isAtCeres && canAffordTender)
            {
                plan.Status = "ceres_full_support_ready";
                plan.StatusLabel = $"Ceres Ready ({affordableFleet}/4 TVs Funded)";
                plan.AdvisoryNote = $"At Ceres Slack Line: 3 persistent crew (Ilya/Sana mining+recovery, Rook combat) hire at 0cr upfront, and cash covers {affordableFleet}/4 Occator support leases including Tender ({FormatMinorCreditsCompact(tenderUpfront)}: {tenderStores} stores, {plan.TenderServiceReachMeters}m reach, {tenderRow.TowRatingTonnes}t tow).";
            }
            else if (isAtCeres)
            {
                plan.Status = "ceres_crew_ready";
                plan.StatusLabel = "0cr Crew Ready · Build TV Deposit";
                long gap = Math.Max(0L, tenderUpfront - cashMinor);
                plan.AdvisoryNote = $"At Ceres Slack Line: hire Ilya/Sana (mining+recovery) or Rook (combat) at 0cr via +sortie/crew; need +{FormatMinorCreditsCompact(gap)} more for Tender lease ({FormatMinorCreditsCompact(tenderUpfront)} incl. {Ref.Credits(tenderRow.DepositMinor)} refundable deposit).";
            }
            else
            {
                plan.Status = "away_from_ceres";
                plan.StatusLabel = "Ceres Roster (3 Crew · 4 TVs)";
                plan.AdvisoryNote = $"Ceres Slack Line hosts {miningCrew} mining/recovery crew (Ilya operator, Sana commander) + {combatCrew} combat escort (Rook) at 0cr upfront; Occator Vehicle Shed leases Tender ({Ref.Credits(tenderUpfront)}: {tenderStores} field repair bin, {tenderRow.TowRatingTonnes}t tow, {plan.TenderServiceReachMeters}m reach) & Wrecker ({Ref.Credits(wreckerRow.UpfrontTotalMinor)}: {wreckerRow.TowRatingTonnes}t tow).";
            }

            return plan;
        }

        /// <summary>What a port asks to give back a held ship. All the ports ask the same.</summary>
        private static readonly long PortReleaseFeeMinor = Ref.Long("ports", "ceres", "release_fee_minor");
        private static readonly long LockerMinorPerTDay = Ref.Constant("locker_minor_per_t_day");

        private readonly struct PortServiceSpec
        {
            public readonly string PortId;
            public readonly string PortName;
            public readonly string Authority;
            public readonly long ReleaseFeeMinor;
            public readonly string WorkshopOperator;
            public readonly int WorkshopBerths;
            public readonly int WorkshopMultiplierPermille;
            public readonly int MedicalBeds;

            public PortServiceSpec(
                string portId, string portName, string authority, long releaseFeeMinor,
                string workshopOperator, int workshopBerths, int workshopMultiplierPermille, int medicalBeds)
            {
                PortId = portId;
                PortName = portName;
                Authority = authority;
                ReleaseFeeMinor = releaseFeeMinor;
                WorkshopOperator = workshopOperator;
                WorkshopBerths = workshopBerths;
                WorkshopMultiplierPermille = workshopMultiplierPermille;
                MedicalBeds = medicalBeds;
            }
        }

        private static readonly PortServiceSpec[] WavePWPortServices = new List<string>(Ref.MarketPortIds).ConvertAll(port => new PortServiceSpec(
            port, Ref.PortName(port), Ref.Text("ports", port, "authority"), Ref.Long("ports", port, "release_fee_minor"),
            Ref.At("ports", port, "facilities")["workshop"]["operator"].AsString(string.Empty), Ref.Shop(port, "workshop", "slots"),
            Ref.Shop(port, "workshop", "multiplier_permille"), Ref.Int("ports", port, "medical_beds"))).ToArray();

        /// <summary>The workshop's rate at a port, per mille of the base tariff, or 0 where there is no workshop (53a B-232).</summary>
        private static int WorkshopMultiplierAt(string portId) => Ref.Shop(portId, "workshop", "multiplier_permille");

        /// <summary>The label of a card on the port here, in flight and in the rooms of no port: the server names none (53a B-233, B-239).</summary>
        private const string NoPortHere = "No Port Here";

        private static readonly string NoWorkshopHere = $"There is no workshop here. Stickney works at {Ref.WorkshopRate("stickney")} of the base tariff and Ceres at {Ref.WorkshopRate("ceres")}.";

        private static int BerthsAt(string portId) => Ref.Shop(portId, "workshop", "slots");

        public static PortServicesAndReleaseFeePlan BuildPortServicesAndReleaseFeeAdvisor(
            TacSimTradeAndShipState trade,
            TacSimBayFacts bay = null)
        {
            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            if (string.IsNullOrEmpty(localPortId)) localPortId = "ceres";
            long cashMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;

            bool lockerOpen = trade != null && trade.PortLockerOpen;
            long lockerMassKg = trade != null ? Math.Max(0L, trade.PortLockerMassKg) : 0L;
            long startedTonnes = lockerMassKg > 0L ? (lockerMassKg + 999L) / 1000L : 0L;
            long lockerDailyRentMinor = lockerOpen
                ? (trade.PortLockerRateMinor > 0L ? trade.PortLockerRateMinor : startedTonnes * LockerMinorPerTDay)
                : 0L;
            long lockerRent7dMinor = lockerDailyRentMinor * 7L;
            long lockerArrearsMinor = lockerOpen ? Math.Max(0L, trade.PortLockerArrearsMinor) : 0L;

            long totalReserveNeeded = PortReleaseFeeMinor + lockerArrearsMinor;
            bool cashCoversReserve = cashMinor >= totalReserveNeeded;

            var plan = new PortServicesAndReleaseFeePlan
            {
                LocalPortId = localPortId,
                CashMinor = cashMinor,
                ReleaseFeeMinor = PortReleaseFeeMinor,
                LockerOpen = lockerOpen,
                LockerDailyRentMinor = lockerDailyRentMinor,
                LockerRent7dMinor = lockerRent7dMinor,
                LockerArrearsMinor = lockerArrearsMinor,
                TotalCashReserveNeededMinor = totalReserveNeeded,
                CashCoversReleaseAndArrears = cashCoversReserve,
                PlanWorkshopPortCommand = PlanTo(trade, "stickney", "ceres")
            };

            PortServiceTariffRow localSpec = null;
            for (int i = 0; i < WavePWPortServices.Length; i++)
            {
                var p = WavePWPortServices[i];
                bool isHere = string.Equals(p.PortId, localPortId, StringComparison.OrdinalIgnoreCase);
                var row = new PortServiceTariffRow
                {
                    PortId = p.PortId,
                    PortName = p.PortName,
                    Authority = p.Authority,
                    ReleaseFeeMinor = p.ReleaseFeeMinor,
                    WorkshopOperator = p.WorkshopOperator,
                    WorkshopBerths = p.WorkshopBerths,
                    WorkshopMultiplierPermille = p.WorkshopMultiplierPermille,
                    MedicalBeds = p.MedicalBeds,
                    IsCurrentPort = isHere
                };
                plan.Rows.Add(row);
                if (isHere) localSpec = row;
            }
            if (localSpec == null) localSpec = plan.Rows[0];

            plan.LocalPortName = localSpec.PortName;
            plan.LocalWorkshopBerths = localSpec.WorkshopBerths;
            plan.LocalWorkshopMultiplierPermille = localSpec.WorkshopMultiplierPermille;
            plan.LocalMedicalBeds = localSpec.MedicalBeds;

            long labor = (bay?.LaborMinor ?? 0L);
            long stickneyLabor = TacSimTradeAndShipState.RoundHalfUp((labor * (double)WorkshopMultiplierAt("stickney")) / Math.Max(WorkshopMultiplierAt("stickney"), localSpec.IsCurrentPort ? localSpec.WorkshopMultiplierPermille : 0));
            long stickneySavings = labor - stickneyLabor;
            plan.LaborQuoteMinor = labor;
            plan.StickneyLaborMinor = stickneyLabor;
            plan.StickneyLaborSavingsMinor = stickneySavings;

            if (lockerArrearsMinor > 0L || !cashCoversReserve)
            {
                plan.Status = "arrears_or_reserve_short";
                long gap = Math.Max(0L, totalReserveNeeded - cashMinor);
                plan.StatusLabel = lockerArrearsMinor > 0L
                    ? $"Arrears {FormatMinorCreditsCompact(lockerArrearsMinor)}"
                    : $"Release Reserve -{FormatMinorCreditsCompact(gap)}";
                plan.AdvisoryNote = lockerArrearsMinor > 0L
                    ? $"Locker holds {FormatMinorCreditsCompact(lockerArrearsMinor)} unpaid arrears (swept automatically on next credit inflow) plus {Ref.Credits(PortReleaseFeeMinor)} port captive release reserve = {FormatMinorCreditsCompact(totalReserveNeeded)} needed."
                    : $"Liquid cash {FormatMinorCreditsCompact(cashMinor)} is {FormatMinorCreditsCompact(gap)} below the {Ref.Credits(PortReleaseFeeMinor)} port captive release fee reserve (uniform across all {plan.Rows.Count} major ports).";
            }
            else if (stickneySavings > 0L)
            {
                plan.Status = "divert_stickney_saves";
                plan.StatusLabel = $"Save {FormatMinorCreditsCompact(stickneySavings)} @ Stickney";
                plan.AdvisoryNote = $"The labor of the quoted work, {FormatMinorCreditsCompact(labor)} here, is ~{FormatMinorCreditsCompact(stickneyLabor)} at Stickney Yards ({Ref.WorkshopRate("stickney")}, {BerthsAt("stickney")} berths): {FormatMinorCreditsCompact(stickneySavings)} less. Parts and rounds cost the same at every port.";
            }
            else if (localSpec.WorkshopBerths == 0)
            {
                plan.Status = "no_local_workshop";
                plan.StatusLabel = "No Local Workshop (0 Berths)";
                plan.AdvisoryNote = $"{localSpec.PortName} has no bay refit workshop or medical beds ({Ref.Credits(PortReleaseFeeMinor)} release fee reserve covered). Plan transit to Stickney Yards ({Ref.WorkshopRate("stickney")}, {BerthsAt("stickney")} berths) or Ceres ({Ref.WorkshopRate("ceres")}, {BerthsAt("ceres")} berths) for repairs.";
            }
            else
            {
                plan.Status = "services_covered";
                plan.StatusLabel = string.Equals(localSpec.PortId, "stickney", StringComparison.OrdinalIgnoreCase)
                    ? $"Stickney {Ref.WorkshopRate("stickney")} Best Rate"
                    : $"Reserve OK · {localSpec.WorkshopMultiplierPermille / 1000.0:0.##}x Yard";
                plan.AdvisoryNote = $"{localSpec.PortName}: {Ref.Credits(PortReleaseFeeMinor)} release reserve covered ({FormatMinorCreditsCompact(lockerDailyRentMinor)}/d locker rent). Stickney Yards Workshop runs {Ref.WorkshopRate("stickney")} ({BerthsAt("stickney")} berths, {Ref.Int("ports", "stickney", "medical_beds")} med beds) vs Ceres Occator {Ref.WorkshopRate("ceres")} ({BerthsAt("ceres")} berths, {Ref.Int("ports", "ceres", "medical_beds")} med beds) — labor is {(100.0 - WorkshopMultiplierAt("stickney") * 100.0 / WorkshopMultiplierAt("ceres")).ToString("0.0", CultureInfo.InvariantCulture)}% cheaper at Stickney.";
            }

            return plan;
        }

        // ── Wave PX: Ground Combat Vehicle Munitions Refit Cost Estimator + Co-op Charter Dormancy & Release Forfeit Guard ──

        private readonly struct GroundAmmoGoodSpec
        {
            public readonly string GoodSlug;
            public readonly string Label;
            public readonly string WorksRecipeId;
            public readonly int BatchOutputUnits;
            public readonly int UnitMassKg;
            public readonly int UnitVolumeL;

            public GroundAmmoGoodSpec(
                string goodSlug, string label, string worksRecipeId, int batchOutputUnits,
                int unitMassKg, int unitVolumeL)
            {
                GoodSlug = goodSlug;
                Label = label;
                WorksRecipeId = worksRecipeId;
                BatchOutputUnits = batchOutputUnits;
                UnitMassKg = unitMassKg;
                UnitVolumeL = unitVolumeL;
            }
        }

        /// <summary>The rounds of the ground units.</summary>
        private static readonly GroundAmmoGoodSpec[] WavePXGroundAmmoSpecs = Array.ConvertAll(new[] { "ap_30", "ball_762", "he_105", "missile" }, recipeId =>
        {
            var recipe = Ref.RecipeOf(recipeId);
            return new GroundAmmoGoodSpec(
                recipe.Output, recipe.Label, recipeId, recipe.OutputQty, Ref.GoodMassKg(recipe.Output), Ref.GoodVolumeL(recipe.Output));
        });

        private readonly struct GroundChassisAmmoLoadSpec
        {
            public readonly string ChassisId;
            public readonly string Label;
            public readonly int Ap30Qty;
            public readonly int Ball762Boxes;
            public readonly int He105Qty;
            public readonly int MissileQty;

            public GroundChassisAmmoLoadSpec(
                string chassisId, string label, int ap30Qty, int ball762Boxes, int he105Qty, int missileQty)
            {
                ChassisId = chassisId;
                Label = label;
                Ap30Qty = ap30Qty;
                Ball762Boxes = ball762Boxes;
                He105Qty = he105Qty;
                MissileQty = missileQty;
            }
        }

        /// <summary>The full magazines of each kind of hull. A laser tank and the Mk2 biped keep the 105 mm gun beside the laser.</summary>
        private static readonly GroundChassisAmmoLoadSpec[] WavePXGroundChassisLoads = Array.ConvertAll(
            new[] { ("scout_mk1", "Mk1 Scout Car"), ("line_tank", "Line Tank / Escort / Biped"), ("heavy_mk1", "Mk1 Heavy Tank"), ("line_tank_laser", "Laser Tank / Biped Mk2") },
            hull => new GroundChassisAmmoLoadSpec(
                hull.Item1, hull.Item2, Ref.Rounds(hull.Item1, "ammo_ap_30"), Ref.Rounds(hull.Item1, "ammo_ball_762"),
                Ref.Rounds(hull.Item1, "ammo_he_105"), Ref.Rounds(hull.Item1, "ammo_missile")));

        public static GroundMunitionsRefitPlan BuildGroundMunitionsRefitAdvisor(TacSimTradeAndShipState trade)
        {
            var stowed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        stowed[s] = stowed.TryGetValue(s, out int prev) ? prev + q : q;
                }
            }
            if (trade?.PortLockerItems != null)
            {
                for (int i = 0; i < trade.PortLockerItems.Count; i++)
                {
                    var c = trade.PortLockerItems[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        stowed[s] = stowed.TryGetValue(s, out int prev) ? prev + q : q;
                }
            }

            long worksBatchBom =
                CostOfNeed(trade, "structural_alloys", 1) + CostOfNeed(trade, "carbon_ore", 1) + CostOfNeed(trade, "volatiles", 1);

            var plan = new GroundMunitionsRefitPlan
            {
                WorksBatchBomMinor = worksBatchBom
            };

            var ammoBySlug = new Dictionary<string, GroundAmmoCraftRow>(StringComparer.OrdinalIgnoreCase);
            int totalStowed = 0;

            for (int i = 0; i < WavePXGroundAmmoSpecs.Length; i++)
            {
                var spec = WavePXGroundAmmoSpecs[i];
                long mktBatch = CostOfNeed(trade, spec.GoodSlug, spec.BatchOutputUnits);
                long worksUnit = (worksBatchBom + spec.BatchOutputUnits - 1L) / spec.BatchOutputUnits;
                long savings = mktBatch - worksBatchBom;
                int held = stowed.TryGetValue(spec.GoodSlug, out int hq) ? hq : 0;
                totalStowed += held;

                var row = new GroundAmmoCraftRow
                {
                    GoodSlug = spec.GoodSlug,
                    Label = spec.Label,
                    WorksRecipeId = spec.WorksRecipeId,
                    BatchOutputUnits = spec.BatchOutputUnits,
                    MarketBatchValueMinor = mktBatch,
                    WorksBatchBomMinor = worksBatchBom,
                    WorksUnitBomMinor = worksUnit,
                    BatchSavingsMinor = savings,
                    StowedUnits = held
                };
                plan.AmmoRows.Add(row);
                ammoBySlug[spec.GoodSlug] = row;
            }

            var sortedAmmo = new List<GroundAmmoCraftRow>(plan.AmmoRows);
            sortedAmmo.Sort((a, b) =>
            {
                int cmp = b.BatchSavingsMinor.CompareTo(a.BatchSavingsMinor);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.GoodSlug, b.GoodSlug);
            });
            var bestCraft = sortedAmmo[0];

            var ap30Row = ammoBySlug["ammo_ap_30"];
            var ballRow = ammoBySlug["ammo_ball_762"];
            var he105Row = ammoBySlug["ammo_he_105"];
            var missileRow = ammoBySlug["ammo_missile"];

            GroundChassisMunitionsRow scoutRow = null;
            GroundChassisMunitionsRow lineRow = null;
            GroundChassisMunitionsRow heavyRow = null;

            for (int i = 0; i < WavePXGroundChassisLoads.Length; i++)
            {
                var ch = WavePXGroundChassisLoads[i];
                long mktFull =
                    CostOfNeed(trade, "ammo_ap_30", ch.Ap30Qty) +
                    CostOfNeed(trade, "ammo_ball_762", ch.Ball762Boxes) +
                    CostOfNeed(trade, "ammo_he_105", ch.He105Qty) +
                    CostOfNeed(trade, "ammo_missile", ch.MissileQty);
                long worksFull =
                    ch.Ap30Qty * ap30Row.WorksUnitBomMinor +
                    ch.Ball762Boxes * ballRow.WorksUnitBomMinor +
                    ch.He105Qty * he105Row.WorksUnitBomMinor +
                    ch.MissileQty * missileRow.WorksUnitBomMinor;
                bool covered =
                    ap30Row.StowedUnits >= ch.Ap30Qty &&
                    ballRow.StowedUnits >= ch.Ball762Boxes &&
                    he105Row.StowedUnits >= ch.He105Qty &&
                    missileRow.StowedUnits >= ch.MissileQty;

                var cRow = new GroundChassisMunitionsRow
                {
                    ChassisId = ch.ChassisId,
                    Label = ch.Label,
                    FullLoadMarketMinor = mktFull,
                    FullLoadWorksBomMinor = worksFull,
                    FullLoadSavingsMinor = Math.Max(0L, mktFull - worksFull),
                    LoadMassKg = ch.Ap30Qty * 1 + ch.Ball762Boxes * 3 + ch.He105Qty * 21 + ch.MissileQty * 50,
                    LoadVolumeL = ch.Ap30Qty * 1 + ch.Ball762Boxes * 3 + ch.He105Qty * 30 + ch.MissileQty * 100,
                    StowedCoversFullLoad = covered
                };
                plan.ChassisRows.Add(cRow);
                if (ch.ChassisId == "scout_mk1") scoutRow = cRow;
                else if (ch.ChassisId == "line_tank") lineRow = cRow;
                else if (ch.ChassisId == "heavy_mk1") heavyRow = cRow;
            }

            plan.BestCraftAmmo = bestCraft;
            plan.ScoutFullLoadMarketMinor = scoutRow != null ? scoutRow.FullLoadMarketMinor : 0L;
            plan.LineTankFullLoadMarketMinor = lineRow != null ? lineRow.FullLoadMarketMinor : 0L;
            plan.HeavyTankFullLoadMarketMinor = heavyRow != null ? heavyRow.FullLoadMarketMinor : 0L;
            plan.TotalStowedGroundAmmoUnits = totalStowed;
            plan.QuoteWorksCommand = $"+works/quote {bestCraft.WorksRecipeId}";

            bool lineCovered = lineRow != null && lineRow.StowedCoversFullLoad;
            plan.Status = lineCovered ? "stowed_ready" : "restock";
            plan.StatusLabel = lineCovered
                ? $"Stowed Ready ({totalStowed}u)"
                : $"Batch Inputs {FormatMinorCreditsCompact(worksBatchBom)}, {BeforeWorksFee}";
            plan.AdvisoryNote = $"Full ammo loads at market: Scout {FormatMinorCreditsCompact(plan.ScoutFullLoadMarketMinor)}, Line Tank {FormatMinorCreditsCompact(plan.LineTankFullLoadMarketMinor)}, Heavy Tank {FormatMinorCreditsCompact(plan.HeavyTankFullLoadMarketMinor)}. Crafting {bestCraft.WorksRecipeId} at Works takes ~{FormatMinorCreditsCompact(worksBatchBom)} BOM {BeforeWorksFee} vs {FormatMinorCreditsCompact(bestCraft.MarketBatchValueMinor)} market. The quote has the fee.";

            return plan;
        }

        /// <summary>How long a Co-op ship may lie at a berth before the charter ends. An IC day is a real hour (24:1).</summary>
        private static readonly int CoopDormancyRealDays = Ref.Int("coop", "dormancy_real_days");
        private static readonly int CoopDormancyIcDays = CoopDormancyRealDays * 24;
        private const long CoopForfeitWarnMinor = 50000L;

        public static CoopDormancyAndReleaseGuardPlan BuildCoopDormancyAndReleaseGuard(
            TacSimTradeAndShipState trade,
            ParsedCoopStatement coop = null,
            TacSimBayFacts bay = null)
        {
            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            bool isAtCeres = string.Equals(localPortId, "ceres", StringComparison.OrdinalIgnoreCase);
            string charterStatus = (coop != null && coop.HasStatement) ? coop.CharterStatus : "unknown";

            int nonConsumableUnits = 0;
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (q > 0 && s != "propellant" && s != "provisions")
                        nonConsumableUnits += q;
                }
            }

            // Null when nobody has said.
            bool? hasOpenBayOrder = bay?.HasOpenOrder;

            int propTonnes = trade != null ? Math.Max(0, trade.TankTonnes) : 0;
            int provDays = trade != null ? Math.Max(0, trade.StoresCrewDays) : 0;
            long forfeitValueMinor = CostOfNeed(trade, "propellant", propTonnes) + CostOfNeed(trade, "provisions", provDays);

            var plan = new CoopDormancyAndReleaseGuardPlan
            {
                DormancyRealDays = CoopDormancyRealDays,
                DormancyIcDays = CoopDormancyIcDays,
                CharterStatus = charterStatus,
                IsAtCeres = isAtCeres,
                NonConsumableCargoUnits = nonConsumableUnits,
                HasOpenBayOrder = hasOpenBayOrder,
                PropellantTonnesAboard = propTonnes,
                ProvisionsDaysAboard = provDays,
                ForfeitValueMinor = forfeitValueMinor,
                PlanCeresCommand = PlanTo(trade, "ceres")
            };

            plan.Gates.Add(new CoopReleaseGateRow
            {
                GateId = "docked_ceres",
                Label = "Docked at Ceres Freeport",
                Passed = isAtCeres,
                Detail = isAtCeres
                    ? "Docked at Ceres (Co-op registry desk)"
                    : "Must return and dock at Ceres to hand back or release charter"
            });
            plan.Gates.Add(new CoopReleaseGateRow
            {
                GateId = "hold_empty",
                Label = "Empty Cargo Hold",
                Passed = nonConsumableUnits == 0,
                Detail = nonConsumableUnits == 0
                    ? "Cargo hold empty"
                    : $"{nonConsumableUnits}u cargo still stowed (must unload before release)"
            });
            plan.Gates.Add(new CoopReleaseGateRow
            {
                GateId = "bay_clear",
                Label = "No Open Bay Work",
                Passed = hasOpenBayOrder == false,
                Detail = hasOpenBayOrder == null
                    ? "Whether there is open bay work is unknown"
                    : hasOpenBayOrder == true
                    ? "Open bay work order must finish or be canceled first"
                    : "No open bay work order (return any leased bay rigs before +coop/release)"
            });

            int blockers = 0;
            var blockedNames = new List<string>();
            for (int i = 0; i < plan.Gates.Count; i++)
            {
                if (!plan.Gates[i].Passed)
                {
                    blockers++;
                    blockedNames.Add(plan.Gates[i].Label);
                }
            }
            plan.BlockerCount = blockers;

            if (string.Equals(charterStatus, "bought_out", StringComparison.OrdinalIgnoreCase))
            {
                plan.Status = "graduated_or_owned";
                plan.StatusLabel = "Graduated · Dormancy Immune";
                plan.AdvisoryNote = $"Charter bought out — hull title is yours and exempt from the {CoopDormancyRealDays} real-day ({CoopDormancyIcDays} IC-day) Co-op dormancy recall clock.";
            }
            else if ((coop != null && coop.NoCharter) || string.Equals(charterStatus, "ended", StringComparison.OrdinalIgnoreCase))
            {
                plan.Status = "no_active_charter";
                plan.StatusLabel = "No Active Charter";
                plan.AdvisoryNote = $"No live First Captain charter detected. Co-op charters recall after {CoopDormancyRealDays} real days ({CoopDormancyIcDays} IC days) without departure; stake stays yours while fuel & stores stay with the hull.";
            }
            else if (blockers > 0)
            {
                plan.Status = "release_blocked";
                plan.StatusLabel = $"{blockers} Release Gate(s) Open";
                plan.AdvisoryNote = $"Charter recall/release clock is {CoopDormancyRealDays} real days ({CoopDormancyIcDays} IC days) without departure; {blockers} return gate(s) open ({string.Join(", ", blockedNames)}). Onboard fuel ({propTonnes}t) + stores ({provDays}d) worth {FormatMinorCreditsCompact(forfeitValueMinor)} would stay with the hull.";
            }
            else if (forfeitValueMinor >= CoopForfeitWarnMinor)
            {
                plan.Status = "high_forfeit_exposure";
                plan.StatusLabel = $"Forfeit Risk {FormatMinorCreditsCompact(forfeitValueMinor)}";
                plan.AdvisoryNote = $"Docked at Ceres with empty hold, but {propTonnes}t fuel + {provDays}d stores ({FormatMinorCreditsCompact(forfeitValueMinor)}) are forfeit inside the hull on +coop/release or {CoopDormancyRealDays}d ({CoopDormancyIcDays} IC-day) dormancy recall — burn down or depart first!";
            }
            else
            {
                plan.Status = "release_ready_low_forfeit";
                plan.StatusLabel = "Release Ready · Low Forfeit";
                plan.AdvisoryNote = $"Co-op charter recalls after {CoopDormancyRealDays} real days ({CoopDormancyIcDays} IC days) without a departure (your stake stays yours, but {propTonnes}t fuel + {provDays}d stores = {FormatMinorCreditsCompact(forfeitValueMinor)} stay aboard). All Ceres return gates are clear.";
            }

            return plan;
        }

        // ── Wave PY: Multi-Port Refinery & Process Mill Feedstock Arbitrage + Sensor & EW Refit Pod Comparison Advisor ──

        private readonly struct ProcessMillFeedstockSpec
        {
            public readonly string Id;
            public readonly string PortId;
            public readonly string PortName;
            public readonly string OrgName;
            public readonly string FeedstockSlug;
            public readonly string OutputSummary;
            public readonly long AuthoredBidMinor;
            public readonly int IntakeCap;
            public readonly int RefreshPerIcDay;
            public readonly long CheapestSourceAskMinor;

            public ProcessMillFeedstockSpec(
                string id, string portId, string portName, string orgName, string feedstockSlug,
                string outputSummary, long authoredBidMinor, int intakeCap, int refreshPerIcDay, long cheapestSourceAskMinor)
            {
                Id = id;
                PortId = portId;
                PortName = portName;
                OrgName = orgName;
                FeedstockSlug = feedstockSlug;
                OutputSummary = outputSummary;
                AuthoredBidMinor = authoredBidMinor;
                IntakeCap = intakeCap;
                RefreshPerIcDay = refreshPerIcDay;
                CheapestSourceAskMinor = cheapestSourceAskMinor;
            }
        }

        /// <summary>The houses past Ceres that buy what their own mills take. Kasei's volatiles are sold on.</summary>
        private static readonly ProcessMillFeedstockSpec[] WavePYProcessMills =
        {
            ProcessMill("stickney", "strategic_ore"),
            ProcessMill("luna", "strategic_ore"),
            ProcessMill("stickney", "metals"),
            ProcessMill("luna", "metals"),
            ProcessMill("stickney", "volatiles"),
            ProcessMill("luna", "carbon_feedstock"),
            ProcessMill("titan", "carbon_ore")
        };

        private static ProcessMillFeedstockSpec ProcessMill(string port, string good)
        {
            string Count(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
            var mill = Ref.At("ports", port, "mills").AsArray().Find(row => row["takes"].AsString() == good || row["with"].AsString() == good);
            // Of two houses that bid, the one whose mill takes the good.
            var bid = Ref.PostedBids(port).Find(row => row.Good == good && row.Org == mill?["org"].AsString()) ?? Ref.PostedBid(port, good);
            string makes = mill == null
                ? $"Sold on, not milled ({Count(bid.Cap)}t cap)"
                : $"{mill["in_qty"].AsInt()} {mill["takes"].AsString()}{(mill["with"].IsNull ? string.Empty : $" + {mill["with_qty"].AsInt()} {mill["with"].AsString()}")} -> {Count(mill["out_qty"].AsInt())} {mill["makes"].AsString()}";
            return new ProcessMillFeedstockSpec(
                $"{port}_{(good == "strategic_ore" ? "strategic" : good)}", port, Ref.PortName(port), bid.Buyer, good, makes,
                bid.PriceMinor, bid.Cap, bid.PerIcDay, Ref.BestPostedAsk(good, out _));
        }

        private static long StrategicAt(string port) => Ref.PostedBid(port, "strategic_ore").PriceMinor;

        public static ProcessMillFeedstockPlan BuildProcessMillFeedstockAdvisor(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            var stowed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        stowed[s] = stowed.TryGetValue(s, out int prev) ? prev + q : q;
                }
            }
            if (trade?.PortLockerItems != null)
            {
                for (int i = 0; i < trade.PortLockerItems.Count; i++)
                {
                    var c = trade.PortLockerItems[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        stowed[s] = stowed.TryGetValue(s, out int prev) ? prev + q : q;
                }
            }

            var plan = new ProcessMillFeedstockPlan();
            for (int i = 0; i < WavePYProcessMills.Length; i++)
            {
                var m = WavePYProcessMills[i];
                if (!(BidAtPort(trade, m.PortId, m.FeedstockSlug, new PricedUnits(m.AuthoredBidMinor, m.IntakeCap)) is PricedUnits millBid)) continue;
                long effBid = millBid.UnitMinor;
                long srcAsk = SourceUnitMinor(trade, m.FeedstockSlug, m.RefreshPerIcDay > 0 ? m.RefreshPerIcDay : m.IntakeCap) ?? m.CheapestSourceAskMinor;
                long spread = effBid - srcAsk;
                long dailyVal = spread > 0L ? spread * m.RefreshPerIcDay : 0L;
                int qty = stowed.TryGetValue(m.FeedstockSlug, out int hq) ? hq : 0;

                plan.Rows.Add(new ProcessMillFeedstockRow
                {
                    Id = m.Id,
                    PortId = m.PortId,
                    PortName = m.PortName,
                    OrgName = m.OrgName,
                    FeedstockSlug = m.FeedstockSlug,
                    OutputSummary = m.OutputSummary,
                    EffectiveBidMinor = effBid,
                    SourceAskMinor = srcAsk,
                    UnitSpreadMinor = spread,
                    IntakeCap = m.IntakeCap,
                    RefreshPerIcDay = m.RefreshPerIcDay,
                    DailySpreadValueMinor = dailyVal,
                    StowedQty = qty,
                    StowedRevenueMinor = Math.Min(qty, millBid.Quantity) * effBid,
                    PlanCommand = PlanTo(trade, m.PortId)
                });
            }

            plan.Rows.Sort((a, b) =>
            {
                int cmp = b.DailySpreadValueMinor.CompareTo(a.DailySpreadValueMinor);
                if (cmp != 0) return cmp;
                cmp = b.UnitSpreadMinor.CompareTo(a.UnitSpreadMinor);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Id, b.Id);
            });

            var top = plan.Rows.Count > 0 ? plan.Rows[0] : null;
            ProcessMillFeedstockRow matched = null;
            for (int i = 0; i < plan.Rows.Count; i++)
            {
                var r = plan.Rows[i];
                if (r.StowedQty <= 0) continue;
                if (matched == null || r.StowedRevenueMinor > matched.StowedRevenueMinor ||
                    (r.StowedRevenueMinor == matched.StowedRevenueMinor && r.EffectiveBidMinor > matched.EffectiveBidMinor))
                {
                    matched = r;
                }
            }

            var target = matched ?? top;
            plan.TopArbitrageRow = top;
            plan.MatchedStowedRow = matched;
            plan.PlanBestMillCommand = target?.PlanCommand ?? string.Empty;
            if (target != null) plan.CheckDepthCommand = $"+market/depth tacsim:{target.FeedstockSlug}";

            if (matched != null)
            {
                plan.Status = "stowed_mill_match";
                plan.StatusLabel = $"Stowed Mill Match ({FormatMinorCreditsCompact(matched.StowedRevenueMinor)})";
                plan.AdvisoryNote = $"Your {matched.StowedQty}t {matched.FeedstockSlug} fetches {FormatMinorCreditsCompact(matched.EffectiveBidMinor)}/t ({FormatMinorCreditsCompact(matched.StowedRevenueMinor)} total) at {matched.OrgName} ({matched.PortName}: {matched.OutputSummary}).";
            }
            else if (top == null)
            {
                plan.StatusLabel = "No Mill Bids Now";
                plan.AdvisoryNote = "No mill past Ceres has a bid in the bulletin now.";
            }
            else
            {
                // The two posted bids are compared only while no live one is read.
                string strategicNote = trade != null && trade.HasMarketBulletin
                    ? string.Empty
                    : $" Stickney also pays {Ref.Credits(StrategicAt("stickney"))}/t for strategic_ore (+{Ref.Credits(StrategicAt("stickney") - StrategicAt("ceres"))} vs Ceres).";
                string topIntake = top.RefreshPerIcDay > 0
                    ? $"{top.RefreshPerIcDay}t/d intake"
                    : $"takes {top.IntakeCap.ToString("N0", CultureInfo.InvariantCulture)} t, no refill";
                plan.Status = "mill_arbitrage_open";
                plan.StatusLabel = $"Top Mill +{FormatMinorCreditsCompact(Math.Max(0L, top.UnitSpreadMinor))}/t";
                plan.AdvisoryNote = $"Top outer-port mill spread: {top.FeedstockSlug} to {top.OrgName} ({top.PortName}) @ {FormatMinorCreditsCompact(top.EffectiveBidMinor)}/t (+{FormatMinorCreditsCompact(Math.Max(0L, top.UnitSpreadMinor))}/t, {topIntake}).{strategicNote}";
            }

            return plan;
        }

        private readonly struct SensorEwPodSpec
        {
            public readonly string PartId;
            public readonly string ShortId;
            public readonly string Label;
            public readonly string WorksRecipeId;
            public readonly int BatchOutputUnits;
            public readonly int WorkUnits;
            public readonly int StrategicOreQty;
            public readonly int BoardsQty;
            public readonly int PartsQty;
            public readonly long RefMinor;
            public readonly long VendorBuybackMinor;
            public readonly int MassKg;
            public readonly int VolumeL;
            public readonly string TacticalSummary;

            public SensorEwPodSpec(
                string partId, string shortId, string label, string worksRecipeId,
                int batchOutputUnits, int workUnits, int strategicOreQty, int boardsQty, int partsQty,
                long refMinor, long vendorBuybackMinor, int massKg, int volumeL, string tacticalSummary)
            {
                PartId = partId;
                ShortId = shortId;
                Label = label;
                WorksRecipeId = worksRecipeId;
                BatchOutputUnits = batchOutputUnits;
                WorkUnits = workUnits;
                StrategicOreQty = strategicOreQty;
                BoardsQty = boardsQty;
                PartsQty = partsQty;
                RefMinor = refMinor;
                VendorBuybackMinor = vendorBuybackMinor;
                MassKg = massKg;
                VolumeL = volumeL;
                TacticalSummary = tacticalSummary;
            }
        }

        private static string SightWords(string sight) =>
            $"{Ref.Int("sensors", sight, "range_cells") * 10}m range, {Ref.Int("sensors", sight, "attenuation")} atten, {Ref.Int("sensors", sight, "classify_ms") / 1000}s classify; {Ref.Int("sensors", sight, "heavy_woods_permille")}‰";

        private static SensorEwPodSpec EwPod(string shortId, string label, string recipeId, string tacticalSummary)
        {
            var recipe = Ref.RecipeOf(recipeId);
            return new SensorEwPodSpec(
                recipe.Output, shortId, label, recipeId, recipe.OutputQty, recipe.WorkUnits, recipe.StrategicOre, recipe.Boards, recipe.Parts,
                recipe.PartPrice, recipe.PartBuyback, recipe.PartMassKg, recipe.PartVolumeL, tacticalSummary);
        }

        /// <summary>The sights and pods: how far each sees in meters, how much cover it sees through, and how long it takes to name a unit.</summary>
        private static readonly SensorEwPodSpec[] WavePYSensorEwPods =
        {
            EwPod("visual_mk1", "Mk1 Visual Sight", "sight_visual", SightWords("visual_mk1") + " heavy woods sig"),
            EwPod("thermal_mk1", "Mk1 Thermal Sight", "sight_thermal", SightWords("thermal_mk1") + " heavy woods (sees through foliage)"),
            EwPod("ecm_mk1", "Mk1 ECM Jamming Pod", "pod_ecm", $"{Ref.Int("sensors", "ecm_mk1", "jamming", "radius_cells") * 10}m bubble, -{Ref.Int("sensors", "ecm_mk1", "jamming", "attenuation_cost")} atten, {Ref.Int("sensors", "ecm_mk1", "jamming", "signature_permille")}‰ sig clamp (540m visual cut to 81m)"),
            EwPod("eccm_mk1", "Mk1 ECCM Filter Pod", "pod_eccm", $"+{Ref.Int("sensors", "eccm_mk1", "recovery", "attenuation_recovery")} atten recovery (negates 1 ECM pod), +{Ref.Int("sensors", "eccm_mk1", "recovery", "signature_recovery_permille")}‰ sig recovery (81m -> 121m)")
        };

        public static SensorEwRefitPlan BuildSensorEwRefitAdvisor(TacSimTradeAndShipState trade)
        {
            var stowed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var c = trade.CargoLots[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        stowed[s] = stowed.TryGetValue(s, out int prev) ? prev + q : q;
                }
            }
            if (trade?.PortLockerItems != null)
            {
                for (int i = 0; i < trade.PortLockerItems.Count; i++)
                {
                    var c = trade.PortLockerItems[i];
                    string s = (c.GoodId ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    int q = Math.Max(0, c.Quantity);
                    if (!string.IsNullOrEmpty(s) && q > 0)
                        stowed[s] = stowed.TryGetValue(s, out int prev) ? prev + q : q;
                }
            }

            var plan = new SensorEwRefitPlan();
            int totalStowed = 0;
            long stowedValue = 0L;

            for (int i = 0; i < WavePYSensorEwPods.Length; i++)
            {
                var p = WavePYSensorEwPods[i];
                long batchBom = CostOfNeed(trade, "strategic_ore", p.StrategicOreQty)
                    + CostOfNeed(trade, "instrument_boards", p.BoardsQty) + CostOfNeed(trade, "industrial_parts", p.PartsQty);
                long unitBom = (batchBom + p.BatchOutputUnits - 1L) / p.BatchOutputUnits;
                long margin = p.VendorBuybackMinor * p.BatchOutputUnits - batchBom;
                int qty = stowed.TryGetValue(p.PartId, out int hq) ? hq : 0;
                totalStowed += qty;
                stowedValue += qty * p.VendorBuybackMinor;

                plan.Rows.Add(new SensorEwPodRow
                {
                    PartId = p.PartId,
                    ShortId = p.ShortId,
                    Label = p.Label,
                    WorksRecipeId = p.WorksRecipeId,
                    BatchOutputUnits = p.BatchOutputUnits,
                    WorkUnits = p.WorkUnits,
                    BatchBomMinor = batchBom,
                    UnitCraftBomMinor = unitBom,
                    RefMinor = p.RefMinor,
                    VendorBuybackMinor = p.VendorBuybackMinor,
                    BatchBuybackMarginMinor = margin,
                    MassKg = p.MassKg,
                    VolumeL = p.VolumeL,
                    StowedQty = qty,
                    TacticalSummary = p.TacticalSummary
                });
            }

            var sorted = new List<SensorEwPodRow>(plan.Rows);
            sorted.Sort((a, b) =>
            {
                int cmp = b.BatchBuybackMarginMinor.CompareTo(a.BatchBuybackMarginMinor);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.ShortId, b.ShortId);
            });
            var topPod = sorted[0];

            plan.TopCraftPod = topPod;
            plan.TotalStowedPods = totalStowed;
            plan.StowedBuybackValueMinor = stowedValue;
            plan.QuoteTopPodCommand = $"+works/quote {topPod.WorksRecipeId}";

            if (totalStowed > 0)
            {
                plan.Status = "stowed_pods_liquidate";
                plan.StatusLabel = $"{totalStowed} Pod(s) Stowed ({FormatMinorCreditsCompact(stowedValue)})";
                plan.AdvisoryNote = $"You hold {totalStowed} sensor/EW pod(s) worth {FormatMinorCreditsCompact(stowedValue)} at the vendors' posted buyback (Occator/Stickney Yards accept 1/IC day, cap {PartBuybackCap} per part) or fit via +bay ship.";
            }
            else
            {
                plan.Status = "works_pod_margin";
                plan.StatusLabel = $"{topPod.Label}: {FormatMinorCreditsCompact(topPod.UnitCraftBomMinor)}/Pod {BeforeWorksFee}";
                plan.AdvisoryNote = $"Works batch {topPod.WorksRecipeId} yields {topPod.BatchOutputUnits}x {topPod.Label} for {FormatMinorCreditsCompact(topPod.BatchBomMinor)} BOM {BeforeWorksFee} ({FormatMinorCreditsCompact(topPod.UnitCraftBomMinor)}/pod vs {FormatMinorCreditsCompact(topPod.VendorBuybackMinor)} vendor buyback, {FormatMinorCreditsCompact(topPod.RefMinor)} ref). ECM cuts visual 540m -> 81m; ECCM restores 121m.";
            }

            return plan;
        }

        // ── Wave PZ: Bulk Cargo Density Cube-Out vs Weigh-Out Optimizer + Heavy Recovery & Salvage Fleet Comparison Advisor ──

        private readonly struct CargoDensityGoodSpec
        {
            public readonly string GoodSlug;
            public readonly string Label;
            public readonly int VolLPerTonne;

            public CargoDensityGoodSpec(string goodSlug, string label, int volLPerTonne)
            {
                GoodSlug = goodSlug;
                Label = label;
                VolLPerTonne = volLPerTonne;
            }
        }

        /// <summary>What a tonne of each good takes in the hold, the densest first.</summary>
        private static readonly CargoDensityGoodSpec[] WavePZCargoDensities = Array.ConvertAll(
            new[]
            {
                ("structural_alloys", "Structural Alloys"), ("metals", "Metal Concentrate"), ("metal_ore", "Metal Ore"),
                ("carbon_feedstock", "Carbon Feedstock"), ("strategic_ore", "Strategic Ore"), ("ice_ore", "Ice Ore"), ("carbon_ore", "Carbon Ore"),
                ("volatiles", "Volatiles (Ice)"), ("industrial_parts", "Industrial Parts"), ("instrument_boards", "Instrument Boards")
            },
            good => new CargoDensityGoodSpec(good.Item1, good.Item2, Ref.GoodVolumeL(good.Item1)));

        /// <summary>Kilograms as tonnes, with a part only where there is one: `2.7`, `36`.</summary>
        private static string Tonnes(long kg) => (kg / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);

        private static string PerTonne(string good) => Ref.GoodVolumeL(good).ToString("N0", CultureInfo.InvariantCulture) + " L/t";

        private static BalancedCargoPairSplit SolveBalancedDensitySplit(
            string pairId, string laneLabel,
            string denseGood, string bulkyGood,
            int capTonnes, long capL)
        {
            int denseLPerT = Ref.GoodVolumeL(denseGood);
            int bulkyLPerT = Ref.GoodVolumeL(bulkyGood);
            long denom = Math.Max(1L, bulkyLPerT - denseLPerT);
            long numer = (long)bulkyLPerT * capTonnes - capL;
            int rawDense = numer > 0L ? (int)((numer + denom - 1L) / denom) : 0;
            int denseTonnes = Math.Max(0, Math.Min(capTonnes, rawDense));
            int bulkyTonnes = Math.Max(0, capTonnes - denseTonnes);
            int totalTonnes = denseTonnes + bulkyTonnes;
            long totalVolumeL = (long)denseTonnes * denseLPerT + (long)bulkyTonnes * bulkyLPerT;
            int soloBulkyMax = (int)Math.Min(capTonnes, capL / bulkyLPerT);
            return new BalancedCargoPairSplit
            {
                PairId = pairId,
                LaneLabel = laneLabel,
                DenseGood = denseGood,
                BulkyGood = bulkyGood,
                DenseTonnes = denseTonnes,
                BulkyTonnes = bulkyTonnes,
                TotalTonnes = totalTonnes,
                TotalVolumeL = totalVolumeL,
                SoloBulkyMaxTonnes = soloBulkyMax,
                ExtraTonnesUtilized = Math.Max(0, totalTonnes - soloBulkyMax)
            };
        }

        public static CargoDensityCubeOutPlan BuildCargoDensityCubeOutOptimizer(TacSimTradeAndShipState trade)
        {
            string hull = ShipUnitKey(trade) == "dray_p" ? "dray_p" : "dray";
            long defaultCapKg = Ref.Hull(hull, "cargo_kg");
            long defaultCapL = Ref.Hull(hull, "cargo_l");

            long capKg = (trade != null && trade.HoldMassLimitKg > 0L) ? trade.HoldMassLimitKg : defaultCapKg;
            long capL = (trade != null && trade.HoldVolumeLimitL > 0L) ? trade.HoldVolumeLimitL : defaultCapL;
            int holdCapTonnes = (int)Math.Max(1L, capKg / 1000L);
            int holdNeutralLPerT = TacSimTradeAndShipState.RoundHalfUpInt(capL / (double)holdCapTonnes);

            long liveCargoKg = trade != null ? Math.Max(0L, trade.HoldMassKg) : 0L;
            long liveCargoL = trade != null ? Math.Max(0L, trade.HoldVolumeL) : 0L;
            int? liveDensity = (liveCargoKg > 0L && liveCargoL > 0L)
                ? TacSimTradeAndShipState.RoundHalfUpInt((liveCargoL * 1000.0) / liveCargoKg)
                : (int?)null;

            var plan = new CargoDensityCubeOutPlan
            {
                HoldCapTonnes = holdCapTonnes,
                HoldCapL = capL,
                HoldNeutralLPerT = holdNeutralLPerT,
                LiveCargoKg = liveCargoKg,
                LiveCargoL = liveCargoL,
                LiveDensityLPerT = liveDensity
            };

            for (int i = 0; i < WavePZCargoDensities.Length; i++)
            {
                var g = WavePZCargoDensities[i];
                int soloMax = (int)Math.Min(holdCapTonnes, capL / g.VolLPerTonne);
                int massPct = TacSimTradeAndShipState.RoundHalfUpInt((soloMax * 100.0) / holdCapTonnes);
                int volPct = Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt(((long)soloMax * g.VolLPerTonne * 100.0) / capL));
                string kind = g.VolLPerTonne > holdNeutralLPerT
                    ? "cube_out"
                    : (g.VolLPerTonne < holdNeutralLPerT ? "weigh_out" : "balanced");
                plan.GoodRows.Add(new CargoDensityGoodRow
                {
                    GoodSlug = g.GoodSlug,
                    Label = g.Label,
                    VolLPerTonne = g.VolLPerTonne,
                    SoloMaxTonnes = soloMax,
                    MassUtilPct = massPct,
                    VolumeUtilPct = volPct,
                    LimitKind = kind
                });
            }

            var outSplit = SolveBalancedDensitySplit("ceres_stickney", "Ceres -> Stickney", "metals", "volatiles", holdCapTonnes, capL);
            var retSplit = SolveBalancedDensitySplit("stickney_ceres", "Stickney -> Ceres", "structural_alloys", "industrial_parts", holdCapTonnes, capL);
            var lunaSplit = SolveBalancedDensitySplit("luna_deimos", "Luna -> Deimos", "structural_alloys", "instrument_boards", holdCapTonnes, capL);
            plan.PairSplits.Add(outSplit);
            plan.PairSplits.Add(retSplit);
            plan.PairSplits.Add(lunaSplit);

            if (liveDensity.HasValue)
            {
                if (liveDensity.Value > holdNeutralLPerT + 200)
                {
                    plan.Status = "hold_cubing_out";
                    plan.StatusLabel = $"Cubing Out ({liveDensity.Value} L/t)";
                    plan.AdvisoryNote = $"Current cargo averages {liveDensity.Value} L/t vs {holdNeutralLPerT} L/t hold ratio — volume will cap before mass. Top off remaining capacity with dense alloys ({PerTonne("structural_alloys")}), metals ({PerTonne("metals")}), or carbon_feedstock ({PerTonne("carbon_feedstock")}).";
                }
                else if (liveDensity.Value < holdNeutralLPerT - 200)
                {
                    plan.Status = "hold_weighing_out";
                    plan.StatusLabel = $"Weighing Out ({liveDensity.Value} L/t)";
                    plan.AdvisoryNote = $"Current cargo averages {liveDensity.Value} L/t vs {holdNeutralLPerT} L/t hold ratio — mass will cap with spare cubic volume. Pair with bulky industrial_parts ({PerTonne("industrial_parts")}), boards ({PerTonne("instrument_boards")}), or volatiles ({PerTonne("volatiles")}).";
                }
                else
                {
                    plan.Status = "hold_balanced";
                    plan.StatusLabel = $"Balanced Hold ({liveDensity.Value} L/t)";
                    plan.AdvisoryNote = $"Current hold density ({liveDensity.Value} L/t) closely matches your {holdNeutralLPerT} L/t hold ratio — maximizing both tonnage and cubic volume simultaneously.";
                }
            }
            else
            {
                plan.Status = "empty_pairing_ready";
                plan.StatusLabel = $"Hold {holdNeutralLPerT} L/t · Pair {retSplit.DenseTonnes}t/{retSplit.BulkyTonnes}t";
                plan.AdvisoryNote = $"{holdCapTonnes}t/{TacSimTradeAndShipState.RoundHalfUp(capL / 1000.0)}m3 hold ({holdNeutralLPerT} L/t neutral): solo industrial_parts cubes out at {retSplit.SoloBulkyMaxTonnes}t & boards at {lunaSplit.SoloBulkyMaxTonnes}t. Pair {retSplit.DenseTonnes}t alloys + {retSplit.BulkyTonnes}t parts (Stickney->Ceres) or {outSplit.DenseTonnes}t metals + {outSplit.BulkyTonnes}t volatiles (Ceres->Stickney) for 100% mass & volume!";
            }

            return plan;
        }

        private readonly struct RecoveryAssetTierSpec
        {
            public readonly string Id;
            public readonly string Label;
            public readonly string AcquisitionMode;
            public readonly int DryMassTonnes;
            public readonly int TowCapTonnes;
            public readonly long LeaseUpfrontMinor;
            public readonly int YardAlloysQty;
            public readonly int YardPartsQty;
            public readonly int WorkUnits;
            public readonly string CapabilityNote;

            public RecoveryAssetTierSpec(
                string id, string label, string acquisitionMode, int dryMassTonnes, int towCapTonnes,
                long leaseUpfrontMinor, int yardAlloysQty, int yardPartsQty, int workUnits, string capabilityNote)
            {
                Id = id;
                Label = label;
                AcquisitionMode = acquisitionMode;
                DryMassTonnes = dryMassTonnes;
                TowCapTonnes = towCapTonnes;
                LeaseUpfrontMinor = leaseUpfrontMinor;
                YardAlloysQty = yardAlloysQty;
                YardPartsQty = yardPartsQty;
                WorkUnits = workUnits;
                CapabilityNote = capabilityNote;
            }
        }

        private static readonly string LineTankTonnes = Tonnes(Ref.Hull("line_tank", "dry_mass_kg"));
        private static readonly string DrayPBayTonnes = Tonnes(Ref.Int("units", "dray_p", "bay", "mass_kg"));
        private static readonly string LifterBay = $"{Tonnes(Ref.Int("units", "tycho_lifter", "bay", "mass_kg"))}t/{(Ref.Int("units", "tycho_lifter", "bay", "volume_l") / 1000).ToString("N0", CultureInfo.InvariantCulture)}m3";

        /// <summary>What can fetch a wreck, from the lightest: Occator rents out the first three, and a heavy yard builds the others.</summary>
        private static readonly RecoveryAssetTierSpec[] WavePZRecoveryTiers =
        {
            RecoveryTier("tv_prospector", "Prospector Rig", "prospector", "recovers drones & light prospectors"),
            RecoveryTier("tv_tender", "Tender Support TV", "tender", $"{Tonnes(Ref.Hull("tv_tender", "stores_kg"))}t/{Tonnes(Ref.Hull("tv_tender", "stores_l"))}kL field repair bale"),
            RecoveryTier("tv_wrecker", "Wrecker Recovery TV", "wrecker", $"takes raider Line Tanks ({LineTankTonnes}t); rides Dray-P {DrayPBayTonnes}t bay beside prospector"),
            RecoveryTier("tycho_crawler", "Tycho Recovery Crawler", null, "recovers fueled Dray-P with bay rigs aboard"),
            RecoveryTier("tycho_lifter", "Tycho Heavy Lifter", null, $"{LifterBay} bay (crawler + hauler casualty); Stickney Heavy Yard")
        };

        private static RecoveryAssetTierSpec RecoveryTier(string unit, string label, string leaseWord, string use)
        {
            var bill = Ref.RecipeOf(unit);
            long upfront = leaseWord == null ? 0L : Ref.Lease(leaseWord)["fee_minor"].AsLong() + Ref.Lease(leaseWord)["deposit_minor"].AsLong();
            // The lifter carries what it fetches, and tows nothing.
            bool carries = unit == "tycho_lifter";
            int towT = carries ? Ref.Int("units", unit, "bay", "mass_kg") / 1000 : Ref.HullTonnes(unit, "tow_kg");
            return new RecoveryAssetTierSpec(
                unit, label, leaseWord == null ? "heavy_yard_build" : "occator_lease", Ref.HullTonnes(unit), towT, upfront,
                bill.Alloys, bill.Parts, bill.WorkUnits, carries ? use : $"{towT}t tow: {use}");
        }

        public static HeavyRecoveryFleetPlan BuildHeavyRecoveryFleetAdvisor(TacSimTradeAndShipState trade)
        {
            long cashMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;

            var plan = new HeavyRecoveryFleetPlan
            {
                CashMinor = cashMinor
            };

            RecoveryFleetTierRow wreckerRow = null;
            RecoveryFleetTierRow crawlerRow = null;
            RecoveryFleetTierRow lifterRow = null;

            for (int i = 0; i < WavePZRecoveryTiers.Length; i++)
            {
                var t = WavePZRecoveryTiers[i];
                long bom = CostOfNeed(trade, "structural_alloys", t.YardAlloysQty) + CostOfNeed(trade, "industrial_parts", t.YardPartsQty);
                var row = new RecoveryFleetTierRow
                {
                    Id = t.Id,
                    Label = t.Label,
                    AcquisitionMode = t.AcquisitionMode,
                    DryMassTonnes = t.DryMassTonnes,
                    TowCapTonnes = t.TowCapTonnes,
                    LeaseUpfrontMinor = t.LeaseUpfrontMinor,
                    YardBomMinor = bom,
                    WorkUnits = t.WorkUnits,
                    CapabilityNote = t.CapabilityNote
                };
                plan.Rows.Add(row);
                if (t.Id == "tv_wrecker") wreckerRow = row;
                else if (t.Id == "tycho_crawler") crawlerRow = row;
                else if (t.Id == "tycho_lifter") lifterRow = row;
            }

            long wreckerLease = wreckerRow.LeaseUpfrontMinor;
            long crawlerBom = crawlerRow.YardBomMinor;
            long lifterBom = lifterRow.YardBomMinor;
            bool coversWrecker = cashMinor >= wreckerLease;
            string tychoPair = $"A Stickney Heavy Yard Crawler ({crawlerRow.TowCapTonnes}t tow) takes {FormatMinorCreditsCompact(crawlerBom)} and a Lifter ({LifterBay} bay) {FormatMinorCreditsCompact(lifterBom)} of {BulkMaterialsOnly}. The yard's quote has the whole bill.";

            plan.WreckerLeaseMinor = wreckerLease;
            plan.TychoCrawlerBomMinor = crawlerBom;
            plan.TychoLifterBomMinor = lifterBom;
            plan.CashCoversWreckerLease = coversWrecker;

            if (coversWrecker)
            {
                plan.Status = "wrecker_lease_funded";
                plan.StatusLabel = $"Wrecker Lease Funded ({wreckerRow.TowCapTonnes}t Tow)";
                plan.AdvisoryNote = $"Cash covers Occator Wrecker lease ({FormatMinorCreditsCompact(wreckerLease)}, {wreckerRow.TowCapTonnes}t tow — hauls raider {LineTankTonnes}t Line Tanks & fits Dray-P {DrayPBayTonnes}t bay beside a {Tonnes(Ref.Hull("tv_prospector", "dry_mass_kg"))}t Prospector). Heavy hauler lifts need Tycho Mutual house (TMA-LF-01/CR-01). {tychoPair}";
            }
            else
            {
                plan.Status = "use_tycho_house";
                plan.StatusLabel = "Use Tycho Mutual House";
                plan.AdvisoryNote = $"Hauler casualties (>{wreckerRow.TowCapTonnes}t) exceed Occator TVs (Wrecker {wreckerRow.TowCapTonnes}t max = raider Line Tank {LineTankTonnes}t @ {Ref.Credits(wreckerLease)} lease). Tycho Mutual at Ceres (TMA-LF-01 / TMA-CR-01, {crawlerRow.TowCapTonnes}t crawler tow) handles heavy lifts. {tychoPair}";
            }

            return plan;
        }

        // ── Wave QA: Workshop Labor Tariff Schedule Estimator + Governed Hardware Core Integration & Monthly Die Quota Advisor ──

        private static string TariffHours(int icSecs) => (icSecs / 3600.0).ToString("0.#", CultureInfo.InvariantCulture) + "h";

        /// <summary>What an IC hour of bay work costs at the base tariff.</summary>
        private static readonly long TariffHourCr = WorkshopTariffRepairCompMinor * 36L / WorkshopTariffRepairCompIcSecs;

        /// <summary>What the core shop asks to certify a core and to fit it.</summary>
        private static readonly int CoreIntegrationPermille = Ref.Int("core_integration_permille");
        private static readonly long CoreFittingMinor = Ref.Long("core_fitting_minor");

        private readonly struct GovernedCoreClassSpec
        {
            public readonly string CoreClass;
            public readonly string Label;
            public readonly string ModuleRecipeId;
            public readonly long CorePriceMinor;
            public readonly int MonthlyDies;
            public readonly int BoardsPerDie;
            public readonly int StrategicOrePerDie;
            public readonly int IntegrateWu;
            public readonly int RefitWu;
            public readonly int OpsPerThink;
            public readonly int ThinkMs;
            public readonly int ContactRows;
            public readonly int OddsRows;
            public readonly int MemoryKeys;

            public GovernedCoreClassSpec(
                string coreClass, string label, string moduleRecipeId, long corePriceMinor,
                int monthlyDies, int boardsPerDie, int strategicOrePerDie, int integrateWu, int refitWu,
                int opsPerThink, int thinkMs, int contactRows, int oddsRows, int memoryKeys)
            {
                CoreClass = coreClass;
                Label = label;
                ModuleRecipeId = moduleRecipeId;
                CorePriceMinor = corePriceMinor;
                MonthlyDies = monthlyDies;
                BoardsPerDie = boardsPerDie;
                StrategicOrePerDie = strategicOrePerDie;
                IntegrateWu = integrateWu;
                RefitWu = refitWu;
                OpsPerThink = opsPerThink;
                ThinkMs = thinkMs;
                ContactRows = contactRows;
                OddsRows = oddsRows;
                MemoryKeys = memoryKeys;
            }
        }

        private static readonly GovernedCoreClassSpec[] WaveQAGovernedCores = Array.ConvertAll(
            new[] { ("I", "Doctrine Core", "module_doctrine"), ("II", "Line Core", "module_line"), ("III", "Command Core", "module_command") },
            core =>
            {
                int Of(string figure) => Ref.Int("cores", core.Item1, figure);
                var module = Ref.RecipeOf(core.Item3);
                return new GovernedCoreClassSpec(
                    core.Item1, $"Class {core.Item1} {core.Item2}", core.Item3, Of("price_minor"), Of("monthly_dies"), module.Boards, module.StrategicOre,
                    Of("integrate_work_units"), Of("refit_work_units"), Of("ops_per_think"), Of("think_ms"), Of("contact_rows"), Of("odds_rows"), Of("memory_keys"));
            });

        public static GovernedCoreDieChainPlan BuildGovernedCoreDieChainAdvisor(TacSimTradeAndShipState trade)
        {
            long cashMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;

            var plan = new GovernedCoreDieChainPlan
            {
                CashMinor = cashMinor
            };

            int totalDies = 0;
            int affordCount = 0;
            string highest = "none";

            for (int i = 0; i < WaveQAGovernedCores.Length; i++)
            {
                var c = WaveQAGovernedCores[i];
                totalDies += c.MonthlyDies;
                long intFee = TacSimTradeAndShipState.RoundHalfUp((c.CorePriceMinor * CoreIntegrationPermille) / 1000.0);
                long turnkey = c.CorePriceMinor + intFee + CoreFittingMinor;
                long dieBom = CostOfNeed(trade, "instrument_boards", c.BoardsPerDie) + CostOfNeed(trade, "strategic_ore", c.StrategicOrePerDie);
                bool afford = cashMinor >= turnkey;
                if (afford)
                {
                    affordCount++;
                    highest = c.CoreClass;
                }
                plan.Rows.Add(new GovernedCoreClassRow
                {
                    CoreClass = c.CoreClass,
                    Label = c.Label,
                    ModuleRecipeId = c.ModuleRecipeId,
                    CorePriceMinor = c.CorePriceMinor,
                    IntegrationFeeMinor = intFee,
                    FittingFeeMinor = CoreFittingMinor,
                    TotalTurnkeyMinor = turnkey,
                    MonthlyDies = c.MonthlyDies,
                    DieChainBomMinor = dieBom,
                    IntegrateWu = c.IntegrateWu,
                    RefitWu = c.RefitWu,
                    OpsPerThink = c.OpsPerThink,
                    ThinkMs = c.ThinkMs,
                    ContactRows = c.ContactRows,
                    OddsRows = c.OddsRows,
                    MemoryKeys = c.MemoryKeys,
                    AffordableTurnkey = afford
                });
            }

            plan.TotalMonthlySystemDies = totalDies;
            plan.AffordableClassCount = affordCount;
            plan.HighestAffordableClass = highest;

            var c1 = plan.Rows[0];
            var c2 = plan.Rows[1];
            var c3 = plan.Rows[2];
            string Ops(GovernedCoreClassRow r) => $"{r.OpsPerThink.ToString("N0", CultureInfo.InvariantCulture)} ops/{r.ThinkMs}ms";
            string Bill(GovernedCoreClassRow r) =>
                $"{Ref.Credits(r.CorePriceMinor)} core + {Ref.Credits(r.IntegrationFeeMinor)} cert + {Ref.Credits(r.FittingFeeMinor)} fit; {Ops(r)}";

            if (highest == "III")
            {
                plan.Status = "class_iii_funded";
                plan.StatusLabel = $"Class III Funded ({c3.MonthlyDies}/mo Quota)";
                plan.QuoteModuleCommand = "+works/quote module_command";
                plan.AdvisoryNote = $"Cash covers Class III Command Core turnkey ({FormatMinorCreditsCompact(c3.TotalTurnkeyMinor)}: {Bill(c3)}, {c3.ContactRows} contacts, {c3.OddsRows} odds, only {c3.MonthlyDies} dies/mo system-wide). Die-chain BOM {FormatMinorCreditsCompact(c3.DieChainBomMinor)}.";
            }
            else if (highest == "II")
            {
                plan.Status = "class_ii_funded";
                plan.StatusLabel = $"Class II Funded ({c2.MonthlyDies}/mo Quota)";
                plan.QuoteModuleCommand = "+works/quote module_line";
                plan.AdvisoryNote = $"Cash covers Class II Line Core turnkey ({FormatMinorCreditsCompact(c2.TotalTurnkeyMinor)}: {Bill(c2)}, {c2.MonthlyDies} dies/mo). Class III needs {FormatMinorCreditsCompact(c3.TotalTurnkeyMinor)} (only {c3.MonthlyDies} dies/mo).";
            }
            else if (highest == "I")
            {
                plan.Status = "class_i_funded";
                plan.StatusLabel = $"Class I Funded ({c1.MonthlyDies}/mo Quota)";
                plan.QuoteModuleCommand = "+works/quote module_doctrine";
                plan.AdvisoryNote = $"Cash covers Class I Doctrine Core turnkey ({FormatMinorCreditsCompact(c1.TotalTurnkeyMinor)}: {Bill(c1)}, {c1.MonthlyDies} dies/mo).";
            }
            else
            {
                plan.Status = "build_core_capital";
                plan.StatusLabel = $"Class I Turnkey {FormatMinorCreditsCompact(c1.TotalTurnkeyMinor)}";
                plan.QuoteModuleCommand = "+works/quote module_doctrine";
                plan.AdvisoryNote = $"Governed core turnkey (price + {CoreIntegrationPermille / 10}% cert + {Ref.Credits(CoreFittingMinor)} fit): {string.Join(", ", plan.Rows.ConvertAll(r => $"Class {r.CoreClass} {FormatMinorCreditsCompact(r.TotalTurnkeyMinor)} ({r.MonthlyDies} dies/mo, {Ops(r)})"))}. Die BOM: {FormatMinorCreditsCompact(c1.DieChainBomMinor)} / {FormatMinorCreditsCompact(c2.DieChainBomMinor)} / {FormatMinorCreditsCompact(c3.DieChainBomMinor)}.";
            }

            return plan;
        }

        // ── Wave QB: Surface Raider Threat & Raid Director Advisor + Core Drill Richness & Survey Mast Energy Planner ──

        /// <summary>The raiders of the frontier sites, and what draws them.</summary>
        private static readonly List<JsonNode> WaveQBRaiders = Ref.At("raiders").AsArray();

        private static readonly List<string> WaveQBSafeUnraidedSites = new List<string>(EscortFieldSites).FindAll(
            site => !WaveQBRaiders.Exists(raider => raider["site"].AsString() == site));

        public static SurfaceRaiderThreatPlan BuildSurfaceRaiderThreatAdvisor(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            var plan = new SurfaceRaiderThreatPlan
            {
                LocalPortId = localPortId,
                SafeUnraidedSiteCount = WaveQBSafeUnraidedSites.Count,
                PlanSafeSiteCommand = PlanTo(trade, "kerwan", "juling")
            };

            SurfaceRaiderSiteRow active = null;
            foreach (var r in WaveQBRaiders)
            {
                string site = r["site"].AsString();
                bool isHere = string.Equals(localPortId, site, StringComparison.OrdinalIgnoreCase);
                var row = new SurfaceRaiderSiteRow
                {
                    Id = r["id"].AsString(),
                    SiteWord = site,
                    SiteName = Ref.PortName(site),
                    Organization = r["organization"].AsString(),
                    Leader = r["leader"].AsString(),
                    ResolvePermille = r["resolve_permille"].AsInt(),
                    CarrierName = r["carrier"].AsString(),
                    ArmedHullCount = r["hulls"].AsInt(),
                    ArmedHullClass = r["hull_unit"].AsString(),
                    PresenceFlightsTrigger = r["presence_flights"].AsInt(),
                    OreTriggerKg = r["ore_kg"].AsInt(),
                    CooldownIcHours = r["cooldown_ic_secs"].AsInt() / 3600,
                    IsCurrentSite = isHere
                };
                plan.RaiderRows.Add(row);
                if (isHere) active = row;
            }

            bool isSafe = WaveQBSafeUnraidedSites.Contains(localPortId);
            var director = plan.RaiderRows[0];
            plan.DirectorFlightsTrigger = director.PresenceFlightsTrigger;
            plan.DirectorOreTriggerKg = director.OreTriggerKg;
            plan.DirectorCooldownIcHours = director.CooldownIcHours;
            string safeSites = string.Join(", ", WaveQBSafeUnraidedSites.ConvertAll(Ref.PortName));
            plan.ActiveSiteRaider = active;
            plan.IsAtRaidedSite = active != null;
            plan.IsAtSafeMiningSite = isSafe;

            if (active != null)
            {
                plan.Status = "at_raided_site";
                plan.StatusLabel = $"Raided Site ({active.Organization} · {active.ResolvePermille}‰)";
                string resNote = active.ResolvePermille <= 500
                    ? $"breaks/yields early under fire ({Ref.HullTonnes("tv_wrecker", "tow_kg")}t Wrecker can salvage surrendered {LineTankTonnes}t Line Tanks)"
                    : "high resolve — fights nearly to destruction; bring escort firepower";
                plan.AdvisoryNote = $"{active.SiteName} hosts {active.Organization} ({active.Leader}, {active.ArmedHullCount}x {active.ArmedHullClass} off {active.CarrierName}, {active.ResolvePermille}‰ resolve — {resNote}). Director triggers at >={active.PresenceFlightsTrigger} flights + >={Tonnes(active.OreTriggerKg)}t ore ({active.CooldownIcHours}h cooldown).";
            }
            else if (isSafe)
            {
                plan.Status = "safe_mining_site";
                plan.StatusLabel = "Unraided Site (0 Raider Fixtures)";
                plan.AdvisoryNote = $"No authored surface raider fixtures at this site ({WaveQBSafeUnraidedSites.Count} safe sites: {safeSites}). Only {string.Join(" & ", plan.RaiderRows.ConvertAll(r => $"{r.SiteName} ({r.ResolvePermille}‰)"))} carry raid director triggers.";
            }
            else
            {
                plan.Status = "in_port_advisory";
                plan.StatusLabel = $"{plan.RaiderRows.Count} Raided Sites · {WaveQBSafeUnraidedSites.Count} Safe";
                plan.AdvisoryNote = $"Authored surface raiders sit at {string.Join(" & ", plan.RaiderRows.ConvertAll(r => $"{r.SiteName} ({r.Organization}, {r.ResolvePermille}‰ resolve, {r.ArmedHullCount}x {r.ArmedHullClass})"))}. Raid Director triggers at >={director.PresenceFlightsTrigger} flights out + >={Tonnes(director.OreTriggerKg)}t ore ({director.CooldownIcHours}h cooldown). {safeSites} are unraided.";
            }

            return plan;
        }

        /// <summary>What the battery takes from the bay in the time of one unloading.</summary>
        private static readonly int RigUmbilicalUnloadRegainCu = (int)((long)RigBayRechargeCuPerIcHr * Ref.Constant("unload_ic_secs") / 3600L);

        public static CoreDrillAndMastEnergyPlan BuildCoreDrillAndMastEnergyPlanner(TacSimTradeAndShipState trade)
        {
            long ResolveOreBid(string slug)
            {
                long? best = null;
                if (trade?.Listings != null)
                {
                    for (int i = 0; i < trade.Listings.Count; i++)
                    {
                        var l = trade.Listings[i];
                        if (!l.IsWantedBid || l.UnitPriceMinor <= 0L || l.Quantity <= 0) continue;
                        string s = (l.GoodCode ?? string.Empty).Trim().ToLowerInvariant();
                        if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                        if (s == slug && (!best.HasValue || l.UnitPriceMinor > best.Value)) best = l.UnitPriceMinor;
                    }
                }
                return best ?? Ref.GoodPrice(slug);
            }

            long metalBid = ResolveOreBid("metal_ore");
            long iceBid = ResolveOreBid("ice_ore");
            long carbonBid = ResolveOreBid("carbon_ore");
            long stratBid = ResolveOreBid("strategic_ore");

            string bestSlug = "strategic_ore";
            long bestBid = stratBid;
            if (metalBid > bestBid) { bestSlug = "metal_ore"; bestBid = metalBid; }
            if (carbonBid > bestBid) { bestSlug = "carbon_ore"; bestBid = carbonBid; }
            if (iceBid > bestBid) { bestSlug = "ice_ore"; bestBid = iceBid; }
            long bestHopperMinor = bestBid * ProspectorStandardTripT;

            var plan = new CoreDrillAndMastEnergyPlan
            {
                BatteryCapacityCu = RigBatteryCapacityCu,
                UsableBatteryCu = RigBatteryUsableCu,
                UnloadRegainCu = RigUmbilicalUnloadRegainCu,
                DriveRegolithCuPerKm = RigDriveRegolithCuPerKm,
                MetalOreBidMinor = metalBid,
                BestOreSlug = bestSlug,
                BestOreBidMinor = bestBid,
                BestOreRichHopperMinor = bestHopperMinor
            };

            void AddTier(string richness, string label, int tPerCycle)
            {
                int cycles = (ProspectorStandardTripT + tPerCycle - 1) / tPerCycle;
                int hoursTenths = TacSimTradeAndShipState.RoundHalfUpInt((cycles * RigDrillCycleIcMins * 10.0) / 60.0);
                int cuFull = cycles * RigDrillCycleCu;
                int netDelta = RigUmbilicalUnloadRegainCu - cuFull;
                long metalHourly = TacSimTradeAndShipState.RoundHalfUp((ProspectorStandardTripT * metalBid * 10.0) / hoursTenths);
                plan.RichnessRows.Add(new DrillRichnessTierRow
                {
                    Richness = richness,
                    Label = label,
                    TonnesPerCycle = tPerCycle,
                    CuPerTonne = TacSimTradeAndShipState.RoundHalfUpInt(RigDrillCycleCu / (double)tPerCycle),
                    CyclesPerFullHopper = cycles,
                    HoursPerFullHopperTenths = hoursTenths,
                    CuPerFullHopper = cuFull,
                    NetBatteryDeltaAfterUnloadCu = netDelta,
                    SelfSustainingOnUnload = netDelta >= 0,
                    MetalOreHourlyValueMinor = metalHourly
                });
            }

            foreach (var (grade, yieldT) in RigRichnessYields)
                AddTier(grade, $"{char.ToUpperInvariant(grade[0])}{grade.Substring(1)} Pocket ({yieldT}t/{RigDrillCycleIcMins}m)", yieldT);

            var richRow = plan.RichnessRows[0];
            var leanRow = plan.RichnessRows[2];
            plan.Status = "rich_self_sustaining";
            plan.StatusLabel = $"Rich {(richRow.HoursPerFullHopperTenths / 10.0).ToString("0.0", CultureInfo.InvariantCulture)}h / {richRow.CuPerFullHopper / 1000}k cu (Self-Sustaining)";
            plan.AdvisoryNote = $"Rich pockets ({richRow.TonnesPerCycle}t/{RigDrillCycleIcMins}m) fill a {ProspectorStandardTripT}t hopper in {richRow.CyclesPerFullHopper} cycles ({richRow.CuPerFullHopper} cu) — 100% recharged during a single {Ref.Constant("unload_ic_secs") / 60}m unload (+{RigUmbilicalUnloadRegainCu} cu) vs Lean ({leanRow.CyclesPerFullHopper} cycles, {leanRow.CuPerFullHopper} cu, {richRow.TonnesPerCycle / leanRow.TonnesPerCycle}x slower). Mast: Scan {Ref.Int("tools", "mast", "scan_cu") / 1000}k cu/{Ref.Int("tools", "mast", "scan_radius_cells")} cells, Sound {RigSoundCu / 1000}k cu/{Ref.Int("tools", "mast", "sound_radius_cells")} cells ({Ref.Int("tools", "mast", "quiet_radius_cells")} quiet). Best {ProspectorStandardTripT}t hopper ({bestSlug}): {FormatMinorCreditsCompact(bestHopperMinor)}.";

            return plan;
        }

        // ── Wave QC: Space Interdiction Encounter & Kirkwood Route Threat Advisor + Shipyard Light vs Heavy Hull Commission & Lead-Time Scheduler ──

        private static readonly int WaveQCKirkwoodHazard = Ref.Int("routes", "ceres_stickney", "hazard");
        private static readonly int WaveQCKirkwoodInterdiction = Ref.Int("routes", "ceres_stickney", "interdiction");
        /// <summary>The duty hangs on who holds the approach, and no feed says that (53a B-108).</summary>
        private const string WaveQCKirkwoodDutyNote = "+ship/plan names any transit duty before you file (help law).";

        private static int Mount(string mount, string figure) => Ref.Int("space_mounts", mount, figure);
        /// <summary>How far a laser in defense reaches, and how often it fires.</summary>
        private static readonly string DefenseLaser =
            $"{Mount("laser", "defence_range_m") / 1000} km / {Ref.Int("space_mounts", "laser", "modes", "defence", "cycle_ms") / 1000}s cycle";

        public static SpaceInterdictionThreatPlan BuildSpaceInterdictionThreatAdvisor(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            var priceLookup = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (trade?.Listings != null)
            {
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var l = trade.Listings[i];
                    if (l.UnitPriceMinor <= 0L || l.Quantity <= 0) continue;
                    string s = NormalizeGoodSlug(l.GoodCode);
                    if (!string.IsNullOrEmpty(s) && !priceLookup.ContainsKey(s)) priceLookup[s] = l.UnitPriceMinor;
                }
            }

            long stowedVal = 0L;
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var lot = trade.CargoLots[i];
                    if (lot == null || lot.Quantity <= 0) continue;
                    string slug = NormalizeGoodSlug(!string.IsNullOrEmpty(lot.GoodId) ? lot.GoodId : lot.Label);
                    if (!priceLookup.TryGetValue(slug, out long unitVal))
                        unitVal = RefPriceMinor(slug) ?? 0L;
                    stowedVal += unitVal * lot.Quantity;
                }
            }

            string haulerRule = $"Dray starts with both dual-mode lasers in offense: {Ref.Fit("dray", "pd_mounts")} rotary PD alone leak 1 torpedo in 2 ({Mount("tubes", "warhead_damage")} dmg). Switch at least 1 laser to defense ({DefenseLaser}) to stop a twin salvo.";
            string planCmd = PlanTo(trade, "stickney", "ceres");

            var plan = new SpaceInterdictionThreatPlan
            {
                LocalPortId = localPortId,
                KirkwoodHazard = WaveQCKirkwoodHazard,
                KirkwoodInterdiction = WaveQCKirkwoodInterdiction,
                StowedCargoValueMinor = stowedVal,
                HaulerLaserCount = Ref.Fit("dray", "lasers"),
                HaulerRotaryPdCount = Ref.Fit("dray", "pd_mounts"),
                HaulerDefenseRule = haulerRule,
                CheckChartCommand = "+chart",
                CheckShipCommand = "+ship",
                PlanDirectCommand = planCmd
            };

            void Meet(string id, Func<string, string, string> note)
            {
                var picket = Ref.At("pickets", id);
                string fit = picket["fit"].AsString();
                int muzzleKps = Ref.Fit(fit, "spinal_mps") / 1000;
                int rangeKm = picket["range_m"].AsInt() / 1000;
                plan.EncounterCast.Add(new SpaceEncounterActorRow
                {
                    Id = id,
                    HullName = picket["hull_name"].AsString(),
                    Commander = picket["commander"].AsString(),
                    Organization = picket["organization"].AsString("Interdictor Patrol"),
                    SpawnRangeKm = rangeKm,
                    SpinalMuzzleKps = muzzleKps,
                    SpinalDamage = Mount("spinal", "round_damage"),
                    TorpedoSalvo = Mount("tubes", "salvo"),
                    TorpedoDamage = Mount("tubes", "warhead_damage"),
                    LaserMaxDamage = Mount(id == "corvette" ? "laser_short" : "laser", "base_damage"),
                    RotaryPdCount = Ref.Fit(fit, "pd_mounts"),
                    Decoys = Ref.Fit(fit, "decoys"),
                    TacticalNote = note($"{muzzleKps} km/s spinal ({Mount("spinal", "round_damage")} dmg", $"{rangeKm} km")
                });
            }
            Meet("raider", (gun, range) => $"{gun}, dodge by lateral burn) + twin {Mount("tubes", "warhead_damage")}-dmg torps; warship screen.");
            Meet("corvette", (gun, range) => $"{gun}) + {Mount("laser_short", "base_damage")}-dmg short-reach heavy laser + twin tubes; {range} spawn.");
            Meet("interdictor", (gun, range) => $"Close {range} intercept, {gun}), with warship defense screen (1 defense laser + 2 rotaries).");
            var raider = plan.EncounterCast[0];

            if (localPortId == "kirkwood" || stowedVal >= 1000000L)
            {
                plan.Status = "kirkwood_exposure";
                plan.StatusLabel = "High Exposure · Skip Kirkwood";
                plan.AdvisoryNote = $"Cargo at risk: {FormatMinorCreditsCompact(stowedVal)}. {WaveQCKirkwoodDutyNote} Belt Raider {raider.Commander} ({raider.SpawnRangeKm} km, {raider.SpinalMuzzleKps} km/s spinal {raider.SpinalDamage} dmg, twin {raider.TorpedoDamage}-dmg torps) & Interdictor ({plan.EncounterCast[2].SpawnRangeKm} km) patrol Kirkwood approach — fly Direct to avoid interdiction. {haulerRule}";
            }
            else if (localPortId == "ceres" || localPortId == "stickney")
            {
                plan.Status = "direct_recommended";
                plan.StatusLabel = "Fly Direct · Skip Kirkwood";
                plan.AdvisoryNote = $"From {(localPortId == "ceres" ? "Ceres" : "Stickney")}, the Direct corridor avoids Kirkwood's hazard {WaveQCKirkwoodHazard} / interdiction {WaveQCKirkwoodInterdiction}. {WaveQCKirkwoodDutyNote} {haulerRule}";
            }
            else
            {
                plan.Status = "corridor_advisory";
                plan.StatusLabel = "Fly Direct · 0 Hazard";
                plan.AdvisoryNote = $"Ceres<->Stickney Direct (hazard {Ref.Int("routes", "ceres_stickney_direct", "hazard")}) beats Via-Kirkwood (hazard {WaveQCKirkwoodHazard} / interdiction {WaveQCKirkwoodInterdiction}). {WaveQCKirkwoodDutyNote} {haulerRule}";
            }

            return plan;
        }

        /// <summary>The hulls that a yard builds. The three other line tanks have the plain one's bill.</summary>
        private static readonly (string HullId, string Label, string YardTier, int AlloysQty, int PartsQty, int WorkUnits)[] WaveQCShipyardHulls = Array.ConvertAll(
            new[]
            {
                ("tv_escort", "Escort TV"), ("tv_prospector", "Prospector TV"), ("tv_tender", "Tender TV"), ("tv_wrecker", "Wrecker TV"),
                ("dray", "Dray Hauler"), ("dray_p", "Dray-P Prospector"), ("scout_mk1", "Mk1 Scout Car"),
                ("line_tank", "Line Tank (+ECM/ECCM/Thermal)"), ("line_tank_laser", "Line Tank (Laser)"), ("heavy_mk1", "Mk1 Heavy Tank"),
                ("biped_mk1", "Mk1 Biped Walker"), ("biped_mk2", "Mk2 Biped Walker"), ("tycho_crawler", "Tycho Crawler"), ("tycho_lifter", "Tycho Lifter")
            },
            hull =>
            {
                var bill = Ref.RecipeOf(hull.Item1);
                return (hull.Item1, hull.Item2, bill.Shop == "heavy_yard" ? "heavy" : "light", bill.Alloys, bill.Parts, bill.WorkUnits);
            });

        private static int YardDays(string hull) => Ref.RecipeOf(hull).WorkUnits / FacilityWorkUnitsPerDay;

        public static ShipyardHullCommissionPlan BuildShipyardHullCommissionScheduler(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            string yardCap = localPortId == "stickney" ? "heavy" : (localPortId == "ceres" ? "light" : "none");
            int yardSlots = Ref.Shop(localPortId, "yard", "slots");

            int holdAlloys = 0;
            int holdParts = 0;
            if (trade?.CargoLots != null)
            {
                for (int i = 0; i < trade.CargoLots.Count; i++)
                {
                    var lot = trade.CargoLots[i];
                    if (lot == null || lot.Quantity <= 0) continue;
                    string slug = NormalizeGoodSlug(!string.IsNullOrEmpty(lot.GoodId) ? lot.GoodId : lot.Label);
                    if (slug == "structural_alloys") holdAlloys += lot.Quantity;
                    if (slug == "industrial_parts") holdParts += lot.Quantity;
                }
            }

            var plan = new ShipyardHullCommissionPlan
            {
                LocalPortId = localPortId,
                LocalYardCapability = yardCap,
                LocalYardSlots = yardSlots,
                HoldAlloysTonnes = holdAlloys,
                HoldPartsTonnes = holdParts,
                CheckAlloysDepthCommand = "+market/depth tacsim:structural_alloys",
                PlanHeavyYardCommand = PlanTo(trade, "stickney")
            };

            int lightCnt = 0;
            int heavyCnt = 0;
            int eligibleCnt = 0;
            ShipyardHullCommissionRow lastSupplied = null;
            ShipyardHullCommissionRow firstEligible = null;
            ShipyardHullCommissionRow drayRow = null;
            ShipyardHullCommissionRow lifterRow = null;

            for (int i = 0; i < WaveQCShipyardHulls.Length; i++)
            {
                var h = WaveQCShipyardHulls[i];
                long bom = CostOfNeed(trade, "structural_alloys", h.AlloysQty) + CostOfNeed(trade, "industrial_parts", h.PartsQty);
                bool eligible = yardCap == "heavy" || (yardCap == "light" && h.YardTier == "light");
                var row = new ShipyardHullCommissionRow
                {
                    HullId = h.HullId,
                    Label = h.Label,
                    YardTier = h.YardTier,
                    AlloysQty = h.AlloysQty,
                    PartsQty = h.PartsQty,
                    WorkUnits = h.WorkUnits,
                    LeadTimeDaysTenths = TacSimTradeAndShipState.RoundHalfUpInt(h.WorkUnits * 10.0 / FacilityWorkUnitsPerDay),
                    BomCostMinor = bom,
                    LocalYardEligible = eligible,
                    HoldCanSupply = holdAlloys >= h.AlloysQty && holdParts >= h.PartsQty,
                    QuoteCommand = $"+yard/quote {h.HullId}"
                };
                plan.Rows.Add(row);
                if (h.YardTier == "light") lightCnt++; else heavyCnt++;
                if (eligible)
                {
                    eligibleCnt++;
                    if (firstEligible == null) firstEligible = row;
                    if (row.HoldCanSupply) lastSupplied = row;
                }
                if (h.HullId == "dray") drayRow = row;
                if (h.HullId == "tycho_lifter") lifterRow = row;
            }

            plan.LightHullCount = lightCnt;
            plan.HeavyHullCount = heavyCnt;
            plan.EligibleHereCount = eligibleCnt;

            // The hull whose bulk goods are in the hold, else the first that the yard here builds.
            var chosen = lastSupplied ?? firstEligible ?? plan.Rows[1];
            plan.RecommendedHullId = chosen.HullId;
            plan.QuoteBestHullCommand = $"+yard/quote {chosen.HullId}";

            if (yardCap == "heavy")
            {
                plan.Status = "heavy_yard_ready";
                plan.StatusLabel = $"Heavy Yard ({yardSlots} Slots) · {eligibleCnt} Eligible Here";
                plan.AdvisoryNote = $"Stickney Heavy Yard ({yardSlots} public slots) builds all {plan.Rows.Count} hulls: TVs/Scout/Line Tanks {YardDays("line_tank")}d, Heavy/Bipeds {YardDays("heavy_mk1")}d, Crawler {YardDays("tycho_crawler")}d, Dray {YardDays("dray")}d ({FormatMinorCreditsCompact(drayRow.BomCostMinor)}), Lifter {YardDays("tycho_lifter")}d ({FormatMinorCreditsCompact(lifterRow.BomCostMinor)}). Prices are {BulkMaterialsOnly}. Hold: {holdAlloys}t alloys, {holdParts}t parts.";
            }
            else if (yardCap == "light")
            {
                plan.Status = "light_yard_only";
                plan.StatusLabel = $"Light Yard ({yardSlots} Slots) · {eligibleCnt} Eligible Here";
                plan.AdvisoryNote = $"Ceres Freeport Works ({yardSlots} slots) lays up {lightCnt} Light hulls (TVs {Ref.RecipeOf("tv_escort").WorkUnits} WU / {YardDays("tv_escort")}d; Dray/Dray-P {drayRow.WorkUnits} WU / {YardDays("dray")}d at {FormatMinorCreditsCompact(drayRow.BomCostMinor)} of {BulkMaterialsOnly}). {heavyCnt} combat/heavy hulls require Stickney Heavy Yard. Hold: {holdAlloys}t alloys, {holdParts}t parts.";
            }
            else
            {
                plan.Status = "no_local_yard";
                plan.StatusLabel = "No Public Yard · Sail Ceres/Stickney";
                plan.AdvisoryNote = $"No public shipyard at this port. Ceres builds {lightCnt} Light hulls (TVs {YardDays("tv_escort")}d, Dray {YardDays("dray")}d / {FormatMinorCreditsCompact(drayRow.BomCostMinor)}); Stickney Heavy Yard unlocks all {plan.Rows.Count} classes including armor, walkers ({YardDays("biped_mk1")}d), Crawler ({YardDays("tycho_crawler")}d) & Lifter ({YardDays("tycho_lifter")}d / {FormatMinorCreditsCompact(lifterRow.BomCostMinor)}). Prices are {BulkMaterialsOnly}.";
            }

            return plan;
        }

        // ── Wave QD: Ground Weapon Mount Craft-vs-Buyback & Beam Anti-Drone Refit Advisor ──

        private static readonly (string RecipeId, string PartId, string Label, int AlloysQty, int PartsQty, int BoardsQty, int WorkUnits, int OutputQty, int MassKg, long ReferenceMinor, long VendorBuybackMinor, int CycleMs, int DamagePerVolley, int LoadRounds, string RoleSummary)[] WaveQDWeaponMounts = Array.ConvertAll(
            new[]
            {
                ("mount_mg", "mg_coax", "Coaxial MG", $"soft targets, drones & track wear; Ceres & Stickney each buy up to {PartBuybackCap}, refill 1 per IC day."),
                ("rack_lr", "missile_lr", "Long-Range Missile Rack", "lethal to stationary hulls; moving targets dodge."),
                ("mount_105", "cannon_105", "105 mm Cannon Mount", "primary anti-armor main gun."),
                ("mount_laser", "laser_mk1", "Mk1 Pulse Laser Mount", $"anti-drone specialist: {Ref.Constant("beam_armor_permille") / 10}% dmg vs armor, 100% vs internals; keep kinetic gun for armor."),
                ("mount_30", "autocannon_30", "30 mm Autocannon Mount", "sustained scout fire.")
            },
            mount =>
            {
                int Gun(string figure) => Ref.Int("weapons", mount.Item2, figure);
                var recipe = Ref.RecipeOf(mount.Item1);
                string label = recipe.OutputQty > 1 ? $"{mount.Item3} ({recipe.OutputQty}x Batch)" : mount.Item3;
                string speed = Gun("muzzle_mps") > 0 ? $", {Gun("muzzle_mps").ToString("N0", CultureInfo.InvariantCulture)} m/s" : string.Empty;
                string role = $"{Gun("burst_rounds")}x{Gun("round_damage")} dmg / {Gun("cycle_ms") / 1000}s ({Gun("magazine_rounds")} rds{speed}, {(Gun("range_m") / 1000.0).ToString("0.0", CultureInfo.InvariantCulture)} km): {mount.Item4}";
                return (recipe.Id, recipe.Output, label, recipe.Alloys, recipe.Parts, recipe.Boards, recipe.WorkUnits, recipe.OutputQty, recipe.PartMassKg,
                    recipe.PartPrice, recipe.PartBuyback, Gun("cycle_ms"), Gun("burst_rounds") * Gun("round_damage"), Gun("magazine_rounds"), role);
            });

        public static GroundWeaponMountCraftPlan BuildGroundWeaponMountCraftAdvisor(TacSimTradeAndShipState trade)
        {
            var plan = new GroundWeaponMountCraftPlan
            {
                BeamArmorMultiplierPct = Ref.Constant("beam_armor_permille") / 10,
                BeamInternalMultiplierPct = 100,
                LaserHeatPerShot = Ref.Int("weapons", "laser_mk1", "heat_per_shot"),
                LaserHeatCeiling = 60,
                QuoteLaserMountCommand = "+works/quote mount_laser"
            };

            WeaponMountCraftRow bestWu = null;
            WeaponMountCraftRow bestNet = null;
            for (int i = 0; i < WaveQDWeaponMounts.Length; i++)
            {
                var m = WaveQDWeaponMounts[i];
                long bom = CostOfNeed(trade, "structural_alloys", m.AlloysQty)
                    + CostOfNeed(trade, "industrial_parts", m.PartsQty) + CostOfNeed(trade, "instrument_boards", m.BoardsQty);
                long batchBid = PortPartSaleMinor(trade, m.PartId, m.VendorBuybackMinor, m.OutputQty, out long unitBid, out int sellableQty, out _);
                long overInputs = batchBid - bom;
                long perWu = TacSimTradeAndShipState.RoundHalfUp(overInputs / (double)m.WorkUnits);
                var row = new WeaponMountCraftRow
                {
                    RecipeId = m.RecipeId,
                    PartId = m.PartId,
                    Label = m.Label,
                    WorkUnits = m.WorkUnits,
                    OutputQty = m.OutputQty,
                    MassKg = m.MassKg,
                    BomCostMinor = bom,
                    BuybackUnitMinor = unitBid,
                    SellableQty = sellableQty,
                    BatchBuybackMinor = batchBid,
                    BatchOverInputsMinor = overInputs,
                    OverInputsPerWuMinor = perWu,
                    CycleMs = m.CycleMs,
                    DamagePerVolley = m.DamagePerVolley,
                    LoadRounds = m.LoadRounds,
                    RoleSummary = m.RoleSummary,
                    QuoteCommand = $"+works/quote {m.RecipeId}"
                };
                plan.Rows.Add(row);
                if (bestWu == null || row.OverInputsPerWuMinor > bestWu.OverInputsPerWuMinor) bestWu = row;
                if (bestNet == null || row.BatchOverInputsMinor > bestNet.BatchOverInputsMinor) bestNet = row;
            }

            plan.TopPerWuRecipeId = bestWu.RecipeId;
            plan.TopPerWuMinor = bestWu.OverInputsPerWuMinor;
            plan.TopBatchRecipeId = bestNet.RecipeId;
            plan.TopBatchMinor = bestNet.BatchOverInputsMinor;
            plan.StatusLabel = $"Top Works Yield: {bestWu.RecipeId} ({FormatMinorCreditsCompact(bestWu.OverInputsPerWuMinor)}/WU {BeforeWorksFee})";
            plan.AdvisoryNote = $"Best Works yield: {bestWu.Label} ({FormatMinorCreditsCompact(bestWu.BomCostMinor)} BOM -> {FormatMinorCreditsCompact(bestWu.BatchBuybackMinor)} buyback: {FormatMinorCreditsCompact(bestWu.BatchOverInputsMinor)} / {FormatMinorCreditsCompact(bestWu.OverInputsPerWuMinor)}/WU {BeforeWorksFee}; a port buys up to {PartBuybackCap}, refills 1 per IC day). Highest batch: {bestNet.Label} ({FormatMinorCreditsCompact(bestNet.BatchOverInputsMinor)} {BeforeWorksFee}). Beam refit rule: Mk1 laser deals {plan.BeamArmorMultiplierPct}% dmg to armor ({Ref.Int("weapons", "laser_mk1", "round_damage") * plan.BeamArmorMultiplierPct / 100}) vs 100% ({Ref.Int("weapons", "laser_mk1", "round_damage")}) to internals ({plan.LaserHeatPerShot} heat/{plan.LaserHeatCeiling} cap) — pair with 105 mm cannon for armor.";
            plan.QuoteTopMarginCommand = $"+works/quote {bestWu.RecipeId}";
            return plan;
        }

        // ── Wave QE: Interplanetary Corridor Matrix & Provisions Endurance Planner + Two-Stage Entanglement Relay Chain & Coverage Planner ──

        /// <summary>Which of the passages from here the stores aboard are enough for. The chart in view has their days.</summary>
        public static InterplanetaryCorridorMatrixPlan BuildInterplanetaryCorridorMatrixPlanner(TacSimTradeAndShipState trade)
        {
            int storesDays = trade != null && trade.StoresCrewDays > 0 ? trade.StoresCrewDays : 0;
            int drayMaxDays = Ref.LockerCrewDays("dray");
            var plan = new InterplanetaryCorridorMatrixPlan
            {
                StoresCrewDays = storesDays,
                DrayLockerMaxCrewDays = drayMaxDays,
                PlanCoreLegCommand = PlanTo(trade, "stickney", "ceres")
            };
            string stores = $"Stores: {storesDays}d / {drayMaxDays}d locker";
            if (trade == null || trade.Passages.Count == 0)
            {
                plan.Status = "passages_unknown";
                plan.StatusLabel = $"Stores {storesDays}d · No Passage In View";
                plan.AdvisoryNote = $"{stores}. The sky chart of a port shows how long each passage from it takes now.";
                return plan;
            }

            foreach (var passage in trade.Passages)
            {
                int soloDays = passage.Value.SoloDays;
                plan.Rows.Add(new InterplanetaryCorridorRow
                {
                    ToPort = passage.Key,
                    Label = Ref.HasPort(passage.Key) ? Ref.PortName(passage.Key) : passage.Key,
                    TransitDaysTenths = TacSimTradeAndShipState.RoundHalfUpInt(passage.Value.Seconds * 10.0 / 86400.0),
                    SoloProvisionsNeededDays = soloDays,
                    TwoCrewProvisionsNeededDays = soloDays * 2,
                    SoloStoresCleared = storesDays >= soloDays,
                    TwoCrewExceedsDrayLocker = soloDays * 2 > drayMaxDays
                });
            }
            plan.Rows.Sort((a, b) => a.TransitDaysTenths != b.TransitDaysTenths
                ? b.TransitDaysTenths.CompareTo(a.TransitDaysTenths)
                : string.CompareOrdinal(a.ToPort, b.ToPort));
            int cleared = plan.Rows.FindAll(row => row.SoloStoresCleared).Count;
            plan.SoloClearedCount = cleared;

            var longest = plan.Rows[0];
            string legs = $"{cleared}/{plan.Rows.Count} Legs";
            if (longest.SoloStoresCleared)
            {
                plan.Status = "stores_deep_ready";
                plan.StatusLabel = $"Ready For Every Leg ({storesDays}d · {legs})";
            }
            else if (cleared > 0)
            {
                plan.Status = "stores_core_ready";
                plan.StatusLabel = $"Ready For Short Legs ({storesDays}d · {legs})";
            }
            else
            {
                plan.Status = "stores_low";
                plan.StatusLabel = $"Low Stores ({storesDays}d) · Stock Before You Fly";
            }
            plan.AdvisoryNote = $"{stores} ({cleared}/{plan.Rows.Count} passages from here cleared for one person). The longest now is {longest.Label}: {(longest.TransitDaysTenths / 10.0).ToString("0.0", CultureInfo.InvariantCulture)}d one way, which takes {longest.SoloProvisionsNeededDays} crew-days for one and {longest.TwoCrewProvisionsNeededDays} for two{(longest.TwoCrewExceedsDrayLocker ? ", more than a Dray's locker holds" : string.Empty)}.";
            return plan;
        }

        /// <summary>The fixed trunks, by their ids.</summary>
        private static readonly SortedDictionary<string, JsonNode> RelayTrunks =
            new SortedDictionary<string, JsonNode>(Ref.At("relays", "trunks").AsObject(), StringComparer.Ordinal);
        private static readonly int TrunkUnitsPerSec = Ref.Int("relays", "trunks", "luna_ceres", "units_per_ic_sec");
        private static readonly int RelayBytesPerUnit = Ref.Int("relays", "bytes_per_unit");
        private static bool HasFixedRelay(string port) => Ref.HasPort(port) && Ref.At("ports", port, "fixed_relay").AsBool();

        /// <summary>The ends of the fixed trunks, each with the rooms that it covers.</summary>
        private static readonly List<(string Id, string Label, int Rooms, List<string> Trunks)> RelayNodes = ListRelayNodes();

        private static List<(string Id, string Label, int Rooms, List<string> Trunks)> ListRelayNodes()
        {
            var nodes = new List<(string Id, string Label, int Rooms, List<string> Trunks)>();
            foreach (var node in new SortedDictionary<string, JsonNode>(Ref.At("relays", "nodes").AsObject(), StringComparer.Ordinal))
            {
                int rooms = 0;
                foreach (var place in node.Value["rooms"].AsObject()) rooms += place.Value.AsInt();
                var trunks = new List<string>();
                foreach (var trunk in RelayTrunks)
                    if (trunk.Value["ends"].AsArray().Exists(end => end.AsString() == node.Key)) trunks.Add(trunk.Key);
                nodes.Add((node.Key, node.Value["label"].AsString().Replace("relay endpoint", "Relay Endpoint"), rooms, trunks));
            }
            return nodes;
        }

        public static TwoStageRelayChainPlan BuildTwoStageRelayChainPlanner(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            bool atLuna = localPortId == "luna";

            var (_, _, stage1Bom, totalBom) = RelayInputCosts(trade);
            long stage2Add = totalBom - stage1Bom;
            string chainDays = (RelayChainWorkUnits / (double)FacilityWorkUnitsPerDay).ToString("0.0", CultureInfo.InvariantCulture);
            string bytesPerSec = (TrunkUnitsPerSec * RelayBytesPerUnit).ToString("N0", CultureInfo.InvariantCulture);

            var plan = new TwoStageRelayChainPlan
            {
                LocalPortId = localPortId,
                AtLunaFoundry = atLuna,
                Stage1BlankWorkUnits = RelayBlank.WorkUnits,
                Stage1BlankBomMinor = stage1Bom,
                Stage1StowageRestriction = $"{Ref.Text("goods", "relay_blank", "stowage")} ({Ref.GoodMassKg("relay_blank").ToString("N0", CultureInfo.InvariantCulture)} kg / {Ref.GoodVolumeL("relay_blank").ToString("N0", CultureInfo.InvariantCulture)} L) — no ship hold carries relay blanks; fabricate both stages at Luna Foundry.",
                Stage2PairWorkUnits = RelayPair.WorkUnits,
                Stage2AdditionalBomMinor = stage2Add,
                TotalChainWorkUnits = RelayChainWorkUnits,
                TotalChainDaysTenths = TacSimTradeAndShipState.RoundHalfUpInt(RelayChainWorkUnits * 10.0 / FacilityWorkUnitsPerDay),
                TotalChainBomMinor = totalBom,
                RetailStandardDayMinor = RelayBillingStandardDailyMinor,
                RetailPriorityDayMinor = RelayBillingPriorityDailyMinor,
                RetailSovereignDayMinor = RelayBillingSovereignDailyMinor,
                TrunkCount = RelayTrunks.Count,
                TitanHasPublicRelay = HasFixedRelay("titan"),
                Status = atLuna ? "luna_foundry_ready" : "remote_port_advisory",
                StatusLabel = atLuna
                    ? $"Luna Foundry On-Site · {FormatMinorCreditsCompact(totalBom)} {BeforeWorksFee} / {chainDays}d"
                    : $"Luna Only · {FormatMinorCreditsCompact(totalBom)} {BeforeWorksFee}",
                AdvisoryNote = $"Full 2-stage private relay pair at Luna Foundry (relay.entanglement): Stage 1 relay_blank ({RelayBlank.Alloys} alloys + {RelayBlank.Boards} board, {RelayBlank.WorkUnits} WU, stow.kit — non-haulable in ship holds!) + Stage 2 private_pair (+{RelayPair.Boards} boards, {RelayPair.WorkUnits} WU) = {FormatMinorCreditsCompact(totalBom)} {BeforeWorksFee} over {RelayChainWorkUnits} WU ({chainDays}d IC). Public service costs {Ref.Credits(RelayBillingPriorityDailyMinor)}/d (Priority) or {Ref.Credits(RelayBillingSovereignDailyMinor)}/d (Sovereign). Malapert Exchange runs {RelayTrunks.Count} trunks ({bytesPerSec} B/s) across {RelayNodes.Count} nodes; Titan has NO public relay.",
                CheckRelayPairCommand = "+relaypair",
                CheckRelayStockCommand = TacSimRelayFoundryAndMusterState.RelayStockReadCommand,
                CheckRelayFleetCommand = "+relayfleet"
            };

            foreach (var node in RelayNodes)
                plan.Nodes.Add(new RelayNetworkNodeRow
                {
                    NodeId = node.Id,
                    Label = node.Id == "malapert" ? "Malapert / Aitken Hub" : node.Id == "phobos" ? "Phobos / Voltaire Endpoint" : node.Label,
                    CoveredRoomCount = node.Rooms,
                    TrunkCapacityUnitsPerSec = TrunkUnitsPerSec,
                    TrunkBytesPerSec = TrunkUnitsPerSec * RelayBytesPerUnit
                });
            return plan;
        }

        // ── Wave QF: Power Plant Works Production & Refit Economics Advisor ──

        private static readonly (string RecipeId, string PartId, string Label, int AlloysQty, int PartsQty, int CarbonOreQty, int WorkUnits, int OutputQty, int MassKg, long ReferenceMinor, long VendorBuybackMinor, string FittedHullsSummary)[] WaveQFPowerPlants = Array.ConvertAll(
            new[]
            {
                ("plant_light", "Light Power Plant", "Prospector, Tender, Wrecker, Scout & Drone"),
                ("plant_vehicle", "Vehicle Power Plant", "Line Tanks, Escort, Heavy Tank & Tycho Crawler"),
                ("plant_walker", "Walker Power Plant", "Mk1 & Mk2 Biped Walkers"),
                ("plant_hauler", "Hauler Power Plant", "Dray, Dray-P & Tycho Lifter")
            },
            plant =>
            {
                var recipe = Ref.RecipeOf(plant.Item1);
                bool batch = recipe.OutputQty > 1;
                string time = batch
                    ? $"{recipe.OutputQty}x batch per {recipe.WorkUnits} WU"
                    : $"{(recipe.WorkUnits / (double)FacilityWorkUnitsPerDay).ToString("0.0", CultureInfo.InvariantCulture)}d Works";
                return (recipe.Id, recipe.Output, batch ? $"{plant.Item2} ({recipe.OutputQty}x Batch)" : plant.Item2, recipe.Alloys, recipe.Parts, recipe.CarbonOre,
                    recipe.WorkUnits, recipe.OutputQty, recipe.PartMassKg, recipe.PartPrice, recipe.PartBuyback,
                    $"{plant.Item3} ({recipe.PartMassKg.ToString("N0", CultureInfo.InvariantCulture)} kg; {time}).");
            });

        public static PowerPlantWorksEconomicsPlan BuildPowerPlantWorksAdvisor(TacSimTradeAndShipState trade)
        {
            var plan = new PowerPlantWorksEconomicsPlan
            {
                NonBuildablePlantCount = 2,
                QuoteVehiclePlantCommand = "+works/quote plant_vehicle"
            };

            PowerPlantWorksRow bestWu = null;
            PowerPlantWorksRow haulerRow = null;
            for (int i = 0; i < WaveQFPowerPlants.Length; i++)
            {
                var p = WaveQFPowerPlants[i];
                long bom = CostOfNeed(trade, "structural_alloys", p.AlloysQty)
                    + CostOfNeed(trade, "industrial_parts", p.PartsQty) + CostOfNeed(trade, "carbon_ore", p.CarbonOreQty);
                long batchBid = PortPartSaleMinor(trade, p.PartId, p.VendorBuybackMinor, p.OutputQty, out long unitBid, out int sellableQty, out _);
                long overInputs = batchBid - bom;
                long perWu = TacSimTradeAndShipState.RoundHalfUp(overInputs / (double)p.WorkUnits);
                var row = new PowerPlantWorksRow
                {
                    RecipeId = p.RecipeId,
                    PartId = p.PartId,
                    Label = p.Label,
                    WorkUnits = p.WorkUnits,
                    OutputQty = p.OutputQty,
                    MassKg = p.MassKg,
                    BomCostMinor = bom,
                    BuybackUnitMinor = unitBid,
                    SellableQty = sellableQty,
                    BatchBuybackMinor = batchBid,
                    BatchOverInputsMinor = overInputs,
                    OverInputsPerWuMinor = perWu,
                    FittedHullsSummary = p.FittedHullsSummary,
                    QuoteCommand = $"+works/quote {p.RecipeId}"
                };
                plan.Rows.Add(row);
                if (bestWu == null || row.OverInputsPerWuMinor > bestWu.OverInputsPerWuMinor) bestWu = row;
                if (p.RecipeId == "plant_hauler") haulerRow = row;
            }

            plan.TopPerWuRecipeId = bestWu.RecipeId;
            plan.TopPerWuMinor = bestWu.OverInputsPerWuMinor;
            plan.StatusLabel = $"Top Plant: {bestWu.RecipeId} ({FormatMinorCreditsCompact(bestWu.OverInputsPerWuMinor)}/WU {BeforeWorksFee})";
            plan.AdvisoryNote = $"Top Works plant: {bestWu.Label} ({FormatMinorCreditsCompact(bestWu.BomCostMinor)} BOM -> {FormatMinorCreditsCompact(bestWu.BatchBuybackMinor)} buyback = {FormatMinorCreditsCompact(bestWu.BatchOverInputsMinor)} / {FormatMinorCreditsCompact(bestWu.OverInputsPerWuMinor)}/WU {BeforeWorksFee}; a port buys up to {PartBuybackCap}, refills 1 per IC day). Hauler plant ({haulerRow.MassKg / 1000}t, {haulerRow.WorkUnits / FacilityWorkUnitsPerDay}d) comes to only {FormatMinorCreditsCompact(haulerRow.OverInputsPerWuMinor)}/WU {BeforeWorksFee} — build for refit only. Capital (60t) & Station (8t) plants are non-buildable.";
            plan.QuoteTopPlantCommand = $"+works/quote {bestWu.RecipeId}";
            return plan;
        }

        // ── Wave QG: Space Ordnance Works Production & Reload Cost Estimator + Corridor Passenger Fare Negotiation & Follow-Up Directory ──

        private static readonly (string RecipeId, string GoodSlug, string Label, int WorkUnits, int OutputQty, int UnitMassKg, int UnitVolumeL, long ReferenceMinor, int DrayReload, int CorvetteReload, int HalcyonReload, string TacticalRole)[] WaveQGSpaceOrdnance = Array.ConvertAll(
            new[]
            {
                ("pd_box", "Point-Defense Rotary Boxes", "Batch", $"{Ref.Int("goods", "pd_box", "rounds_per_unit")} linked rotary rds/box"),
                ("spinal_round", "Spinal Gun Rounds", "Batch", $"{Mount("spinal", "round_damage")}-dmg slug that point defense does not stop"),
                ("torpedo", "Guided Space Torpedoes", "Salvo", $"{Mount("tubes", "warhead_damage")}-dmg guided strike torpedo")
            },
            round =>
            {
                var recipe = Ref.RecipeOf(round.Item1);
                int Reload(string fit) => recipe.Id == "pd_box" ? Ref.PdBoxes(fit) : Ref.Fit(fit, recipe.Id == "torpedo" ? "torpedoes" : "spinal_rounds");
                int kg = Ref.GoodMassKg(recipe.Output);
                return (recipe.Id, recipe.Output, $"{round.Item2} ({recipe.OutputQty}x {round.Item3})", recipe.WorkUnits, recipe.OutputQty, kg,
                    Ref.GoodVolumeL(recipe.Output), Ref.GoodPrice(recipe.Output), Reload("dray"), Reload("corvette"), Reload("halcyon"),
                    $"{round.Item4} ({kg} kg). Batch makes {recipe.OutputQty}; Dray carries {Reload("dray")}, Corvette {Reload("corvette")}, Halcyon {Reload("halcyon")}.");
            });

        /// <summary>What the goods of one batch cost.</summary>
        private static long BatchInputCost(TacSimTradeAndShipState trade, string recipeId)
        {
            long cost = 0L;
            foreach (var (good, qty) in Ref.RecipeOf(recipeId).Inputs) cost += CostOfNeed(trade, good, qty);
            return cost;
        }

        public static SpaceOrdnanceWorksPlan BuildSpaceOrdnanceWorksEstimator(TacSimTradeAndShipState trade)
        {
            long alloysAsk = CostOfNeed(trade, "structural_alloys", 1);
            long carbonAsk = CostOfNeed(trade, "carbon_ore", 1);
            long volatilesAsk = CostOfNeed(trade, "volatiles", 1);
            // The three recipes take the same goods.
            long sharedBom = BatchInputCost(trade, "pd_box");

            var plan = new SpaceOrdnanceWorksPlan
            {
                AlloysAskMinor = alloysAsk,
                CarbonOreAskMinor = carbonAsk,
                VolatilesAskMinor = volatilesAsk,
                SharedBatchBomMinor = sharedBom,
                Status = "works_ordnance_ready",
                StatusLabel = $"Batch Inputs {FormatMinorCreditsCompact(sharedBom)}, {BeforeWorksFee}",
                QuotePdBoxCommand = "+works/quote pd_box",
                QuoteTorpedoCommand = "+works/quote torpedo"
            };

            for (int i = 0; i < WaveQGSpaceOrdnance.Length; i++)
            {
                var o = WaveQGSpaceOrdnance[i];
                long batchRef = o.ReferenceMinor * o.OutputQty;
                long craftedUnit = TacSimTradeAndShipState.RoundHalfUp(sharedBom / (double)o.OutputQty);
                plan.Rows.Add(new SpaceOrdnanceWorksRow
                {
                    RecipeId = o.RecipeId,
                    GoodSlug = o.GoodSlug,
                    Label = o.Label,
                    WorkUnits = o.WorkUnits,
                    OutputQty = o.OutputQty,
                    BatchBomMinor = sharedBom,
                    CraftedUnitMinor = craftedUnit,
                    ReferenceUnitMinor = o.ReferenceMinor,
                    BatchRefValueMinor = batchRef,
                    DrayReloadUnits = o.DrayReload,
                    CorvetteReloadUnits = o.CorvetteReload,
                    HalcyonReloadUnits = o.HalcyonReload,
                    TacticalRole = o.TacticalRole,
                    QuoteCommand = $"+works/quote {o.RecipeId}"
                });
            }

            var pdRow = plan.Rows[0];
            var spRow = plan.Rows[1];
            var tpRow = plan.Rows[2];
            plan.DrayFullPdVendorMinor = pdRow.DrayReloadUnits * pdRow.ReferenceUnitMinor;
            plan.DrayFullPdCraftedMinor = TacSimTradeAndShipState.RoundHalfUp(pdRow.DrayReloadUnits * (double)sharedBom / pdRow.OutputQty);
            plan.CorvetteFullReloadVendorMinor =
                pdRow.CorvetteReloadUnits * pdRow.ReferenceUnitMinor +
                spRow.CorvetteReloadUnits * spRow.ReferenceUnitMinor +
                tpRow.CorvetteReloadUnits * tpRow.ReferenceUnitMinor;
            plan.CorvetteFullReloadCraftedMinor =
                TacSimTradeAndShipState.RoundHalfUp(pdRow.CorvetteReloadUnits * (double)sharedBom / pdRow.OutputQty) +
                TacSimTradeAndShipState.RoundHalfUp(spRow.CorvetteReloadUnits * (double)sharedBom / spRow.OutputQty) +
                TacSimTradeAndShipState.RoundHalfUp(tpRow.CorvetteReloadUnits * (double)sharedBom / tpRow.OutputQty);

            plan.AdvisoryNote = $"All 3 space ordnance batches share a {FormatMinorCreditsCompact(sharedBom)} BOM (1 alloy + 1 carbon_ore + 1 volatile) {BeforeWorksFee}: pd_box makes {pdRow.OutputQty} boxes ({FormatMinorCreditsCompact(pdRow.BatchRefValueMinor)} ref, {pdRow.OutputQty / pdRow.DrayReloadUnits} full Dray reloads), spinal_round makes {spRow.OutputQty} ({FormatMinorCreditsCompact(spRow.BatchRefValueMinor)} ref), torpedo makes {tpRow.OutputQty} ({FormatMinorCreditsCompact(tpRow.BatchRefValueMinor)} ref). Dray full PD rearm: {FormatMinorCreditsCompact(plan.DrayFullPdVendorMinor)} vendor vs {FormatMinorCreditsCompact(plan.DrayFullPdCraftedMinor)} of inputs. The quote has the fee.";
            return plan;
        }

        public static CorridorPassengerDirectoryPlan BuildCorridorPassengerDirectoryAdvisor(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeSpreadPortKey(trade?.ActiveVenue, trade?.ShipDockedPort);
            var travelers = Ref.At("travelers").AsArray();
            CorridorPassengerOpportunityRow Opportunity(JsonNode traveler, string lounge, string questTitle, string questSummary)
            {
                long opening = traveler["opening_fare_minor"].AsLong();
                long max = traveler["max_fare_minor"].AsLong();
                string from = traveler["from"].AsString();
                long? provCost = PassengerStores(trade, from, traveler["to"].AsString()).CostMinor;
                return new CorridorPassengerOpportunityRow
                {
                    PassengerId = traveler["id"].AsString(),
                    Name = traveler["name"].AsString(),
                    OriginPortId = from,
                    DestinationPortId = traveler["to"].AsString(),
                    LoungeLocation = lounge,
                    OpeningFareMinor = opening,
                    MaxFareMinor = max,
                    ProvisionsCostMinor = provCost,
                    OpeningNetMarginMinor = opening - provCost,
                    MaxNetMarginMinor = max - provCost,
                    FollowUpQuestTitle = questTitle,
                    FollowUpSummary = questSummary,
                    IsAtCurrentPort = localPortId == from
                };
            }
            var nadia = Opportunity(travelers[0], "Ceres · Slack Line", "See her safely there (Ma)",
                "Accept Ma's optional favor at Slack Line BEFORE delivering Nadia to Stickney for a one-time relationship bonus.");
            var leila = Opportunity(travelers[1], "Stickney · Shift Board", "A second reading -> Trade or Survey branch",
                "Post-arrival at Ceres, inspect Exchange Hall sample tap, then choose either fittings trade OR surface scan/sounding.");

            CorridorPassengerOpportunityRow localTrav = nadia.IsAtCurrentPort ? nadia : (leila.IsAtCurrentPort ? leila : null);
            int? directDays = localTrav == null ? null : PassengerStores(trade, localTrav.OriginPortId, localTrav.DestinationPortId).Days;
            long rtMax = nadia.MaxFareMinor + leila.MaxFareMinor;
            string stores = directDays.HasValue
                ? $" ({FormatMinorCreditsCompact(localTrav.OpeningNetMarginMinor.Value)}–{FormatMinorCreditsCompact(localTrav.MaxNetMarginMinor.Value)} net after {FormatMinorCreditsCompact(localTrav.ProvisionsCostMinor.Value)} {directDays}d provisions)."
                : $". {StoresUnknown}";

            var plan = new CorridorPassengerDirectoryPlan
            {
                LocalPortId = localPortId,
                DirectTransitDays = directDays,
                RoundTripMaxFareMinor = rtMax,
                LocalTraveler = localTrav,
                Status = localTrav != null ? "local_traveler_available" : "remote_corridor_advisory",
                StatusLabel = localTrav != null
                    ? $"{localTrav.Name} Here · {FormatMinorCreditsCompact(localTrav.OpeningFareMinor)}–{FormatMinorCreditsCompact(localTrav.MaxFareMinor)}"
                    : $"2 Persistent Travelers · {FormatMinorCreditsCompact(rtMax)} RT Max Fares",
                AdvisoryNote = localTrav != null
                    ? $"{localTrav.Name} ({localTrav.LoungeLocation} -> {localTrav.DestinationPortId}): {Ref.Credits(localTrav.OpeningFareMinor)} opening / {Ref.Credits(localTrav.MaxFareMinor)} max funded{stores} Follow-up: {localTrav.FollowUpQuestTitle}. Persistent traveler — negotiate & board before departure."
                    : $"Two persistent corridor travelers: Nadia Okafor-Sato (Ceres Slack Line -> Stickney, Ma's favor) & Leila Mensah-Kovács (Stickney Shift Board -> Ceres, Exchange sample tap + Trade/Survey branch). Both fund {nadia.OpeningFareMinor / 100L}–{Ref.Credits(nadia.MaxFareMinor)} before their stores.",
                CheckPassageCommand = "+passage",
                CheckQuestCommand = "+quest",
                PlanPassageLegCommand = PlanTo(trade, "stickney", "ceres")
            };
            plan.Travelers.Add(nadia);
            plan.Travelers.Add(leila);
            return plan;
        }

        // ── Wave QH: Dray-P Vehicle Bay Fit & Surface Sortie Pairing Planner ──

        private static readonly (string Id, string Label, int MassT, int VolM3, int MaxTowT, string Role)[] WaveQHDrayPBayPairings =
        {
            BayPairing("2x_prospector", "2x Prospector", "tv_prospector", "tv_prospector", $"Max mining throughput ({Tonnes(2 * ProspectorHopperMaxKg)}t combined hopper; {2 * Ref.Int("tools", "drill", "yield_t", "rich")}t/{RigDrillCycleIcMins}m on Rich pockets); unarmed."),
            BayPairing("prospector_tender", "Prospector + Tender", "tv_prospector", "tv_tender", $"Sustained field mining with {Tonnes(Ref.Hull("tv_tender", "stores_kg"))}t/{Tonnes(Ref.Hull("tv_tender", "stores_l"))}m3 mobile spares/ammo stores & {Tonnes(Ref.Hull("tv_tender", "tow_kg"))}t recovery."),
            BayPairing("prospector_escort", "Prospector + Escort", "tv_prospector", "tv_escort", "Armed 105mm/Class II escort security beside 1 core-drill prospector for raided sites."),
            BayPairing("2x_escort", "2x Escort", "tv_escort", "tv_escort", "Twin 105mm line-tank security fireteam for contested ground landings."),
            BayPairing("prospector_wrecker", "Prospector + Wrecker", "tv_prospector", "tv_wrecker", $"Mining + {Tonnes(Ref.Hull("tv_wrecker", "tow_kg"))}t heavy tow capable of recovering {LineTankTonnes}t raider line tanks."),
            BayPairing("escort_wrecker", "Escort + Wrecker", "tv_escort", "tv_wrecker", "Armed combat salvage & line-tank recovery team."),
            BayPairing("2x_wrecker", "2x Wrecker", "tv_wrecker", "tv_wrecker", "Two heavy tows.")
        };

        private static (string Id, string Label, int MassT, int VolM3, int MaxTowT, string Role) BayPairing(string id, string label, string first, string second, string role) =>
            (id, label, Ref.HullTonnes(first) + Ref.HullTonnes(second),
                (Ref.Hull(first, "bay_volume_l") + Ref.Hull(second, "bay_volume_l")) / 1000,
                Math.Max(Ref.HullTonnes(first, "tow_kg"), Ref.HullTonnes(second, "tow_kg")), role);

        public static DrayPBayPairingPlan BuildDrayPBayPairingPlanner(TacSimTradeAndShipState trade)
        {
            string hullClass = ShipUnitKeyOrDray(trade);
            bool isDrayP = hullClass == "dray_p";
            var bay = Ref.At("units", "dray_p", "bay");
            int bayMassCap = bay["mass_kg"].AsInt() / 1000;
            int bayVolCap = bay["volume_l"].AsInt() / 1000;
            int DrayP(string figure) => Ref.Hull("dray_p", figure);

            var plan = new DrayPBayPairingPlan
            {
                HullClass = hullClass,
                IsDrayP = isDrayP,
                DrayHoldTonnes = Ref.HullTonnes("dray", "cargo_kg"),
                DrayHoldM3 = Ref.Hull("dray", "cargo_l") / 1000,
                DrayPHoldTonnes = Ref.HullTonnes("dray_p", "cargo_kg"),
                DrayPHoldVolumeL = DrayP("cargo_l"),
                BaySlotLimit = bay["slots"].AsInt(),
                BayMassLimitTonnes = bayMassCap,
                BayVolumeLimitM3 = bayVolCap,
                RailPayloadCeilingKg = DrayP("payload_ceiling_kg"),
                // What the ceiling leaves with everything full: the hold, the tank, the locker, the berths, and two Prospectors in the bay.
                DrayPRailHeadroomKg = DrayP("payload_ceiling_kg") - DrayP("cargo_kg") - DrayP("propellant_kg") - DrayP("provisions_kg")
                    - DrayP("berths") * DrayP("occupant_kg") - 2 * Ref.Hull("tv_prospector", "dry_mass_kg"),
                CheckTvCommand = "+tv",
                CheckShipCommand = "+ship",
                CheckCoopCommand = "+coop"
            };

            int valid = 0;
            for (int i = 0; i < WaveQHDrayPBayPairings.Length; i++)
            {
                var p = WaveQHDrayPBayPairings[i];
                int mMargin = bayMassCap - p.MassT;
                int vMargin = bayVolCap - p.VolM3;
                bool fits = mMargin >= 0 && vMargin >= 0;
                if (fits) valid++;
                plan.Pairings.Add(new DrayPBayPairingRow
                {
                    Id = p.Id,
                    Label = p.Label,
                    MassTonnes = p.MassT,
                    VolumeM3 = p.VolM3,
                    MassMarginTonnes = mMargin,
                    VolumeMarginM3 = vMargin,
                    FitsBay = fits,
                    MaxTowTonnes = p.MaxTowT,
                    RoleSummary = p.Role
                });
            }

            plan.ValidPairingCount = valid;
            string bayWords = $"{plan.BaySlotLimit} slots, {bayMassCap}t / {bayVolCap}m3";
            string holdWords = $"{plan.DrayPHoldTonnes}t / {Tonnes(plan.DrayPHoldVolumeL)}m3";
            var heaviest = plan.Pairings.Find(p => p.FitsBay);
            foreach (var p in plan.Pairings)
                if (p.FitsBay && p.MassTonnes > heaviest.MassTonnes) heaviest = p;
            string tooBig = string.Join(" ", plan.Pairings.FindAll(p => !p.FitsBay).ConvertAll(p => $"{p.Label} ({p.MassTonnes}t / {p.VolumeM3}m3) exceeds the bay."));
            plan.Status = isDrayP ? "bay_equipped" : "hauler_refit_needed";
            plan.StatusLabel = isDrayP
                ? $"Dray-P Bay Active · {valid}/{plan.Pairings.Count} Pairings Fit"
                : $"Standard Dray · Refit Prospector (-{plan.DrayHoldTonnes - plan.DrayPHoldTonnes}t Hold)";
            plan.AdvisoryNote = isDrayP
                ? $"Dray-P stern bay ({bayWords}; {holdWords} hold with stow.ore, {plan.DrayPRailHeadroomKg.ToString("N0", CultureInfo.InvariantCulture)} kg rail headroom) fits {valid} two-rig teams up to {heaviest.Label} ({heaviest.MassTonnes}t / {heaviest.VolumeM3}m3 for {heaviest.MaxTowTonnes}t line-tank salvage). {tooBig}"
                : $"Standard Dray carries {plan.DrayHoldTonnes}t / {plan.DrayHoldM3}m3 bulk (no vehicle bay). +coop/refit prospector converts to Dray-P ({holdWords} + stow.ore) with a stern bay ({bayWords}) fitting {valid} two-rig pairings up to {heaviest.Label} ({heaviest.MassTonnes}t / {heaviest.VolumeM3}m3).";
            return plan;
        }

        // ── Wave QJ: Outer-System Grand Arbitrage & Concord Relief Planner + Five-Port Bunkering, Provisions & Emergency Scarcity Atlas ──

        /// <summary>A full Dray's hold of two goods, from the posted ask of one port to the posted bid of the other.</summary>
        private static OuterSystemArbitrageLegRow OuterLeg(TacSimTradeAndShipState trade, string id, string name, string from, string to, params (string Good, int Qty)[] mix)
        {
            double? secs = trade?.PassageInView(from, to)?.Seconds;
            int load = 0;
            long loadL = 0L, gross = 0L, alone = 0L;
            var loads = new List<string>();
            var buys = new List<string>();
            foreach (var (good, qty) in mix)
            {
                var bid = Ref.PostedBid(to, good);
                long margin = bid.PriceMinor - Ref.PostedAsk(from, good);
                load += qty;
                loadL += (long)qty * Ref.GoodVolumeL(good);
                gross += qty * margin;
                alone = Math.Max(alone, margin * Math.Min(Ref.HullTonnes("dray", "cargo_kg"), Ref.Hull("dray", "cargo_l") / Ref.GoodVolumeL(good)));
                loads.Add($"{qty}t {good} (+{Ref.Credits(margin)})");
                buys.Add($"{good} @ {Ref.Credits(bid.PriceMinor)}, {bid.Cap.ToString("N0", CultureInfo.InvariantCulture)} cap / {bid.PerIcDay}/d");
            }
            return new OuterSystemArbitrageLegRow
            {
                Id = id,
                Label = name,
                OriginPortId = from,
                DestPortId = to,
                TransitDaysTenths = secs.HasValue ? TacSimTradeAndShipState.RoundHalfUpInt(secs.Value * 10.0 / 86400.0) : (int?)null,
                LoadMixSummary = $"{string.Join(" + ", loads)} = {load}t / {Tonnes(loadL)}m3",
                GrossMarginMinor = gross,
                PureSingleGoodBestMinor = alone,
                MixBonusMinor = gross - alone,
                MarginPerIcDayMinor = secs.HasValue ? TacSimTradeAndShipState.RoundHalfUp(gross * 86400.0 / secs.Value) : (long?)null,
                BuyerOrgSummary = $"{Ref.PostedBid(to, mix[0].Good).Buyer} ({string.Join("; ", buys)})"
            };
        }

        public static OuterSystemArbitragePlan BuildOuterSystemArbitragePlanner(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeCorridorHubId(
                !string.IsNullOrWhiteSpace(trade?.ActiveVenue) ? trade.ActiveVenue :
                (!string.IsNullOrWhiteSpace(trade?.ShipDockedPort) ? trade.ShipDockedPort : "ceres"));
            if (string.IsNullOrEmpty(localPortId)) localPortId = "ceres";
            bool atLuna = localPortId == "luna";

            var plan = new OuterSystemArbitragePlan
            {
                LocalPortId = localPortId,
                AtLunaReliefOffice = atLuna,
                ConcordReliefHullName = Ref.At("relief", "hull_names")[0].AsString(),
                ConcordReliefUnit = Ref.Text("relief", "unit"),
                ConcordReliefPrefix = Ref.Text("relief", "registry_prefix"),
                ConcordReliefStakeMinor = Ref.Long("relief", "stake_minor"),
                ConcordReliefBuyoutMinor = Ref.Long("relief", "buyout_minor"),
                ConcordReliefSharePermille = Ref.Int("relief", "share_permille"),
                ConcordReliefDormancyRealDays = Ref.Int("relief", "dormancy_real_days"),
                CheckMarketCommand = "+market",
                PlanTopRunCommand = PlanTo(trade, "deimos", "isidis", "stickney"),
                CheckDepthBoardsCommand = "+market/depth tacsim:instrument_boards"
            };

            var lunaDeimos = OuterLeg(trade, "luna_deimos_mixed", "Luna -> Deimos Optimal Mix", "luna", "deimos", ("instrument_boards", 40), ("structural_alloys", 60));
            var lunaTitan = OuterLeg(trade, "luna_titan_mixed", "Luna -> Titan Optimal Mix", "luna", "titan", ("instrument_boards", 40), ("structural_alloys", 60));
            var titanDeimos = OuterLeg(trade, "titan_deimos_mixed", "Titan -> Deimos Backhaul Mix", "titan", "deimos", ("volatiles", 75), ("carbon_feedstock", 25));
            var titanLuna = OuterLeg(trade, "titan_luna_mixed", "Titan -> Luna Direct Backhaul Mix", "titan", "luna", ("volatiles", 75), ("carbon_feedstock", 25));
            plan.Legs.AddRange(new[] { lunaDeimos, lunaTitan, titanDeimos, titanLuna });
            foreach (var leg in plan.Legs)
                plan.TopSingleTripMarginMinor = Math.Max(plan.TopSingleTripMarginMinor, leg.GrossMarginMinor);

            string Margin(OuterSystemArbitrageLegRow leg) => Ref.Credits(leg.GrossMarginMinor);
            string PerDay(OuterSystemArbitrageLegRow leg) => leg.MarginPerIcDayMinor.HasValue
                ? $" ({Ref.Credits(TacSimTradeAndShipState.RoundHalfUp(leg.MarginPerIcDayMinor.Value / 100.0) * 100L)}/IC-day)"
                : string.Empty;
            string InDays(OuterSystemArbitrageLegRow leg) => leg.TransitDaysTenths.HasValue
                ? $" in {(leg.TransitDaysTenths.Value / 10.0).ToString("0.0", CultureInfo.InvariantCulture)}d"
                : string.Empty;
            string relief = $"Concord Relief at Luna's berth gallery charters the Halcyon {plan.ConcordReliefHullName} ({Ref.Credits(plan.ConcordReliefStakeMinor)} stake/buyout, {plan.ConcordReliefSharePermille / 10}% lay, {plan.ConcordReliefDormancyRealDays}d dormancy).";
            plan.Status = atLuna ? "luna_relief_and_outbound" : (localPortId == "titan" ? "titan_backhaul_ready" : "regional_arbitrage_ready");
            plan.StatusLabel = atLuna
                ? $"At Luna · +{Margin(lunaTitan)} Titan / +{Margin(lunaDeimos)} Deimos{InDays(lunaDeimos)}"
                : (localPortId == "titan"
                    ? $"At Titan · +{Margin(titanDeimos)} Deimos Backhaul"
                    : "Outer Arb · 40t Boards + 60t Alloys = 100% Hold");
            plan.AdvisoryNote = atLuna
                ? $"At Aitken Highport (Luna): mix {lunaDeimos.LoadMixSummary} — yields +{Margin(lunaDeimos)} at posted prices to Deimos{InDays(lunaDeimos)}{PerDay(lunaDeimos)} or +{Margin(lunaTitan)} to Titan{InDays(lunaTitan)}. {relief}"
                : (localPortId == "titan"
                    ? $"At Ligeia Terminal (Titan): load {titanDeimos.LoadMixSummary} — nets +{Margin(titanDeimos)} at posted prices to Deimos{InDays(titanDeimos)} (Luna: +{Margin(titanLuna)}{InDays(titanLuna)}). Bunker propellant here at {Ref.Credits(Ref.PostedAsk("titan", "propellant"))}/t!"
                    : $"Outer-system density-mix arbitrage at posted prices: Luna -> Deimos pays +{Margin(lunaDeimos)}; Luna -> Titan pays +{Margin(lunaTitan)} (+{Ref.Credits(lunaTitan.MixBonusMinor)} over the better good alone); Titan -> Deimos nets +{Margin(titanDeimos)}. {relief}");
            return plan;
        }

        public static FivePortPriceAtlasPlan BuildFivePortPriceAtlas(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeCorridorHubId(
                !string.IsNullOrWhiteSpace(trade?.ActiveVenue) ? trade.ActiveVenue :
                (!string.IsNullOrWhiteSpace(trade?.ShipDockedPort) ? trade.ShipDockedPort : "ceres"));
            if (string.IsNullOrEmpty(localPortId)) localPortId = "ceres";
            long Fuel(string port) => Ref.PostedAsk(port, "propellant");
            long Stores(string port) => Ref.PostedAsk(port, "provisions");
            long cheapestFuel = Ref.BestPostedAsk("propellant", out string cheapestFuelPort);
            string costliestStores = Ref.MarketPortIds[0];
            foreach (string port in Ref.MarketPortIds)
                if (Stores(port) > Stores(costliestStores)) costliestStores = port;
            int lockerDays = Ref.LockerCrewDays("dray");

            var plan = new FivePortPriceAtlasPlan
            {
                LocalPortId = localPortId,
                CheapestPropellantPortId = cheapestFuelPort,
                CheapestPropellantAskMinor = cheapestFuel,
                CostliestProvisionsPortId = costliestStores,
                CostliestProvisionsAskMinor = Stores(costliestStores),
                Locker120dFillSavingsVsTitanMinor = lockerDays * (Stores(costliestStores) - Stores("luna")),
                Tank40tBunkerSavingsAtTitanMinor = 40L * (Fuel("luna") - cheapestFuel),
                UniformImpoundReleaseFeeMinor = PortReleaseFeeMinor,
                Status = localPortId == "titan" ? "titan_provisions_premium" : (localPortId == "ceres" ? "cheap_bunker_port" : "inner_standard_port"),
                CheckMarketVendorsCommand = "+market/vendors",
                CheckPropellantDepthCommand = "+market/depth tacsim:propellant",
                CheckProvisionsDepthCommand = "+market/depth tacsim:provisions"
            };

            foreach (string port in Ref.MarketPortIds)
            {
                var emergency = Ref.At("ports", port, "emergency");
                var premium = Ref.At("ports", port, "premium");
                var intake = Ref.PostedBid(port, "propellant");
                string goods = intake == null ? "none" : $"none (propellant intake bid {Ref.Credits(intake.PriceMinor)} only)";
                if (!emergency.IsNull)
                {
                    var names = emergency["goods"].AsArray().ConvertAll(good => good.AsString());
                    goods = $"{string.Join(", ", names)}{(names.Count == 1 ? " ONLY" : string.Empty)} ({emergency["intake"].AsInt()}u)";
                }
                plan.Ports.Add(new PortBunkeringAtlasRow
                {
                    PortId = port,
                    Label = Ref.PortWithBody(port),
                    PropellantAskMinor = Fuel(port) > 0L ? Fuel(port) : (long?)null,
                    ProvisionsAskMinor = Stores(port) > 0L ? Stores(port) : (long?)null,
                    EmergencyOrg = emergency["org"].AsString(),
                    EmergencyRatioPermille = emergency["ratio_permille"].AsInt(),
                    EmergencyGoodsSummary = goods,
                    ScarcityKPermille = premium["k_permille"].AsInt(),
                    ScarcityCapPermille = premium["cap_permille"].AsInt(),
                    ImpoundReleaseFeeMinor = Ref.Long("ports", port, "release_fee_minor"),
                    IsCurrentPort = localPortId == port
                });
            }

            plan.StatusLabel = localPortId == "titan"
                ? $"Titan: {Ref.Credits(Fuel("titan"))} Fuel (Cheapest) · {Ref.Credits(Stores("titan"))} Stores (2x!)"
                : (localPortId == "ceres"
                    ? $"Ceres: {Ref.Credits(Fuel("ceres"))} Fuel (-{TacSimTradeAndShipState.RoundHalfUpInt(100.0 - Fuel("ceres") * 100.0 / Fuel("luna"))}% vs Mars/Luna) · {Ref.Credits(Stores("ceres"))} Stores"
                    : $"Inner Port: {Ref.Credits(Fuel("luna"))} Fuel · {Ref.Credits(Stores("luna"))} Stores (Top Up Before Titan)");
            plan.AdvisoryNote = $"Posted bunkering atlas: propellant is {Ref.Credits(Fuel("titan"))}/t at Titan, {Ref.Credits(Fuel("ceres"))}/t at Ceres, and {Ref.Credits(Fuel("luna"))}/t at Stickney/Luna/Deimos (40t fill saves {Ref.Credits(plan.Tank40tBunkerSavingsAtTitanMinor)} at Titan or {Ref.Credits(40L * (Fuel("luna") - Fuel("ceres")))} at Ceres); Isidis has no fuel/stores asks. Provisions are {Ref.Credits(Stores("luna"))}/d everywhere EXCEPT Titan at {Ref.Credits(Stores("titan"))}/d (fill the {lockerDays}d locker before departing Luna to save {Ref.Credits(plan.Locker120dFillSavingsVsTitanMinor)}). Scarcity premium scales up to +{ReachPremiumCapPermille / 10}% (k={ReachPremiumKPermille}‰); emergency buyback pays {(EmergencyReachRatioPermille / 1000.0).ToString("0.0", CultureInfo.InvariantCulture)}x (Titan: provisions only); impound release is {Ref.Credits(PortReleaseFeeMinor)} everywhere.";
            return plan;
        }

        // ── Wave QL: Slack Line Persistent Crew Directory ──

        public static SlackLineCrewDirectoryPlan BuildSlackLineCrewDirectory(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeCorridorHubId(
                !string.IsNullOrWhiteSpace(trade?.ActiveVenue) ? trade.ActiveVenue :
                (!string.IsNullOrWhiteSpace(trade?.ShipDockedPort) ? trade.ShipDockedPort : "ceres"));
            if (string.IsNullOrEmpty(localPortId)) localPortId = "ceres";
            bool atCeres = localPortId == "ceres";

            var plan = new SlackLineCrewDirectoryPlan
            {
                LocalPortId = localPortId,
                AtCeresSlackLinePort = atCeres,
                Status = atCeres ? "at_slack_line_port" : "remote_hiring_advisory",
                StatusLabel = atCeres
                    ? "At Ceres · 3 Slack Line Crew (0cr Upfront)"
                    : "Ceres Slack Line · 2 Mining/Rec + 1 Combat Escort",
                AdvisoryNote = atCeres
                    ? "Walk to the Slack Line (c10) and run +sortie/crew to hire persistent crew at 0cr upfront wage: Ilya Mendes (mining/recovery operator), Sana Okonkwo (mining/recovery detachment commander), and Rook Adeyemi (combat escort gunner ONLY — refuses mining). Board hired crew with +sortie/board before launch."
                    : "Three persistent crew await at Ceres Freeport Slack Line (c10, 0cr upfront wage): Ilya Mendes (mining/recovery operator), Sana Okonkwo (mining/recovery detachment commander), and Rook Adeyemi (combat escort gunner for tv_escort). Persistent contracts survive reboots.",
                CheckSortieCrewCommand = "+sortie/crew",
                CheckTvCommand = "+tv"
            };

            foreach (var offer in WavePWCrewOffers)
            {
                var duties = new List<string>(offer.Duties);
                var row = new SlackLineCrewOfferRow
                {
                    NpcId = $"npc.{offer.Id}",
                    Name = offer.Name,
                    LoungeRoom = "c10_slack_line",
                    MissionScope = offer.MissionScope,
                    CanMine = duties.Contains("mining"),
                    CanRecover = duties.Contains("recovery"),
                    CanEscortCombat = duties.Contains("combat"),
                    UpfrontWageMinor = 0L,
                    RoleSummary = !duties.Contains("mining")
                        ? "Armed escort gunner (combat ONLY — no mining); holds fire until ordered, replies WILCO/NEGATIVE."
                        : offer.MissionScope == "detachment_commander"
                            ? "Detachment commander for multi-rig mining & recovery operations; coordinates unit permissions."
                            : "Subordinate rig operator for mining & recovery sorties (Prospector / Tender / Wrecker)."
                };
                row.Duties.AddRange(duties);
                plan.Crew.Add(row);
                if (row.CanMine) plan.MiningCapableCount++;
                if (row.CanEscortCombat) plan.CombatEscortCount++;
                if (row.MissionScope == "detachment_commander") plan.CommanderCapableCount++;
            }
            plan.CrewCount = plan.Crew.Count;
            return plan;
        }

        // ── Wave QO: Space Combat Mount & Point-Defense Screen Calculator ──

        public static SpaceCombatMountAndScreenPlan BuildSpaceCombatMountAndScreenPlanner(TacSimTradeAndShipState trade)
        {
            string activeHull = ShipUnitKeyOrDray(trade);
            bool isWarship = activeHull == "corvette" || activeHull == "halcyon";

            var plan = new SpaceCombatMountAndScreenPlan
            {
                ActiveHullClass = activeHull,
                TorpedoSalvoSize = Mount("tubes", "salvo"),
                TorpedoWarheadDamage = Mount("tubes", "warhead_damage"),
                TorpedoIntegrity = 100,
                TorpedoReloadMs = Mount("tubes", "reload_ms"),
                LaserDefenseRangeKm = Mount("laser", "defence_range_m") / 1000,
                LaserDefenseCycleMs = Ref.Int("space_mounts", "laser", "modes", "defence", "cycle_ms"),
                LaserFalloffHalfKm = Mount("laser", "falloff_half_m") / 1000,
                RotaryEnvelopeMeters = Mount("rotary", "envelope_m"),
                RotaryBurstDamage = Mount("rotary", "damage_per_burst"),
                SpinalDamage = Mount("spinal", "round_damage"),
                SpinalStandardMuzzleKms = Mount("spinal", "muzzle_mps") / 1000,
                SpinalRaiderMuzzleKms = Mount("spinal_slow", "muzzle_mps") / 1000,
                Status = isWarship ? "warship_screen_sealed" : "hauler_screen_leaks",
                StatusLabel = isWarship
                    ? "Warship Screen Sealed · Stops Lone 2-Torp Salvo"
                    : "Hauler Screen Leaks 1/2 Torps · Flip 1 Laser to Defense",
                AdvisoryNote = isWarship
                    ? $"Warship PD screen (1 defense laser, {DefenseLaser}, + 2 rotaries, or Halcyon's {Ref.Fit("halcyon", "pd_mounts")} rotaries) stops a lone {Mount("tubes", "salvo")}-torpedo salvo ({Mount("tubes", "warhead_damage")} dmg each). Spinal rounds ({Mount("spinal", "round_damage")} dmg, {Mount("spinal", "muzzle_mps") / 1000} km/s standard vs {Mount("spinal_slow", "muzzle_mps") / 1000} km/s raider) bypass PD & lasers completely — dodge with lateral dV burns!"
                    : $"Hauler defense warning: Dray/Dray-P start with both lasers in offense — {Ref.Fit("dray", "pd_mounts")} rotaries alone ({Tonnes(Mount("rotary", "envelope_m"))}km envelope, {Mount("rotary", "damage_per_burst")} dmg/{Tonnes(Mount("rotary", "cycle_ms"))}s) stop only 1 of {Mount("tubes", "salvo")} torpedoes in a salvo ({Mount("tubes", "warhead_damage")} dmg each). Flip 1 laser to defense ({DefenseLaser}) to seal your screen! Spinal slugs ({Mount("spinal", "round_damage")} dmg) bypass PD — dodge by burning.",
                CheckShipCommand = "+ship",
                QuotePdBoxCommand = "+works/quote pd_box",
                QuoteTorpedoCommand = "+works/quote torpedo"
            };

            string muzzle = $"{Mount("spinal", "muzzle_mps") / 1000} km/s spinal";
            void Screen(string fit, string label, bool stopsSalvo, string verdict) => plan.Fits.Add(new SpaceCombatFitScreenRow
            {
                FitId = fit,
                Label = label,
                Decoys = Ref.Fit(fit, "decoys"),
                TorpedoMag = Ref.Fit(fit, "torpedoes"),
                SpinalMag = Ref.Fit(fit, "spinal_rounds"),
                SpinalMuzzleKms = Ref.Fit(fit, "spinal_mps") / 1000,
                RotaryCount = Ref.Fit(fit, "pd_mounts"),
                RotaryTotalMag = Ref.Fit(fit, "pd_rounds"),
                DefaultDefenseLasers = Ref.Fit(fit, "defending_lasers"),
                StopsLoneTorpedoSalvoDefault = stopsSalvo,
                ScreenVerdict = verdict
            });
            Screen("dray", "Dray Bulk Hauler", false, $"Leaks 1 of 2 torpedoes unless at least 1 laser flips to defense ({DefenseLaser}).");
            Screen("dray_p", "Dray-P Prospector", false, "Same hauler screen as Dray — flip 1 laser to defense when under torpedo fire.");
            Screen("corvette", "Customs Corvette", true, $"Warship screen (1 defense laser + 2 rotaries stops lone salvo); {Mount("laser_short", "base_damage")}-dmg short laser + {muzzle}.");
            Screen("corvette_interdictor", "Interdictor Picket", true, $"Warship screen (1 defense laser + 2 rotaries); dual {Mount("laser", "max_range_m") / 1000}km turret lasers + {muzzle}.");
            Screen("raider_heavy", "Belt Raider", true, $"Warship screen, but slow {Mount("spinal_slow", "muzzle_mps") / 1000} km/s spinal gives a longer burn-dodge window.");
            Screen("halcyon", "Halcyon Cruiser", true, $"{Ref.Fit("halcyon", "pd_mounts")} rotaries alone stop a lone salvo while both lasers stay in offense; {Ref.Fit("halcyon", "torpedoes")} torps / {Ref.Fit("halcyon", "spinal_rounds")} spinal.");
            return plan;
        }

        // ── Wave QS: Six-Port Institutional Liquidity & Buyer Solvency Atlas + Six-Port Signatory & Desk NPC Directory ──

        public static PortOrgLiquidityPlan BuildPortOrgLiquidityAtlas(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeCorridorHubId(
                !string.IsNullOrWhiteSpace(trade?.ActiveVenue) ? trade.ActiveVenue :
                (!string.IsNullOrWhiteSpace(trade?.ShipDockedPort) ? trade.ShipDockedPort : "ceres"));
            if (string.IsNullOrEmpty(localPortId)) localPortId = "ceres";
            bool isShallow = localPortId == "stickney" || localPortId == "isidis";

            long Capital(string port, string org) =>
                Ref.At("ports", port, "orgs").AsArray().Find(row => row["id"].AsString() == org)["capital_major"].AsLong();
            string Thousands(string port, string org) => $"{Capital(port, org) / 1000L}k";
            string Millions(long major) => (major / 1000000.0).ToString("0.00", CultureInfo.InvariantCulture) + "M";
            var warnings = new Dictionary<string, string>
            {
                ["luna"] = $"Crisium Instruments holds {Thousands("luna", "crisium_instruments")} cash — check funding before selling bulk strategic_ore.",
                ["stickney"] = $"Stickney Yards starts at {Thousands("stickney", "stickney_yards")} and Republic Customs at {Thousands("stickney", "republic_customs")} — split large hardware/propellant sales.",
                ["isidis"] = $"Isidis Tank Farm holds {Thousands("isidis", "isidis_tank_farm")} for propellant bids only (no retail market)."
            };
            var plan = new PortOrgLiquidityPlan
            {
                LocalPortId = localPortId,
                Status = isShallow ? "shallow_buyer_warning" : "deep_liquidity_port",
                CheckMarketCommand = "+market",
                CheckVendorsCommand = "+market/vendors",
                CheckChartCommand = "+chart"
            };
            foreach (string port in Ref.MarketPortIds)
            {
                var bids = Ref.PostedBids(port);
                var row = new PortLiquidityAtlasRow
                {
                    PortId = port,
                    Label = Ref.PortWithBody(port),
                    LiquidityWarning = warnings.TryGetValue(port, out string warning) ? warning : null,
                    IsCurrentPort = localPortId == port
                };
                foreach (var org in Ref.At("ports", port, "orgs").AsArray())
                {
                    string id = org["id"].AsString();
                    long capital = org["capital_major"].AsLong();
                    row.OrgCount++;
                    row.TotalCapitalMajor += capital;
                    if (capital <= row.LeadBuyerCapitalMajor || !bids.Exists(bid => bid.Org == id)) continue;
                    row.LeadBuyerOrgId = id;
                    row.LeadBuyerCapitalMajor = capital;
                }
                plan.Ports.Add(row);
                plan.TotalOrgCount += row.OrgCount;
                plan.TotalSystemCapitalMajor += row.TotalCapitalMajor;
                if (row.LeadBuyerCapitalMajor <= plan.DeepestSingleBuyerCapitalMajor) continue;
                plan.DeepestSingleBuyerOrgId = row.LeadBuyerOrgId;
                plan.DeepestSingleBuyerCapitalMajor = row.LeadBuyerCapitalMajor;
            }
            plan.Ports.Sort((a, b) => b.TotalCapitalMajor.CompareTo(a.TotalCapitalMajor));
            int SharePct(PortLiquidityAtlasRow row) => TacSimTradeAndShipState.RoundHalfUpInt(row.TotalCapitalMajor * 100.0 / plan.TotalSystemCapitalMajor);
            plan.CeresLiquiditySharePct = SharePct(plan.Ports.Find(p => p.PortId == "ceres"));
            plan.StatusLabel = isShallow
                ? "Shallow Port Cash · Split Large Sales"
                : $"{plan.TotalOrgCount} Orgs · {Millions(plan.TotalSystemCapitalMajor)} System Liquidity ({plan.Ports[0].Label} {SharePct(plan.Ports[0])}% / {plan.Ports[1].Label} {SharePct(plan.Ports[1])}%)";
            plan.AdvisoryNote = isShallow
                ? $"Liquidity caution at Stickney/Isidis: Kasei holds {Thousands("stickney", "kasei")} for metals/volatiles. {warnings["stickney"]} Split large buyback sales or sell heavy parts at Ceres."
                : $"{plan.TotalOrgCount} chartered orgs hold {Millions(plan.TotalSystemCapitalMajor)} cr starting market liquidity: {string.Join(", ", plan.Ports.ConvertAll(p => $"{p.Label} {Millions(p.TotalCapitalMajor)} ({p.LeadBuyerOrgId} {Millions(p.LeadBuyerCapitalMajor)})"))}.";
            return plan;
        }

        public static SixPortCastDirectoryPlan BuildSixPortCastDirectory(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeCorridorHubId(
                !string.IsNullOrWhiteSpace(trade?.ActiveVenue) ? trade.ActiveVenue :
                (!string.IsNullOrWhiteSpace(trade?.ShipDockedPort) ? trade.ShipDockedPort : "ceres"));
            if (string.IsNullOrEmpty(localPortId)) localPortId = "ceres";

            var plan = new SixPortCastDirectoryPlan
            {
                LocalPortId = localPortId,
                TotalNamedNpcs = 54,
                Status = "cast_directory_ready",
                CheckVendorsCommand = "+market/vendors",
                CheckQuestCommand = "+quest",
                CheckPassageCommand = "+passage"
            };

            plan.Ports.Add(new PortCastDeskRow { PortId = "ceres", Label = "Ceres Freeport", NpcCount = 13, ExchangeContacts = "Rosalind Qureshi-Mbeki (Occator), Margit Søndergaard-Achebe (Exchange)", ReceivingContacts = "Nkem Halvorsen (Clearing), Corin Mbatha (Tycho)", SupplyAndDockContacts = "Dov Akintola (Chandlery)", LoungeAndRegistryContacts = "Ilse Oduya-Brandt & Matthias Kalu (Registry), Yusra \"Ma\" Petrossian (Slack Line)", IsCurrentPort = localPortId == "ceres" });
            plan.Ports.Add(new PortCastDeskRow { PortId = "stickney", Label = "Stickney Yards (Phobos)", NpcCount = 9, ExchangeContacts = "Wren Castillo-Haugen (Service / Yards)", ReceivingContacts = "Jonas Achterberg-Nkemelu (Kasei Receiving)", SupplyAndDockContacts = "Hanne Okonkwo-Steyn (Commissary), Pavla Adeyinka-Rusk (Harbormaster), Teodora Ilunga-Brandt (Customs)", LoungeAndRegistryContacts = "Dmitri \"Mitya\" Abubakar-Lange (Shift Board)", IsCurrentPort = localPortId == "stickney" });
            plan.Ports.Add(new PortCastDeskRow { PortId = "luna", Label = "Aitken Highport (Luna)", NpcCount = 13, ExchangeContacts = "Lorcan Mwangi-Eriksen (Cabeus), Anneliese Okafor-Thistlewood (Crisium)", ReceivingContacts = "Thandiwe Albrecht-Sato (Habitat Receiving), Mireille Devereux-Anand (Clearing)", SupplyAndDockContacts = "Imogen Batista-Okeke (Chandlery), Aurelio Kowalczyk-Amadi (Dockmaster)", LoungeAndRegistryContacts = "Maren Ferro-Wainwright & Kwabena Holt-Iversen (Registry), Ngozi Rasmussen-Oto (Cold Trap)", IsCurrentPort = localPortId == "luna" });
            plan.Ports.Add(new PortCastDeskRow { PortId = "deimos", Label = "Voltaire Anchorage (Deimos)", NpcCount = 9, ExchangeContacts = "Emeka Strand-Villanueva (Syrtis Bonded Exchange)", ReceivingContacts = "Caspian Abiodun-Fleck (Strategic Reserve Receiving)", SupplyAndDockContacts = "Aurek Szabo-Mensah (Harbormaster), Femi Rautio-Grant (Customs)", LoungeAndRegistryContacts = "Marisol Kettunen-Ade & Wilhelmina Tsai-Barros (Long Straw Lounge)", IsCurrentPort = localPortId == "deimos" });
            plan.Ports.Add(new PortCastDeskRow { PortId = "titan", Label = "Ligeia Terminal (Titan)", NpcCount = 8, ExchangeContacts = "Ysolde Marangoni-Teague (Titan Concession Exchange)", ReceivingContacts = "Saoirse Tupou-Lindahl (Selk Townships Receiving)", SupplyAndDockContacts = "Barnabas Oyelowo-Krauss (Commissary), Kenji Abara-Vos (Dockmaster)", LoungeAndRegistryContacts = "Noor Adichie-Brun (Arrivals), Ottoline Quayle-Ibekwe (Ninety-Four Lounge)", IsCurrentPort = localPortId == "titan" });
            plan.Ports.Add(new PortCastDeskRow { PortId = "isidis", Label = "Isidis Concession (Mars)", NpcCount = 2, ExchangeContacts = "Beatrix Oyelaran (Concession Factor)", ReceivingContacts = "Ilse Achterberg-Mensah (Occator Tank Farm)", SupplyAndDockContacts = "Factor landing field only (no commissary)", LoungeAndRegistryContacts = "Concession outpost (2 resident officials)", IsCurrentPort = localPortId == "isidis" });

            var cur = plan.Ports.Find(p => p.IsCurrentPort) ?? plan.Ports[0];
            plan.CurrentPortEntry = cur;
            plan.StatusLabel = $"{cur.Label} ({cur.NpcCount} NPCs) · 54 System-Wide";
            plan.AdvisoryNote = $"{cur.Label} key desks ({cur.NpcCount} of 54 named port staff): Exchange — {cur.ExchangeContacts}; Receiving — {cur.ReceivingContacts}; Supply/Dock — {cur.SupplyAndDockContacts}; Lounge/Registry — {cur.LoungeAndRegistryContacts}.";
            return plan;
        }

        // ── Wave QU: Outer Solar System Bodies & Frontier Belt Gravity Atlas ──

        public static OuterSystemBodiesAtlasPlan BuildOuterSystemBodiesAtlas(TacSimTradeAndShipState trade)
        {
            string hullClass = ShipUnitKeyOrDray(trade);
            bool isCorvette = hullClass.Contains("corvette") || hullClass.Contains("raider");

            var plan = new OuterSystemBodiesAtlasPlan
            {
                HullClass = hullClass,
                                Status = isCorvette ? "outer_moons_landable" : "clusters_only_ceiling",
                CheckChartCommand = "+chart",
                CheckShipCommand = "+ship",
                CheckSurveyCommand = "+survey"
            };

            void Body(string id, string label)
            {
                var body = Ref.At("bodies", id);
                int surfaceMg = body["surface_mg"].AsInt();
                bool Lands(string hull) => (long)Ref.Hull(hull, "landing_accel_mg") * MaxDepartThrottlePermille >= surfaceMg * LandingTwrMinPermille;
                var row = new OuterSystemBodyRow
                {
                    Id = id,
                    Label = label,
                    OuterKind = body["outer_kind"].AsString(),
                    ParentBody = body["parent"].AsString("sun"),
                    SurfaceMg = surfaceMg,
                    RadiusKm = body["radius_km"].AsInt(),
                    OrbitAu = TacSimTradeAndShipState.RoundHalfUp(body["orbit_au"].AsDouble() * 10000.0) / 10000f,
                    PeriodDays = body["period_days"].AsFloat(),
                    Zone = body["zone"].AsString("outer"),
                    OreFamilies = body["ore_goods"].IsNull ? "none" : string.Join(", ", body["ore_goods"].AsArray().ConvertAll(good => good.AsString())),
                    DrayLandable = Lands("dray"),
                    CorvetteLandable = Lands("corvette")
                };
                plan.Bodies.Add(row);
                plan.TotalBodyCount++;
                if (row.OuterKind == "asteroid_cluster") plan.ClusterCount++;
                if (row.OuterKind == "moon") plan.OuterMoonCount++;
                if (row.OuterKind == "planet") plan.IceGiantCount++;
                if (row.DrayLandable) plan.DrayLandableCount++;
                if (row.CorvetteLandable) plan.CorvetteLandableCount++;
            }
            Body("ceres_halo", "Ceres Halo");
            Body("kirkwood_gap_3_1", "Kirkwood Gap 3:1");
            Body("pallas_inclined_belt", "Pallas Inclined Belt");
            Body("saturn_b_ring_edge", "Saturn B-Ring Edge");
            Body("triton", "Triton (Neptune)");
            Body("callisto", "Callisto (Jupiter)");
            Body("europa", "Europa (Jupiter)");
            Body("ganymede", "Ganymede (Jupiter)");
            Body("io", "Io (Jupiter)");
            Body("uranus", "Uranus");
            Body("neptune", "Neptune");

            string Mg(string id) => Ref.Int("bodies", id, "surface_mg").ToString("N0", CultureInfo.InvariantCulture) + " mg";
            int corvetteMg = Ref.Hull("corvette", "landing_accel_mg");
            int drayMg = Ref.Hull("dray", "landing_accel_mg");
            plan.CurrentHullLandableCount = isCorvette ? plan.CorvetteLandableCount : plan.DrayLandableCount;
            plan.StatusLabel = isCorvette
                ? $"Corvette {corvetteMg} mg · {plan.CorvetteLandableCount}/{plan.TotalBodyCount} Outer Bodies Landable"
                : $"Hauler {drayMg} mg Ceiling · {plan.DrayLandableCount}/{plan.TotalBodyCount} Landable (Micro-g Clusters Only)";
            plan.AdvisoryNote = isCorvette
                ? $"Corvette {corvetteMg} mg landing thrust clears all {plan.ClusterCount} belt/ring clusters ({Mg("ceres_halo")}) plus all {plan.OuterMoonCount} outer moons: Triton ({Mg("triton")}), Callisto ({Mg("callisto")}), Europa ({Mg("europa")}), Ganymede ({Mg("ganymede")}), and Io ({Mg("io")}). Only Uranus ({Mg("uranus")}) and Neptune ({Mg("neptune")}) remain orbital-only."
                : $"Dray/Halcyon {drayMg} mg ceiling lands on all {plan.ClusterCount} micro-g clusters ({Mg("ceres_halo")}): {string.Join(", ", plan.Bodies.FindAll(b => b.OuterKind == "asteroid_cluster").ConvertAll(b => $"{b.Label} ({b.Zone}: {b.OreFamilies})"))}. Outer moons ({Mg("triton")} and up) require Corvette {corvetteMg} mg thrusters.";
            return plan;
        }

        // ── Wave QV: Ship Interior Compartments & Stowage Layout Atlas ──

        public static ShipInteriorAndStowagePlan BuildShipInteriorAndStowageAtlas(TacSimTradeAndShipState trade)
        {
            string activeHullClass = ShipUnitKeyOrDray(trade);
            var plan = new ShipInteriorAndStowagePlan
            {
                ActiveHullClass = activeHullClass,
                DrayToDrayPCargoTradeoffT = Ref.HullTonnes("dray", "cargo_kg") - Ref.HullTonnes("dray_p", "cargo_kg"),
                DrayToDrayPCargoTradeoffM3 = (Ref.Hull("dray", "cargo_l") - Ref.Hull("dray_p", "cargo_l")) / 1000f,
                HalcyonCrewDays = Ref.LockerCrewDays("halcyon"),
                HalcyonBerths = Ref.Hull("halcyon", "berths"),
                CheckShipCommand = "+ship",
                CheckPassageCommand = "+passage"
            };

            void Layout(string hull, string label, string words)
            {
                var row = new ShipInteriorLayoutRow
                {
                    HullId = hull,
                    Label = label,
                    DryMassT = Ref.HullTonnes(hull),
                    Berths = Ref.Hull(hull, "berths"),
                    WalkableRoomCount = Ref.Hull(hull, "walkable_rooms"),
                    HasVehicleBay = !Ref.At("units", hull, "bay").IsNull,
                    HasRelayRoom = hull == "halcyon",
                    CargoMassT = Ref.HullTonnes(hull, "cargo_kg"),
                    CargoVolumeM3 = Ref.Hull(hull, "cargo_l") / 1000f,
                    PropellantMassT = Ref.HullTonnes(hull, "propellant_kg"),
                    ProvisionsCrewDays = Ref.LockerCrewDays(hull)
                };
                row.LayoutNote = $"{words} {row.WalkableRoomCount} walkable rooms, {row.Berths} berths, {row.CargoMassT} t / {Tonnes(Ref.Hull(hull, "cargo_l"))} m3 hold, {row.PropellantMassT.ToString("N0", CultureInfo.InvariantCulture)} t tank, {row.ProvisionsCrewDays.ToString("N0", CultureInfo.InvariantCulture)} crew-days of stores.";
                plan.Hulls.Add(row);
            }
            Layout("dray", "Dray Bulk Hauler", "Airlock, passage, bridge, crew, hold and engineering, and the stowage.");
            Layout("dray_p", "Dray-P Prospecting Hauler", "Adds a vehicle bay for two rigs, for a smaller hold.");
            Layout("corvette", "Corvette Patrol Cutter", $"Lands on {Ref.Hull("corvette", "landing_accel_mg")} mg of thrust.");
            Layout("halcyon", "Halcyon Relief Cruiser", "Has a relay room and a vehicle bay.");
            Layout("raider_heavy", "Belt Raider (Corvette Hull)", "A raider in a corvette's hull, with no vehicle bay.");
            Layout("tycho_lifter", "Tycho Heavy Lifter", $"Heavy recovery lifter with a {LifterBay} crawler bay.");
            plan.SpacecraftCount = plan.Hulls.Count;

            var cur = plan.Hulls.Find(h => activeHullClass == h.HullId) ?? plan.Hulls.Find(h => activeHullClass.Contains(h.HullId)) ?? plan.Hulls[0];
            plan.ActiveEntry = cur;
            plan.Status = cur.HasVehicleBay ? "bay_equipped_hull" : "bulk_only_hull";
            plan.StatusLabel = $"{cur.Label} · {cur.CargoMassT}t / {cur.CargoVolumeM3:0.#}m3 · {cur.Berths} Berths";
            plan.AdvisoryNote = $"{cur.Label}: {cur.LayoutNote} A Dray-P trades {plan.DrayToDrayPCargoTradeoffT} t / {plan.DrayToDrayPCargoTradeoffM3.ToString("0.#", CultureInfo.InvariantCulture)} m3 of hold for its bay.";
            return plan;
        }

        // ── Wave QW: Bay Workshop Labor Tariff Schedule ──

        public static WorkshopLaborTariffPlan BuildWorkshopLaborTariffSchedule(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeCorridorHubId(!string.IsNullOrWhiteSpace(trade?.ActiveVenue) ? trade.ActiveVenue : trade?.ShipDockedPort);
            int mult = WorkshopMultiplierAt(localPortId);
            long refitCr = WorkshopTariffReplaceCompMinor / 100L;
            int localRefit = TacSimTradeAndShipState.RoundHalfUpInt(refitCr * mult / 1000.0);
            bool isBase = mult <= WorkshopMultiplierAt("stickney");

            var plan = new WorkshopLaborTariffPlan
            {
                LocalPortId = localPortId,
                LocalMultiplierPermille = mult,
                BaseHourlyRateCr = (int)TariffHourCr,
                MinMultiplierPermille = WorkshopTariffMinMultPermille,
                MaxMultiplierPermille = WorkshopTariffMaxMultPermille,
                BayRefitFeeCeilingCr = Ref.Constant("bay_max_fee_minor") / 100,
                LocalRefitCostCr = localRefit,
                Status = mult == 0 ? "no_workshop" : (isBase ? "base_rate_workshop" : "premium_rate_workshop"),
                StatusLabel = mult == 0
                    ? localPortId.Length > 0 ? "No Workshop Here" : NoPortHere
                    : isBase
                        ? $"Stickney {Ref.WorkshopRate("stickney")} Base Labor ({refitCr} cr Refit / {WorkshopTariffReconstructMinor / 100L} cr Rebuild)"
                        : $"Port {mult / 1000.0:0.0}x Labor ({localRefit} cr Refit vs {refitCr * WorkshopMultiplierAt("stickney") / 1000L} cr Stickney)",
                CheckMarketCommand = "+market"
            };

            void Operation(string id, string label, long costMinor, int icSecs, string note) => plan.Operations.Add(new WorkshopLaborOperationRow
            {
                Id = id,
                Label = label,
                BaseCostMinor = (int)costMinor,
                BaseCostCr = costMinor / 100f,
                DurationIcSeconds = icSecs,
                DurationIcHours = icSecs / 3600f,
                Note = note
            });
            Operation("structural_point", "Structural Repair (per pt)", WorkshopTariffStructuralPtMinor, WorkshopTariffStructuralPtIcSecs, $"{3600 / WorkshopTariffStructuralPtIcSecs} structural points per IC hour, plus the metal of the design.");
            Operation("component_repair", "Component Repair", WorkshopTariffRepairCompMinor, WorkshopTariffRepairCompIcSecs, $"{TariffHours(WorkshopTariffRepairCompIcSecs)} of bay labor.");
            Operation("component_replace", "Component Replace / Bay Refit", WorkshopTariffReplaceCompMinor, WorkshopTariffReplaceCompIcSecs, $"{TariffHours(WorkshopTariffReplaceCompIcSecs)}; at the highest rate a port may ask it stays under {Ref.Credits(Ref.Constant("bay_max_fee_minor"))}.");
            Operation("reconstruct_section", "Section Shell Rebuild", WorkshopTariffReconstructMinor, WorkshopTariffReconstructIcSecs, $"{TariffHours(WorkshopTariffReconstructIcSecs)} to rebuild a destroyed section shell before restoring points.");
            Operation("rearm_round", "Ammunition Load / Rearm", WorkshopTariffAmmoRoundMinor, WorkshopTariffRearmIcSecs, $"For each round; a component takes {TariffHours(WorkshopTariffRearmIcSecs)}.");
            string Rate(int permille) => (permille / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "x";
            plan.AdvisoryNote = mult == 0
                ? NoWorkshopHere
                : $"Workshop tariff basis is {TariffHourCr} cr/IC-hr bay labor ({Rate(WorkshopTariffMinMultPermille)}-{Rate(WorkshopTariffMaxMultPermille)} operator range, {Ref.Credits(Ref.Constant("bay_max_fee_minor"))} refit fee cap): {string.Join(", ", plan.Operations.ConvertAll(op => $"{op.Label} {op.BaseCostCr.ToString("0.##", CultureInfo.InvariantCulture)} cr"))}. Stickney works at {Ref.WorkshopRate("stickney")} and Ceres at {Ref.WorkshopRate("ceres")}.";
            return plan;
        }

        // ── Wave QX: Malapert Relay Trunk Network Coverage Atlas ──

        public static RelayTrunkCoveragePlan BuildRelayTrunkCoverageAtlas(TacSimTradeAndShipState trade)
        {
            string localPortId = NormalizeCorridorHubId(!string.IsNullOrWhiteSpace(trade?.ActiveVenue) ? trade.ActiveVenue : trade?.ShipDockedPort);
            bool covered = HasFixedRelay(localPortId);
            int rooms = 0;
            foreach (var node in RelayNodes) rooms += node.Rooms;
            int bytesPerSec = TrunkUnitsPerSec * RelayBytesPerUnit;
            string speed = $"{TrunkUnitsPerSec} u/s = {bytesPerSec.ToString("N0", CultureInfo.InvariantCulture)} B/s";

            var plan = new RelayTrunkCoveragePlan
            {
                LocalPortId = localPortId,
                FixedTrunkPairCount = RelayTrunks.Count,
                FixedNodeCount = RelayNodes.Count,
                TotalCoveredRooms = rooms,
                TrunkUnitsPerIcSec = TrunkUnitsPerSec,
                TrunkBytesPerIcSec = bytesPerSec,
                BlankWorkUnits = RelayBlank.WorkUnits,
                PrivatePairWorkUnits = RelayPair.WorkUnits,
                IsLocalPortCovered = covered,
                Status = covered ? "covered_by_fixed_trunk" : localPortId.Length > 0 ? "dark_port_private_relay_needed" : "no_port",
                StatusLabel = covered
                    ? $"Fixed Malapert Trunk Live · {RelayTrunks.Count} Pairs / {rooms} Rooms ({speed})"
                    : localPortId.Length == 0 ? NoPortHere : "Dark Port (Zero Fixed Trunk) · Private Entangled Pair Required",
                AdvisoryNote = covered
                    ? $"Malapert Exchange runs {RelayTrunks.Count} hub-and-spoke trunk pairs from Luna ({string.Join(", ", RelayTrunks.Keys)}) at {speed} across {rooms} rooms — note Phobos covers both Stickney and Deimos. Titan, Isidis and the mining sites are dark and need a private relay pair ({RelayBlank.WorkUnits} WU blank + {RelayPair.WorkUnits} WU pair)."
                    : $"Ligeia Terminal (Titan), Isidis Concession (Mars) and the mining sites have no fixed Malapert trunk coverage. Manufacture a private entangled pair at Luna (relay_blank {RelayBlank.WorkUnits} WU: {RelayBlank.Alloys} alloys + {RelayBlank.Boards} board; private_pair {RelayPair.WorkUnits} WU: 1 blank + {RelayPair.Boards} boards) for instant outer-system links.",
                CheckRelayPairCommand = "+relaypair",
                CheckRelayFleetCommand = "+relayfleet",
                CheckChartCommand = "+chart"
            };

            string Covers(string node)
            {
                switch (node)
                {
                    case "phobos": return "Covers both Stickney Yards and Voltaire Anchorage on Deimos, and the Phobos Exchange.";
                    case "malapert": return "Central lunar hub of the fixed trunks; covers Aitken Highport and Malapert Exchange.";
                    case "ceres": return "Covers the concourse and authority rooms of Ceres Freeport.";
                    case "kirkwood": return "Covers Kirkwood Depot counter and relay rooms for mid-belt transit messages.";
                    case "mercury": return "Covers Mercury Relay counter and relay rooms.";
                    default: return string.Empty;
                }
            }
            foreach (var node in RelayNodes)
            {
                bool hub = node.Trunks.Count > 1;
                plan.Nodes.Add(new RelayTrunkNodeRow
                {
                    NodeId = node.Id,
                    Label = hub ? $"{node.Label} (Hub)" : node.Label,
                    CoveredRoomCount = node.Rooms,
                    TrunkPairId = hub ? null : node.Trunks[0],
                    CapacityUnitsPerSec = node.Trunks.Count * TrunkUnitsPerSec,
                    CoverageNote = Covers(node.Id)
                });
            }
            plan.Nodes.Sort((a, b) => a.CoveredRoomCount != b.CoveredRoomCount ? b.CoveredRoomCount.CompareTo(a.CoveredRoomCount) : string.CompareOrdinal(a.NodeId, b.NodeId));
            return plan;
        }

        // ── Wave QZ: 6-DOF Space RCS & Ordnance Magazine Budget Atlas ──

        public static SpaceRcsAndMagazinePlan BuildSpaceRcsAndMagazineAtlas(TacSimTradeAndShipState trade)
        {
            string activeHullClass = ShipUnitKeyOrDray(trade);
            var plan = new SpaceRcsAndMagazinePlan
            {
                ActiveHullClass = activeHullClass,
                HalcyonSpinalMag = Ref.Fit("halcyon", "spinal_rounds"),
                HalcyonTorpedoMag = Ref.Fit("halcyon", "torpedoes"),
                HalcyonPdRoundsTotal = Ref.Fit("halcyon", "pd_rounds"),
                DrayPTransAdvantageMmps = Ref.Fit("dray_p", "trans_mmps") - Ref.Fit("dray", "trans_mmps"),
                CheckShipCommand = "+ship",
                CheckMarketCommand = "+market"
            };

            SpaceRcsFitRow agile = null;
            void AddFit(string fit, string label)
            {
                int Of(string figure) => Ref.Fit(fit, figure);
                string guns = Of("spinal_rounds") > 0 ? $", {Of("torpedoes")} torps, {Of("spinal_rounds")} spinal ({Of("spinal_mps") / 1000} km/s)" : string.Empty;
                var row = new SpaceRcsFitRow
                {
                    FitId = fit,
                    Label = label,
                    Decoys = Of("decoys"),
                    TransMmpsPerFrame = Of("trans_mmps"),
                    ClosureMmpsPerFrame = Of("closure_mmps"),
                    AttitudeMdegPerFrame = Of("attitude_mdeg"),
                    RollMdegPerFrame = Of("roll_mdeg"),
                    KgPerPulseBatch = Of("kg_per_pulse"),
                    TorpedoMag = Of("torpedoes"),
                    SpinalMag = Of("spinal_rounds"),
                    PdRoundsTotal = Of("pd_rounds"),
                    FitNote = $"{Of("trans_mmps")} mm/s trans, {Of("attitude_mdeg")} mdeg/s att, {Of("kg_per_pulse")} kg/pulse; {Of("decoys")} decoys, {Of("pd_rounds").ToString("N0", CultureInfo.InvariantCulture)} PD rds{guns}."
                };
                plan.Fits.Add(row);
                if (agile == null || row.TransMmpsPerFrame > agile.TransMmpsPerFrame) agile = row;
            }
            AddFit("dray", "Dray Bulk Hauler");
            AddFit("dray_p", "Dray-P Prospector");
            AddFit("corvette", "Republic Customs Corvette");
            AddFit("corvette_interdictor", "Interdictor Picket");
            AddFit("raider_heavy", "Belt Raider");
            AddFit("halcyon", "Halcyon Cruiser");
            plan.SpaceFitCount = plan.Fits.Count;
            plan.MostAgileFitId = agile.FitId;

            var cur = plan.Fits.Find(f => activeHullClass == f.FitId) ?? plan.Fits.Find(f => activeHullClass.Contains(f.FitId)) ?? plan.Fits[0];
            plan.ActiveEntry = cur;
            plan.Status = cur.SpinalMag > 0 ? "warship_ordnance_fit" : "hauler_defense_fit";
            plan.StatusLabel = $"{cur.Label} · {cur.TransMmpsPerFrame} mm/s RCS · {cur.Decoys} Decoys / {cur.PdRoundsTotal} PD";
            plan.AdvisoryNote = $"{cur.Label}: {cur.FitNote} Fleet comparison: {agile.Label} leads agility ({agile.TransMmpsPerFrame} mm/s trans, {agile.AttitudeMdegPerFrame} mdeg/s att).";
            return plan;
        }
    }

    public sealed class ParsedWreckSalvageSite
    {
        public string WreckId = string.Empty;
        public string SiteId = string.Empty;
        public string EndpointId = string.Empty;
        public string SiteToken = string.Empty;
        public string ListLotsCommand = string.Empty;
    }

    public sealed class ParsedInvPoolCommodityRow
    {
        public string Commodity = string.Empty;
        public int HeldReservations;
    }

    public sealed class ParsedInvReservationRow
    {
        public string Commodity = string.Empty;
        public string Amount = string.Empty;
        public string ReservationHex = string.Empty;
        public string State = string.Empty;
    }

    public sealed class ParsedShipMindStatus
    {
        public string State = "unknown";
        public string MindName = string.Empty;
        public string HullName = string.Empty;
        public string LicenseId = string.Empty;
        public string CoreClass = string.Empty;
        public bool RefitBlocked;
        public string SummaryText = string.Empty;
    }

    public sealed class ParsedWreckAndLedgerDesk
    {
        public bool HasData;
        public string WreckTruncatedNotice = string.Empty;
        public string EndpointHeader = string.Empty;
        public string QuarantineReason = string.Empty;
        public string PoolNextAfter = string.Empty;
        public bool PoolEmpty;
        public string ReservationsHeader = string.Empty;
        public string ReservationsNextAfter = string.Empty;
        public bool ReservationsEmpty;
        public string LatestNotice = string.Empty;
        public ParsedShipMindStatus ShipMind { get; } = new ParsedShipMindStatus();
        public List<ParsedWreckSalvageSite> WreckSites { get; } = new List<ParsedWreckSalvageSite>();
        public List<ParsedInvPoolCommodityRow> PoolRows { get; } = new List<ParsedInvPoolCommodityRow>();
        public List<ParsedInvReservationRow> Reservations { get; } = new List<ParsedInvReservationRow>();
    }

    public sealed class ParsedRigPostureRow
    {
        public int Slot;
        public string Posture = string.Empty;
        public string Delivery = string.Empty;
        public string StatusText = string.Empty;
    }

    public sealed class ParsedRigLoanRow
    {
        public int Slot;
        public string GrantId = string.Empty;
        public string Capability = string.Empty;
        public bool Allowed;
        public bool Delegable;
        public string RawLine = string.Empty;
    }

    public sealed class ParsedPendingRigLoanOffer
    {
        public int Slot;
        public string AcceptCommand = string.Empty;
        public string Text = string.Empty;
    }

    public sealed class ParsedRigCabConsole
    {
        public int Slot;
        public string Station = string.Empty;
        public string UnitId = string.Empty;
        public string FocusCommand = string.Empty;
        public string HandoffCommand = string.Empty;
    }

    public sealed class ParsedShipCaptiveRow
    {
        public string Name = string.Empty;
        public string Id = string.Empty;
        public string Carrier = string.Empty;
        public string Condition = string.Empty;
        public int HoursHeld;
        public string ReleaseCommand = string.Empty;
    }

    public sealed class ParsedAutonomyAndCaptivesDesk
    {
        public bool HasData;
        public string ShipUnitName = string.Empty;
        public string ShipPosture = string.Empty;
        public string ShipPostureStatusText = string.Empty;
        public ParsedPendingRigLoanOffer PendingLoanOffer;
        public ParsedRigCabConsole ActiveCabConsole;
        public string BayAccessNotice = string.Empty;
        public bool CaptivesEmpty;
        public string LatestNotice = string.Empty;
        public List<ParsedRigPostureRow> RigPostures { get; } = new List<ParsedRigPostureRow>();
        public List<ParsedRigLoanRow> RigLoans { get; } = new List<ParsedRigLoanRow>();
        public List<ParsedShipCaptiveRow> Captives { get; } = new List<ParsedShipCaptiveRow>();
    }

    public sealed class ParsedStationBilletRow
    {
        public string UnitLabel = string.Empty;
        public string Station = string.Empty;
        public string Role = string.Empty;
        public bool Focused;
        public string FocusCommand = string.Empty;
        public string ReleaseCommand = string.Empty;
        public string CancelCommand = string.Empty;
    }

    public sealed class ParsedStationDesk
    {
        public bool HasData;
        public bool BilletsEmpty;
        public string DrivingStatusText = string.Empty;
        /// <summary>The unit of the station the player drives. A crew member's seat is left with `+seat/leave`, so it has none.</summary>
        public string DrivingUnit = string.Empty;
        public string DrivingStation = string.Empty;
        public string LatestNotice = string.Empty;
        public List<ParsedStationBilletRow> Billets { get; } = new List<ParsedStationBilletRow>();
    }

    public sealed class ParsedCarrierJourneyRow
    {
        public string Id = string.Empty;
        public string Carrier = string.Empty;
        public string RouteId = string.Empty;
        public string State = string.Empty;
        public int Cursor;
        public int TotalLegs;
        public string ShowCommand = string.Empty;
    }

    public sealed class ParsedCarrierJourneyLeg
    {
        public int Index;
        public bool Completed;
        public string Place = string.Empty;
        public int Secs;
        public string DueIc = string.Empty;
    }

    public sealed class ParsedCarrierJourneyDetail
    {
        public bool IsPlanned;
        public string Id = string.Empty;
        public string Carrier = string.Empty;
        public string RouteId = string.Empty;
        public string State = string.Empty;
        public int Cursor;
        public int TotalLegs;
        public string Destination = string.Empty;
        public string Anomaly = string.Empty;
        public string CommitDepartCommand = string.Empty;
        public List<ParsedCarrierJourneyLeg> Legs { get; } = new List<ParsedCarrierJourneyLeg>();
    }

    public sealed class ParsedJourneyDesk
    {
        public bool HasData;
        public bool JourneysEmpty;
        public ParsedCarrierJourneyDetail JourneyDetail;
        public string LatestNotice = string.Empty;
        public List<ParsedCarrierJourneyRow> Journeys { get; } = new List<ParsedCarrierJourneyRow>();
    }

    public sealed class ParsedCampaignOperationRow
    {
        public string Id = string.Empty;
        public string DeclaredBy = string.Empty;
        public string WindowOpen = string.Empty;
        public string WindowClose = string.Empty;
        public string NoticeAt = string.Empty;
        public bool NoticeOnly;
        public string State = string.Empty;
        public string Objective = string.Empty;
        public string ParticipantsText = string.Empty;
        public string LegalTargetsText = string.Empty;
        public int? StakesCount;
        public string BondText = string.Empty;
        public string ResolvingText = string.Empty;
        public string ShowFullCommand = string.Empty;
        public string ActivateCommand = string.Empty;
        public string ConcedeCommand = string.Empty;
    }

    public sealed class ParsedCampaignForcesAndOpsDesk
    {
        public bool HasData;
        public bool OperationsEmpty;
        public string LatestDeclaredOpId = string.Empty;
        public string LatestNotice = string.Empty;
        public List<ParsedCampaignOperationRow> Operations { get; } = new List<ParsedCampaignOperationRow>();
    }

    public sealed class RefiningChainDef
    {
        public readonly string Id;
        public readonly string Label;
        public readonly (string Good, int Qty)[] Inputs;
        public readonly string OutputGood;
        public readonly int OutputQty;
        public readonly int WorkUnits;

        public RefiningChainDef(string id, string label, (string Good, int Qty)[] inputs, string outputGood, int outputQty, int workUnits)
        {
            Id = id;
            Label = label;
            Inputs = inputs;
            OutputGood = outputGood;
            OutputQty = outputQty;
            WorkUnits = workUnits;
        }
    }

    public sealed class RefiningMarginRow
    {
        public string RecipeId = string.Empty;
        public string Label = string.Empty;
        public string InputsSummary = string.Empty;
        public string OutputSummary = string.Empty;
        public int WorkUnits;
        public int StowedBatches;
        public long? SellRawValueMinor;
        public long? BuyInputCostMinor;
        public long? OutputValueMinor;
        public string BestOutputPort = string.Empty;
        public long? SmeltVsRawDeltaMinor;
        public long? BuyAndSmeltDeltaMinor;
        public long? ValuePerWorkUnitMinor;
        public string Verdict = "no_quote";
        public int RecommendedBatches = 1;
        public string QuoteCommand = string.Empty;
    }

    public sealed class CorridorTradeOpportunity
    {
        public string GoodId = string.Empty;
        public string ItemLabel = string.Empty;
        public string OriginPort = string.Empty;
        public string DestPortId = string.Empty;
        public string DestPortName = string.Empty;
        public string CorridorId = string.Empty;
        public string RiskTier = "low";
        public string HazardHint = string.Empty;
        public long LocalAskMinor;
        public long RemoteBidMinor;
        public long UnitMarginMinor;
        public int RecommendedQty;
        public long TripProfitMinor;
        public int RoiPct;
        public string InspectCorridorCommand = string.Empty;
        public string PlotRouteCommand = string.Empty;
    }

    public sealed class OreHaulPipelineRow
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string SourceGood = string.Empty;
        public int StowedQty;
        public int EvaluatedQty;
        public bool IsPreview;
        public long? SellRawValueMinor;
        public string Stage1RecipeId = string.Empty;
        public string Stage1Label = string.Empty;
        public int Stage1Batches;
        public string Stage1OutputGood = string.Empty;
        public int Stage1OutputQty;
        public int Stage1WorkUnits;
        public long? Stage1ValueMinor;
        public long? Stage1DeltaVsRawMinor;
        public int Stage1MassSavedTonnes;
        public int Stage1VolumeSavedLiters;
        public string Stage1QuoteCommand = string.Empty;
        public string Stage2RecipeId = string.Empty;
        public string Stage2Label = string.Empty;
        public int Stage2Batches;
        public string Stage2OutputGood = string.Empty;
        public int Stage2OutputQty;
        public int Stage2TotalWorkUnits;
        public string Stage2AuxInputNote = string.Empty;
        public long? Stage2ValueMinor;
        public long? Stage2DeltaVsRawMinor;
        public int Stage2MassSavedTonnes;
        public int Stage2VolumeSavedLiters;
        public string Stage2QuoteCommand = string.Empty;
        public string BestStage = "no_quote";
        public string BestStageLabel = "No Quote";
    }

    public sealed class ParsedRecipeBomIngredient
    {
        public string GoodId = string.Empty;
        public int QtyPerBatch;
    }

    public sealed class RecipeProcurementIngredient
    {
        public string GoodId = string.Empty;
        public int RequiredQty;
        public int StowedQty;
        public int ShortfallQty;
        public ulong? BestAskListingId;
        public int LocalAvailableQty;
        public bool FullySuppliedLocally;
        public long? EstimatedBuyCostMinor;
        public int QuoteShortfallQty;
        public string MarketQuoteCommand = string.Empty;
    }

    public sealed class RecipeProcurementPlan
    {
        public string RecipeId = string.Empty;
        public string Label = string.Empty;
        public TacSimEconomyParsers.IndustryCatalogCategory Category;
        public bool IsYard;
        public bool HeavyYardOnly;
        public int Batches = 1;
        public int TotalWorkUnits;
        public string OutputSummary = string.Empty;
        public int TotalRequiredUnits;
        public int TotalCoveredUnits;
        public int ReadinessPct;
        public bool AllStowed;
        /// <summary>What the readiness and the cost leave out.</summary>
        public string LeavesOut => IsYard ? TacSimEconomyParsers.BulkMaterialsOnly : TacSimEconomyParsers.BeforeWorksFee;
        public bool AllLocallyBuyable;
        /// <summary>What the exchange here has of the shortfall, and where the rest of its price is from. Empty when it has it all.</summary>
        public string SoldHere = string.Empty;
        public long? EstimatedShortfallCostMinor;
        public long CreditsMinor;
        public bool Affordable;
        public long CreditShortfallMinor;
        public string QuoteRecipeCommand = string.Empty;
        public List<RecipeProcurementIngredient> Ingredients { get; } = new List<RecipeProcurementIngredient>();
    }

    public sealed class RoundTripCircuitLeg
    {
        public string GoodId = string.Empty;
        public string ItemLabel = string.Empty;
        public string BuyPortName = string.Empty;
        public string SellPortName = string.Empty;
        public long BuyUnitMinor;
        public long SellUnitMinor;
        public long UnitMarginMinor;
        public int RecommendedQty;
        public string LimitReason = "book";
        public int VolumePerUnitL;
        public long LegGrossProfitMinor;
        public ulong? BuyListingId;
        public string MarketQuoteCommand = string.Empty;
    }

    public sealed class RoundTripCircuitRow
    {
        public string Id = string.Empty;
        public string OriginPortId = string.Empty;
        public string OriginPortName = string.Empty;
        public string DestPortId = string.Empty;
        public string DestPortName = string.Empty;
        public string CorridorId = string.Empty;
        public string RiskTier = "low";
        public string HazardHint = string.Empty;
        public RoundTripCircuitLeg Outbound = new RoundTripCircuitLeg();
        public RoundTripCircuitLeg Backhaul;
        public long GrossLoopProfitMinor;
        public int CoopSharePermille;
        public long CoopShareDeductionMinor;
        public string PlotRouteCommand = string.Empty;
        public string InspectCorridorCommand = string.Empty;
    }

    public sealed class CoopBuyoutForecast
    {
        public bool HasCharter;
        public string CharterStatus = "none";
        public string CharterStatusLabel = "No Charter";
        public string HullName = string.Empty;
        public string Mark = string.Empty;
        public int SharePermille;
        public long BuyoutMinor;
        public long AvailableCashMinor;
        public long RemainingShortfallMinor;
        public int ProgressPct;
        public bool ReadyForBuyout;
        public string StatementCommand = "+coop/statement";
        public string BuyoutCommand = string.Empty;
    }

    public sealed class ShippedRefitPartDef
    {
        public readonly string PartId;
        public readonly string ShortSlug;
        public readonly string Label;
        public readonly string Category;
        public readonly string WorksRecipeId;
        public readonly int MassKg;
        public readonly int VolumeL;
        public readonly long ReferenceMinor;

        public ShippedRefitPartDef(
            string partId,
            string shortSlug,
            string label,
            string category,
            string worksRecipeId,
            int massKg,
            int volumeL,
            long referenceMinor)
        {
            PartId = partId;
            ShortSlug = shortSlug;
            Label = label;
            Category = category;
            WorksRecipeId = worksRecipeId;
            MassKg = massKg;
            VolumeL = volumeL;
            ReferenceMinor = referenceMinor;
        }
    }

    public sealed class BayRefitPartRow
    {
        public string PartId = string.Empty;
        public string Label = string.Empty;
        public string Category = string.Empty;
        public int MassKg;
        public int VolumeL;
        public long ReferenceMinor;
        public int StowedQty;
        public bool NeededByCurrentBay;
        public string MatchingBaySlot = string.Empty;
        public ulong? LocalAskListingId;
        public long? LocalAskUnitMinor;
        public int LocalAskQty;
        public string WorksRecipeId = string.Empty;
        public int WorksWorkUnits;
        public int WorksBomReadinessPct;
        public long? WorksEstimatedCostMinor;
        public string Verdict = "unquoted";
        public string VerdictLabel = "Check Works";
        public string MarketQuoteCommand = string.Empty;
        public string WorksQuoteCommand = string.Empty;
    }

    public sealed class ShippedMiningOreDef
    {
        public readonly string OreGood;
        public readonly string Label;
        public readonly int VolumeLPerTonne;
        public readonly long ReferenceMinor;
        public readonly string RefineRecipeId;
        public readonly int RefineInQty;
        public readonly string RefineOutGood;
        public readonly int RefineOutQty;

        public ShippedMiningOreDef(
            string oreGood,
            string label,
            int volumeLPerTonne,
            long referenceMinor,
            string refineRecipeId,
            int refineInQty,
            string refineOutGood,
            int refineOutQty)
        {
            OreGood = oreGood;
            Label = label;
            VolumeLPerTonne = volumeLPerTonne;
            ReferenceMinor = referenceMinor;
            RefineRecipeId = refineRecipeId;
            RefineInQty = refineInQty;
            RefineOutGood = refineOutGood;
            RefineOutQty = refineOutQty;
        }
    }

    public sealed class MiningOreYieldRow
    {
        public string OreGood = string.Empty;
        public string Label = string.Empty;
        public int VolumeLPerTonne;
        public long LiveBidUnitMinor;
        public bool IsLiveQuote;
        public string BestBuyerPort = string.Empty;
        public int MaxFullHoldTonnes;
        public long FullHoldRawValueMinor;
        /// <summary>What the refined hold sells for, before the works fee.</summary>
        public long? FullHoldRefinedValueMinor;
        public int StowedTonnes;
        public long StowedRawValueMinor;
        public string WorksQuoteCommand = string.Empty;
    }

    public sealed class MiningClaimUrgencySummary
    {
        public int TotalClaims;
        public int RenewalReadyCount;
        public int WorkFloorRemainingTonnes;
        public string TopClaimSite = string.Empty;
        public string TopClaimBlock = string.Empty;
        public int TopClaimWorkedPct;
        public string TopClaimPlotCommand = string.Empty;
        public string TopClaimRenewCommand = string.Empty;
    }

    public sealed class MiningYieldAdvisorPlan
    {
        public string BestOreGood = string.Empty;
        public string BestOreLabel = string.Empty;
        public long BestFullHoldRevenueMinor;
        public long TotalStowedOreValueMinor;
        public string RefreshClaimsCommand = "+claim/list";
        public MiningClaimUrgencySummary ClaimsUrgency { get; } = new MiningClaimUrgencySummary();
        public List<MiningOreYieldRow> Ores { get; } = new List<MiningOreYieldRow>();
    }

    public sealed class ShippedMunitionDef
    {
        public readonly string GoodId;
        public readonly string Label;
        public readonly string LedgerUnit;
        public readonly int RoundsPerUnit;
        public readonly int MassKg;
        public readonly int VolumeL;
        public readonly long ReferenceMinor;
        public readonly string WorksRecipeId;
        public readonly int WorksOutputUnits;

        public ShippedMunitionDef(
            string goodId,
            string label,
            string ledgerUnit,
            int roundsPerUnit,
            int massKg,
            int volumeL,
            long referenceMinor,
            string worksRecipeId,
            int worksOutputUnits)
        {
            GoodId = goodId;
            Label = label;
            LedgerUnit = ledgerUnit;
            RoundsPerUnit = roundsPerUnit;
            MassKg = massKg;
            VolumeL = volumeL;
            ReferenceMinor = referenceMinor;
            WorksRecipeId = worksRecipeId;
            WorksOutputUnits = worksOutputUnits;
        }
    }

    public sealed class MunitionsRestockRow
    {
        public string GoodId = string.Empty;
        public string Label = string.Empty;
        public string LedgerUnit = string.Empty;
        public int RoundsPerUnit;
        public int MissingRoundsInBay;
        public int UnitsNeededForBay;
        public int StowedUnits;
        public int ShortfallUnits;
        public ulong? LocalAskListingId;
        public long? LocalAskUnitMinor;
        public int LocalAskQty;
        public long BuyShortfallCostMinor;
        public string WorksRecipeId = string.Empty;
        public int WorksBatchesNeeded;
        public int WorksOutputUnitsTotal;
        public int WorksWorkUnits;
        public int WorksBomReadinessPct;
        public long? WorksEstimatedCostMinor;
        public string Verdict = "unquoted";
        public string VerdictLabel = "Check Works";
        public string MarketQuoteCommand = string.Empty;
        public string WorksQuoteCommand = string.Empty;
    }

    public sealed class MunitionsRestockPlan
    {
        public int TotalShortfallUnits;
        public long TotalEstimatedBuyCostMinor;
        public List<MunitionsRestockRow> Rows { get; } = new List<MunitionsRestockRow>();
    }

    public sealed class CargoLiquidationRow
    {
        public string GoodId = string.Empty;
        public string Label = string.Empty;
        public int HoldQty;
        public int LockerQty;
        public int TotalQty;
        public ulong? LocalBidListingId;
        public long? LocalBidUnitMinor;
        public int LocalBidQty;
        /// <summary>What SellLocalCommand sells: from the hold, into the best bid.</summary>
        public int LocalSellQty;
        public long LocalValueMinor;
        /// <summary>Units, hold and locker together, that no bid at this port wants.</summary>
        public int LocalUnsoldQty;
        public string RemoteBestPortId = string.Empty;
        public string RemoteBestPortName = string.Empty;
        public long? RemoteBestBidMinor;
        public long? RemoteValueMinor;
        /// <summary>Units that the best other port does not want at its best price.</summary>
        public int RemoteUnsoldQty;
        public long? HaulUpliftMinor;
        public string CorridorRiskTier = "low";
        public string CorridorHazardHint = string.Empty;
        public string RefineRecipeId = string.Empty;
        public int RefineBatches;
        /// <summary>What the refined goods sell for, before the works fee: no part of the best strategy.</summary>
        public long? RefinedValueMinor;
        public string BestAction = "hold_no_bid";
        public string BestActionLabel = "No Local Bid";
        public long BestValueMinor;
        public string SellLocalCommand = string.Empty;
        /// <summary>What SellLockerCommand sells: from the locker, into a player's own bid.</summary>
        public int LockerSellQty;
        public string SellLockerCommand = string.Empty;
        /// <summary>What LoadLockerCommand moves to the hold, to sell it from there into a port house's bid.</summary>
        public int LoadLockerQty;
        public string LoadLockerCommand = string.Empty;
        public string PlotHaulCommand = string.Empty;
        public string RefineQuoteCommand = string.Empty;
    }

    public sealed class CargoLiquidationPlan
    {
        public long TotalLocalValueMinor;
        public long TotalBestStrategyValueMinor;
        public long TotalUnrealizedUpliftMinor;
        public List<CargoLiquidationRow> Rows { get; } = new List<CargoLiquidationRow>();
    }

    public sealed class LockerEconomicsAdvisor
    {
        public bool IsOpen;
        public long MassKg;
        public long MassLimitKg;
        public long VolumeL;
        public long VolumeLimitL;
        public int UtilizationPct;
        public string BindingConstraint = "Mass";
        public int StartedTonnes;
        public long DailyRentMinor;
        public long ArrearsMinor;
        public long TotalLockerValueMinor;
        public long LockerUnrealizedUpliftMinor;
        public int MonthlyRentDragPct;
        public int? BreakEvenHoldDays;
        public string Status = "closed";
        public string StatusLabel = "No Locker";
        public string AdvisoryNote = string.Empty;
        public string CheckLockerCommand = "+locker";
        public string OpenLockerCommand = string.Empty;
        public string CheckDebtsCommand = string.Empty;
    }

    public sealed class MarketMakerSpreadRow
    {
        public string GoodId = string.Empty;
        public string Label = string.Empty;
        public long BestLocalBidMinor;
        public long LowestLocalAskMinor;
        public int LocalBidDepthQty;
        public int LocalAskDepthQty;
        public long SpreadMinor;
        public int SpreadPct;
        public long SuggestedBidMinor;
        public long SuggestedAskMinor;
        public string SuggestedBidCrText = string.Empty;
        public string SuggestedAskCrText = string.Empty;
        public long NetFlipMarginMinor;
        public int NetFlipRoiPct;
        public int StowedQty;
        public int RecommendedBidQty;
        public long EstFlipProfitMinor;
        public string Tier = "tight";
        public string TierLabel = "Tight Spread";
        public string DepthCommand = string.Empty;
        public string HistoryCommand = string.Empty;
    }

    public sealed class VoyagePreflightChecklist
    {
        public string OriginPortId = string.Empty;
        public string DestPortId = string.Empty;
        public string DestPortName = string.Empty;
        public int HavePropellantTonnes;
        public int MaxPropellantTonnes;
        public int HaveProvisionsDays;
        public int MaxProvisionsDays;
        public bool HullDamaged;
        public bool OrdnanceShort;
        public string Status = "plan_required";
        public string StatusLabel = "Run +ship/plan";
        public string AdvisoryNote = string.Empty;
        public string PlotRouteCommand = string.Empty;
    }

    public sealed class DebtPaydownItem
    {
        public string Id = string.Empty;
        public string Creditor = string.Empty;
        public string AmountText = string.Empty;
        public long AmountMinor;
        public bool Delinquent;
        public bool AffordableNow;
        public string PayCommand = string.Empty;
    }

    public sealed class DebtSolvencyPlan
    {
        public int DebtCount;
        public int DelinquentCount;
        public long TotalDebtMinor;
        public long DelinquentTotalMinor;
        public long LockerArrearsMinor;
        public long TotalObligationsMinor;
        public long CreditsMinor;
        public bool CanClearDelinquentNow;
        public bool CanClearAllNow;
        public long ShortfallToDebtFreeMinor;
        public long PostClearanceCashMinor;
        public string Status = "debt_free";
        public string StatusLabel = "Debt Free";
        public DebtPaydownItem PriorityDebt;
        public string RefreshDebtsCommand = "+debts";
        public List<DebtPaydownItem> OrderedDebts { get; } = new List<DebtPaydownItem>();
    }

    public sealed class CargoMixAllocationRow
    {
        public string GoodId = string.Empty;
        public string Label = string.Empty;
        public int AllocatedQty;
        public long UnitAskMinor;
        public long UnitRemoteBidMinor;
        public long UnitMarginMinor;
        public long MassUsedKg;
        public long VolumeUsedL;
        public long SpendMinor;
        public long ExpectedProfitMinor;
        public ulong? AskListingId;
        public string MarketQuoteCommand = string.Empty;
    }

    public sealed class OptimalCargoMixPlan
    {
        public string OriginPortId = string.Empty;
        public string DestPortId = string.Empty;
        public string DestPortName = string.Empty;
        public long FreeMassKg;
        public long FreeVolumeL;
        public long AvailableCreditsMinor;
        public long UsedMassKg;
        public long UsedVolumeL;
        public int MassUtilizationPct;
        public int VolumeUtilizationPct;
        public long TotalSpendMinor;
        public long TotalExpectedProfitMinor;
        public long SingleGoodBestProfitMinor;
        public long MixProfitBonusMinor;
        public string PlotRouteCommand = string.Empty;
        public List<CargoMixAllocationRow> Allocations { get; } = new List<CargoMixAllocationRow>();
    }

    public sealed class JobAndTradeStackPlan
    {
        public string DestPortId = string.Empty;
        public string DestPortName = string.Empty;
        public int MatchedJobCount;
        public long GuaranteedJobPayMinor;
        public long ReservedJobMassKg;
        public long ReservedJobBondMinor;
        public long SpeculativeCargoProfitMinor;
        public long CombinedVoyageGrossMinor;
        public OptimalCargoMixPlan RemainingCargoMix = new OptimalCargoMixPlan();
        internal List<TacSimJobFacts> StackedJobs { get; } = new List<TacSimJobFacts>();
    }

    public sealed class TriangleTradeLoopRow
    {
        public string Id = string.Empty;
        public string OriginPortId = string.Empty;
        public string OriginPortName = string.Empty;
        public string PortBId = string.Empty;
        public string PortBName = string.Empty;
        public string PortCId = string.Empty;
        public string PortCName = string.Empty;
        public string RouteLabel = string.Empty;
        public RoundTripCircuitLeg Leg1;
        public RoundTripCircuitLeg Leg2;
        public RoundTripCircuitLeg Leg3;
        public int LoadedLegsCount;
        public long GrossLoopProfitMinor;
        public int CoopSharePermille;
        public long CoopShareDeductionMinor;
        public string Leg1QuoteCommand = string.Empty;
        public string Leg1PlotCommand = string.Empty;
        public string Leg1CorridorRulesCommand = string.Empty;
    }

    public sealed class HistoryQuickScanGood
    {
        public string GoodId = string.Empty;
        public string Label = string.Empty;
        public string HistoryCommand = string.Empty;
    }

    public sealed class HistoryPriceSignalPlan
    {
        public bool HasHistory;
        public string GoodId = string.Empty;
        public string GoodLabel = string.Empty;
        public int SampledWeeks;
        public long? AskAvgMinor;
        public long? BidAvgMinor;
        public long? LiveAskMinor;
        public long? LiveBidMinor;
        public int? LiveAskVsAvgPct;
        public int? LiveBidVsAvgPct;
        public int? AskBandPositionPct;
        public int StowedQty;
        public string Verdict = "no_history";
        public string VerdictLabel = "Load History";
        public string AdvisoryNote = string.Empty;
        public int RecommendedBuyQty;
        public string BuyDipQuoteCommand = string.Empty;
        public int RecommendedSellQty;
        public string SellPeakCommand = string.Empty;
        /// <summary>The locker's part of the same bid, when it is a player's own.</summary>
        public int LockerSellQty;
        public string SellLockerCommand = string.Empty;
        /// <summary>The locker's part of a port house's bid, which buys from the hold only.</summary>
        public int LoadLockerQty;
        public string LoadLockerCommand = string.Empty;
        public string DepthCommand = string.Empty;
        public string RefreshHistoryCommand = string.Empty;
        public List<HistoryQuickScanGood> QuickScanGoods { get; } = new List<HistoryQuickScanGood>();
    }

    public sealed class CrewPayrollBurnPlan
    {
        public int CrewCount;
        public int ActivePassengerCount;
        public int ReadyToBoardPassengerCount;
        public int TotalSoulsAboard = 1;
        public long DailyCrewWageMinor;
        public long DailyProvisionsCostMinor;
        public long DailyOperatingBurnMinor;
        public long PendingPassengerFareMinor;
        public int HaveProvisionsDays;
        public int ProvisionsRunwayDays;
        public int? CashRunwayDays;
        public string Status = "solo";
        public string StatusLabel = "Solo Ops";
        public string AdvisoryNote = string.Empty;
        internal TacSimBayAct InviteNextPassenger;
        public string TopUpProvisionsCommand = string.Empty;
        public int MissingProvisionsDays;
    }

    public sealed class MiningRigOreCycleRow
    {
        public string OreGood = string.Empty;
        public string Label = string.Empty;
        public int VolumeLPerTonne;
        public int RigHopperTonnes;
        public string HopperConstraint = "mass";
        public string HopperConstraintLabel = string.Empty;
        public long LiveBidUnitMinor;
        public bool IsLiveQuote;
        public long RigTripRevenueMinor;
        public int CarrierCapacityTonnes;
        public int TripsToFillCarrier;
        public long CarrierFillRevenueMinor;
    }

    public sealed class MiningRigCyclePlannerPlan
    {
        public int CarrierFreeMassTonnes;
        public long CarrierFreeVolumeL;
        public int TrackedRigCount;
        public int JammedRigCount;
        public int ActiveRigLoanCount;
        public string PendingLoanOfferCommand = string.Empty;
        public string BestOreGood = string.Empty;
        public string BestOreLabel = string.Empty;
        public long BestRigTripRevenueMinor;
        public string BayAccessOutCommand = "+tv/bay out";
        public string RefreshClaimsCommand = "+claim/list";
        public List<MiningRigOreCycleRow> Ores { get; } = new List<MiningRigOreCycleRow>();
    }

    public sealed class PersonalListingAuditRow
    {
        public string ListingId = string.Empty;
        public string Side = "ask";
        public string GoodId = string.Empty;
        public string ItemName = string.Empty;
        public int Quantity = 1;
        public long UnitPriceMinor;
        public long TotalExposureMinor;
        public long? BestCompetitorMinor;
        public long GapMinor;
        public long? SuggestedPriceMinor;
        public string Status = "competitive";
        public string StatusLabel = "Top of Book";
        public string WithdrawCommand = string.Empty;
        public string DepthCommand = string.Empty;
    }

    public sealed class PersonalOrderBookAdvisorPlan
    {
        public int ListingCount;
        public int UndercutCount;
        /// <summary>Listings at a port whose board is not the one read here.</summary>
        public int NotComparedCount;
        public int OpenQuoteCount;
        public long TotalAskInventoryMinor;
        public long TotalEscrowedBidMinor;
        public string SlotSummary = string.Empty;
        public string RefreshMineCommand = "+market/mine";
        public string RefreshOrdersCommand = "+market/orders";
        public List<PersonalListingAuditRow> Rows { get; } = new List<PersonalListingAuditRow>();
    }

    public sealed class FieldRepairBalePlan
    {
        public bool HasBale;
        /// <summary>What is left in her bale, and what the workshop pays for it, in the words of the game. Plain text.</summary>
        public string BaleText = string.Empty;
        public int StowedAlloysTonnes;
        public int StowedPartsTonnes;
        public int MissingAlloysTonnes;
        public int MissingPartsTonnes;
        public string Status = "ready";
        public string StatusLabel = "Spares Ready";
        public string AdvisoryNote = string.Empty;
        public string QuoteAlloysCommand = string.Empty;
        public string QuotePartsCommand = string.Empty;
        public string CraftAlloysCommand = "+works/quote structural_alloys 1";
        public string CraftPartsCommand = "+works/quote fittings 1";
    }

    public sealed class TreasuryLiquidityAdvisorPlan
    {
        public int AccountCount;
        public long TotalTreasuryBalanceMinor;
        public int ActiveHoldCount;
        public long TotalHeldCapitalMinor;
        public long FreeLiquidCapitalMinor;
        public int ActionableApprovalCount;
        public int DelinquentObligationCount;
        public int OpenContractCount;
        public string Status = "empty";
        public string StatusLabel = "Load Treasury";
        public string AdvisoryNote = string.Empty;
        public string PriorityActionLabel = string.Empty;
        public string PriorityActionCommand = string.Empty;
        public bool PriorityRequiresConfirm;
        public string RefreshAccountsCommand = "@account/list";
        public string RefreshApprovalsCommand = "@econ/approvals";
        public string RefreshObligationsCommand = "@obligation/list";
    }

    public sealed class WreckRecoverySiteSummary
    {
        public string WreckId = string.Empty;
        public string SiteId = string.Empty;
        public string EndpointId = string.Empty;
        public string ListLotsCommand = string.Empty;
    }

    public sealed class WreckRecoveryLogisticsPlan
    {
        public int WreckSiteCount;
        public int ActivePoolCount;
        public int HeldReservationCount;
        public bool Quarantined;
        public string QuarantineReason = string.Empty;
        public string RecommendedDestEndpointId = string.Empty;
        public string Status = "idle";
        public string StatusLabel = "No Wrecks Tracked";
        public string AdvisoryNote = string.Empty;
        public string RefreshWrecksCommand = "@salvage/status";
        public string RefreshVaultsCommand = "@vault/list";
        public string InspectDestPoolCommand = string.Empty;
        public string TopWreckListLotsCommand = string.Empty;
        public List<WreckRecoverySiteSummary> Sites { get; } = new List<WreckRecoverySiteSummary>();
    }

    public sealed class HullVariantRefitAdvisorPlan
    {
        public string CurrentVariant = "unknown";
        public bool AllDrydockChecksGreen;
        public int PassedCheckCount;
        public int TotalCheckCount;
        public long BestMiningHoldRevenueMinor;
        public string RecommendationLabel = "Not Compared";
        public string AdvisoryNote = string.Empty;
        public bool CanRefitProspector;
        public bool CanRefitStandard;
        public string RefitProspectorCommand = string.Empty;
        public string RefitStandardCommand = string.Empty;
        public List<string> FailedCheckLabels { get; } = new List<string>();
    }

    public sealed class CarrierJourneyAdvisorPlan
    {
        public int ActiveJourneyCount;
        public bool HasPlannedJourney;
        public bool HasAnomaly;
        public string AnomalyText = string.Empty;
        public string CurrentCarrier = string.Empty;
        public string RouteId = string.Empty;
        public string Destination = string.Empty;
        public int CursorLeg;
        public int TotalLegs;
        public int RemainingLegs;
        public int RemainingTransitSeconds;
        public string Status = "idle";
        public string StatusLabel = "No Active Journey";
        public string AdvisoryNote = string.Empty;
        public string RefreshJourneysCommand = "@journey";
        public string ShowTopJourneyCommand = string.Empty;
        public string CommitDepartCommand = string.Empty;
    }

    public sealed class ParsedFleetAssetRow
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Owner = string.Empty;
        public string Lifecycle = string.Empty;
        public bool Frozen;
        public string ShowCommand = string.Empty;
        public string UnassignCommand = string.Empty;
    }

    public sealed class ParsedFleetAssetDetail
    {
        public string Id = string.Empty;
        public string TitleOwner = string.Empty;
        public string Lifecycle = string.Empty;
        public string AssignmentText = "Unassigned";
        public int EncumbranceCount;
        public string StolenText = string.Empty;
    }

    public sealed class ParsedFleetVaultRow
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Owner = string.Empty;
        public string Status = string.Empty;
        public bool IsActive;
        public string ShowCommand = string.Empty;
        public string CloseCommand = string.Empty;
    }

    public sealed class ParsedFleetVaultHeldObject
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string WithdrawCommand = string.Empty;
        public string WithdrawHereCommand = string.Empty;
    }

    public sealed class ParsedFleetVaultDetail
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Owner = string.Empty;
        public string Status = string.Empty;
        public string BackingText = string.Empty;
        public bool IsEmpty;
        public List<ParsedFleetVaultHeldObject> HeldObjects { get; } = new List<ParsedFleetVaultHeldObject>();
    }

    public sealed class ParsedUnitGrantRow
    {
        public string Id = string.Empty;
        public string Grantor = string.Empty;
        public string GranteeLabel = string.Empty;
        public string Capability = string.Empty;
        public string ScopeLabel = string.Empty;
        public bool Delegable;
        public bool ReturnOnly;
        public long? ValidUntil;
        public string Status = string.Empty;
        public bool IsActive;
        public string RevokeCommand = string.Empty;
    }

    public sealed class ParsedFleetCustodyDesk
    {
        public bool HasData;
        /// <summary>Whether the asset list is among the lines. No row then means no asset.</summary>
        public bool AssetsRead;
        public string AssetsNextAfter = string.Empty;
        public string GrantsNextAfter = string.Empty;
        public string PermissionCheckNotice = string.Empty;
        public string LatestNotice = string.Empty;
        public ParsedFleetAssetDetail AssetDetail;
        public ParsedFleetVaultDetail VaultDetail;
        public List<ParsedFleetAssetRow> Assets { get; } = new List<ParsedFleetAssetRow>();
        public List<ParsedFleetVaultRow> Vaults { get; } = new List<ParsedFleetVaultRow>();
        public List<ParsedUnitGrantRow> UnitGrants { get; } = new List<ParsedUnitGrantRow>();
    }

    public sealed class ParsedTreasuryAccountRow
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Instrument = string.Empty;
        public string BalanceText = string.Empty;
        public string Status = string.Empty;
        public bool HasApprovalRule;
        public string ShowCommand = string.Empty;
        public string HistoryCommand = string.Empty;
        public string HoldsCommand = string.Empty;
    }

    public sealed class ParsedTreasuryApprovalRow
    {
        public string Id = string.Empty;
        public string Requester = string.Empty;
        public int ApprovalCount;
        public string AccountsText = string.Empty;
        public bool IsYours;
        public bool AlreadyApproved;
        public bool CanDecide;
        public string ApproveCommand = string.Empty;
        public string DenyCommand = string.Empty;
    }

    public sealed class ParsedTreasuryHoldRow
    {
        public string Id = string.Empty;
        public string AccountText = string.Empty;
        public string AmountText = string.Empty;
        public string Status = string.Empty;
        public bool IsActive;
        public string ShowCommand = string.Empty;
        public string ReleaseCommand = string.Empty;
    }

    public sealed class ParsedTreasuryObligationRow
    {
        public string Id = string.Empty;
        public string DebitAccount = string.Empty;
        public string CreditAccount = string.Empty;
        public string AmountText = string.Empty;
        public string Status = string.Empty;
        public bool IsDelinquent;
        public string ShowCommand = string.Empty;
        public string AdvanceCommand = string.Empty;
        public string ReinstateCommand = string.Empty;
        public string CancelCommand = string.Empty;
    }

    public sealed class ParsedTreasuryContractRow
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string State = string.Empty;
        public int? PartyCount;
        public bool IsNotice;
        public string ShowCommand = string.Empty;
        public string AcceptCommand = string.Empty;
        public string DisputeCommand = string.Empty;
        public string AgreeSettleCommand = string.Empty;
        public string AgreeRefundCommand = string.Empty;
        public string CancelCommand = string.Empty;
    }

    public sealed class ParsedTreasuryGovernanceDesk
    {
        public bool HasData;
        public string LatestNotice = string.Empty;
        public List<ParsedTreasuryAccountRow> Accounts { get; } = new List<ParsedTreasuryAccountRow>();
        public List<ParsedTreasuryApprovalRow> Approvals { get; } = new List<ParsedTreasuryApprovalRow>();
        public List<ParsedTreasuryHoldRow> Holds { get; } = new List<ParsedTreasuryHoldRow>();
        public List<ParsedTreasuryObligationRow> Obligations { get; } = new List<ParsedTreasuryObligationRow>();
        public List<ParsedTreasuryContractRow> Contracts { get; } = new List<ParsedTreasuryContractRow>();
        /// <summary>How many rows of a list the server left out, by the list.</summary>
        public Dictionary<string, string> NotShown { get; } = new Dictionary<string, string>();
        public List<string> StatusNotices { get; } = new List<string>();
    }

    // Wave PH: System-Wide Commodity Spread Matrix & Industrial Supply-Chain Bottleneck Analyzer DTOs

    public sealed class CommoditySpreadMatrixRow
    {
        public string GoodSlug = string.Empty;
        public string Role = string.Empty;
        public string RoleLabel = string.Empty;
        public int PortCount;
        public string CheapestAskPortId = string.Empty;
        public string CheapestAskPortName = string.Empty;
        public long? CheapestAskMinor;
        public int CheapestAskQty;
        public string BestBidPortId = string.Empty;
        public string BestBidPortName = string.Empty;
        public long? BestBidMinor;
        public int BestBidQty;
        public long UnitSpreadMinor;
        public int SpreadPct;
        public int MaxHoldUnits;
        public int ExecutableUnits;
        public long EstFullHoldProfitMinor;
        public long EstExecutableProfitMinor;
        public string PlotSourceCommand = string.Empty;
        public string PlotSellCommand = string.Empty;
        public string DepthCommand = string.Empty;
    }

    public sealed class CommoditySpreadMatrixPlan
    {
        public List<CommoditySpreadMatrixRow> Rows { get; } = new List<CommoditySpreadMatrixRow>();
        public int TotalGoodsScanned;
        public int ProfitableGoodCount;
        public CommoditySpreadMatrixRow BestOpportunity;
        public string CheapestOreSummary = string.Empty;
        public string CheapestRefitSummary = string.Empty;
        public string Status = "no_bulletins";
        public string StatusLabel = "No Bulletins";
        public string AdvisoryNote = string.Empty;
        public string RefreshBulletinCommand = "+market/list";
    }

    public sealed class SupplyChainMaterialRow
    {
        public string GoodSlug = string.Empty;
        public int RequiredQty;
        public int HoldQty;
        public int LockerQty;
        public int OnHandTotalQty;
        public int ShortfallQty;
        public List<string> Sources { get; } = new List<string>();
        /// <summary>What the asks here have of the shortfall, and what that costs.</summary>
        public int LocalFillQty;
        public long? EstLocalFillCostMinor;
        public string CoverageStatus = string.Empty;
        public string CoverageLabel = string.Empty;
        public string ActionLabel = string.Empty;
        public string ActionCommand = string.Empty;
    }

    public sealed class SupplyChainBottleneckPlan
    {
        public List<SupplyChainMaterialRow> Materials { get; } = new List<SupplyChainMaterialRow>();
        public int TotalMaterialsCount;
        public int CoveredCount;
        public int NeedsLockerStageCount;
        public int ShortfallMaterialCount;
        public long TotalLocalProcurementMinor;
        public long CashMinor;
        public long CashGapMinor;
        public int ReadinessPct = 100;
        public string Status = "no_demand";
        public string StatusLabel = "No Active BOM";
        public string AdvisoryNote = string.Empty;
        public string TopActionLabel = string.Empty;
        public string TopActionCommand = string.Empty;
    }

    // Wave PI: Mining Claim Work-Floor & Renewal Cash-Reserve Planner + Multi-Leg Loop Autopilot Sequencer DTOs

    public sealed class ClaimWorkFloorRow
    {
        public string Site = string.Empty;
        public string Block = string.Empty;
        public string UntilText = string.Empty;
        public int WorkedT;
        public int FloorT;
        public int WorkedPct;
        public int RemainingTonnes;
        public int EstProspectorTrips;
        public bool IsPaperedFloor;
        public bool CanRenew;
        public long RenewalFeeMinor;
        public string Status = string.Empty;
        public string PlotCommand = string.Empty;
        public string RenewPreviewCommand = string.Empty;
        public string RenewCommitCommand = string.Empty;
    }

    public sealed class ClaimWorkFloorReservePlan
    {
        public List<ClaimWorkFloorRow> Claims { get; } = new List<ClaimWorkFloorRow>();
        public int ClaimsCount;
        public int ClaimsCap;
        public int OpenClaimSlots;
        public int ReadyToRenewCount;
        public int NeedsWorkCount;
        public int TotalRemainingTonnes;
        public int TotalProspectorTripsRemaining;
        public long TotalRenewalReserveMinor;
        public long ReadyNowFeeMinor;
        public long CashMinor;
        public long ReserveCashGapMinor;
        public int ContestableRegistryCount;
        public string TopContestableCommand = string.Empty;
        public string Status = "no_claims";
        public string StatusLabel = "No Active Claims";
        public string AdvisoryNote = string.Empty;
        public string RefreshClaimsCommand = "+claim/list";
        public string TopActionLabel = string.Empty;
        public string TopActionCommand = string.Empty;
        public string TopRenewCommitCommand = string.Empty;
    }

    public sealed class LoopAutopilotSequencePlan
    {
        public string SourceKind = "none";
        public string RouteLabel = string.Empty;
        public long GrossProfitMinor;
        public long Leg1CapitalNeededMinor;
        public long CashMinor;
        public long CapitalGapMinor;
        public List<string> Commands { get; } = new List<string>();
        public int OrderCount;
        public int RemainingQueueSlots = ParsedSailingPlan.MaxOrders;
        public int SlotsShortfall;
        public bool PlanHeld;
        public bool CanQueueAll;
        public string Status = "no_loop";
        public string StatusLabel = "No Profitable Loop";
        public string AdvisoryNote = string.Empty;
        public string RefreshOrdersCommand = "+ship/orders";
        public string ResumePlanCommand = string.Empty;
        public string FirstOrderCommand = string.Empty;
    }

    // Wave PJ: Portfolio Net Worth & Working Capital Ledger + Bay Repair & Refit Cashflow Sequencer DTOs

    public sealed class NetWorthAllocationPlan
    {
        public long LiquidCashMinor;
        public long HoldCargoMinor;
        public long LockerCargoMinor;
        public long PersonalBookMinor;
        public long TreasuryFreeMinor;
        public long GrossAssetsMinor;
        public long LiabilitiesMinor;
        public long CoopBuyoutLiabilityMinor;
        public long NetWorthMinor;
        public long IdleCapitalMinor;
        public int LiquidityPct;
        public int IdleCapitalPct;
        public int DebtToAssetsPct;
        public string Status = "empty";
        public string StatusLabel = "No Assets";
        public string AdvisoryNote = string.Empty;
        public string CheckDebtsCommand = "+debts";
        public string CheckLockerCommand = "+locker";
        public string CheckMineCommand = "+market/mine";
        public string CheckAccountsCommand = "@account/list";
    }

    // Wave PK: Bay Workshop Tariff Multiplier Auditor & Order-Book Depth VWAP Slippage Calculator DTOs

    public sealed class MarketDepthSlippagePlan
    {
        public bool HasDepth;
        public string GoodSlug = string.Empty;
        public string Venue = string.Empty;
        public int TargetHoldQty;
        public int TotalBookQty;
        public int FilledQty;
        public bool BookExhausted;
        public long TopPriceMinor;
        public long VwapMinor;
        public long WorstFillMinor;
        public long TotalCostMinor;
        public int SlippageBps;
        public int LowSlippageQty;
        public string LiquidityGrade = "no_depth";
        public string GradeLabel = "No Depth Loaded";
        public string AdvisoryNote = string.Empty;
        public string RefreshDepthCommand = "+market/depth tacsim:metals";
        public string SafeBuyQuoteCommand = string.Empty;
    }

    // Wave PL: Shipyard Hull Self-Smelt BOM Advisor & Workshop Recipe Throughput (cr/WU) Optimizer DTOs

    public sealed class HullSelfSmeltRow
    {
        public string HullId = string.Empty;
        public string Label = string.Empty;
        public int AlloysQty;
        public int PartsQty;
        public int YardWu;
        public int FittingsBatches;
        public int AlloyBatches;
        public int MetalsBatches;
        public int MetalOreTonnes;
        public int CarbonOreTonnes;
        public int ProspectorTripsToMine;
        public int TotalWorksWu;
        public int TotalAllWu;
        public long BuyFinishedBomMinor;
        public long BuyRawOreSmeltMinor;
        public string YardQuoteCommand = string.Empty;
        public string SmeltMetalsCommand = string.Empty;
    }

    public sealed class HullSelfSmeltPlan
    {
        public List<HullSelfSmeltRow> Rows { get; } = new List<HullSelfSmeltRow>();
        public HullSelfSmeltRow BestProspectorRow;
        public string Status = "buy_finished";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
    }

    public sealed class WorkshopThroughputRow
    {
        public string RecipeId = string.Empty;
        public string Label = string.Empty;
        public string Category = "refining";
        public int WorkUnits;
        public string OutputGood = string.Empty;
        public int OutputQty;
        public long InputCostMinor;
        public long OutputValueMinor;
        public long NetMarginMinor;
        public long NetMinorPerWorkUnit;
        public int StowedCraftableBatches;
        public string BestOutputPortName = string.Empty;
        public bool IsLiveOutputBid;
        public string QuoteCommand = string.Empty;
    }

    public sealed class WorkshopThroughputPlan
    {
        public List<WorkshopThroughputRow> Rows { get; } = new List<WorkshopThroughputRow>();
        public WorkshopThroughputRow TopRecipe;
        public WorkshopThroughputRow TopCraftableNow;
        /// <summary>Recipes whose output sells for more than their inputs, before the works fee.</summary>
        public int AboveInputCount;
        public string Status = "below_input_cost";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
    }

    // Wave PM: 16-Part Refit Module Craft-vs-Buy Advisor & Multi-Port Fuel Bunkering Economics DTOs

    public sealed class ModuleCraftVsBuyRow
    {
        public string RecipeId = string.Empty;
        public string Label = string.Empty;
        public string Family = string.Empty;
        public int WorkUnits;
        public string OutputPartId = string.Empty;
        public int OutputQty;
        public long InputCostMinor;
        public long UnitCraftCostMinor;
        public long RetailPartValueMinor;
        /// <summary>0 for a core module, which no port buys.</summary>
        public long DockmasterBuybackUnitMinor;
        /// <summary>How many of the batch the port buys now. The rest sell at 1 an IC day (53a B-236).</summary>
        public int SellableQty;
        /// <summary>Whether a bid for the part is on the board read here. Without one, the figures are of a port that buys it.</summary>
        public bool BidHere;
        public long BatchRetailMarginMinor;
        public long BatchBuybackMarginMinor;
        public long MarginPerWuMinor;
        public int StowedCraftableBatches;
        public string QuoteCommand = string.Empty;
    }

    public sealed class ModuleCraftVsBuyPlan
    {
        public List<ModuleCraftVsBuyRow> Rows { get; } = new List<ModuleCraftVsBuyRow>();
        public ModuleCraftVsBuyRow TopBuybackModule;
        public ModuleCraftVsBuyRow TopCraftableNow;
        /// <summary>Parts whose buyback pays more than their inputs, before the works fee.</summary>
        public int AboveInputCount;
        public string Status = "none";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
    }

    public sealed class FuelBunkeringPlan
    {
        public int FuelCurrentT;
        public int FuelMaxT;
        public int FuelMissingT;
        public int StoresCurrentDays;
        public int StoresMaxDays;
        public int StoresMissingDays;
        public int LocalFuelMarkupPct;
        public long FuelFillSavingsMinor;
        public string Verdict = "fair_local";
        public string VerdictLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string BuyFuelCommand = string.Empty;
        public string BuyStoresCommand = string.Empty;
        public string PlanCheapestFuelPortCommand = string.Empty;
    }

    // Wave PN: Prospector Battery Endurance & Pocket Richness ROI Planner + Relay Entanglement Manufacturing Advisor DTOs

    public sealed class RigBatteryEnduranceRow
    {
        public string OreSlug = string.Empty;
        public string OreFamily = string.Empty;
        public string Richness = string.Empty;
        public int YieldPerCycleT;
        public int HopperCapT;
        public int CyclesToFill;
        public int DrillEnergyCu;
        public int DrillIcMinutes;
        public int BayRechargeIcMinutes;
        public int MaxSafeOneWayKm;
        public long BestOreBidMinor;
        public long HopperRevenueMinor;
        public long CreditsPerIcHourMinor;
        public string MinePreviewCommand = string.Empty;
    }

    public sealed class RigBatteryEndurancePlan
    {
        public List<RigBatteryEnduranceRow> Rows { get; } = new List<RigBatteryEnduranceRow>();
        public RigBatteryEnduranceRow BestRichProfile;
        public RigBatteryEnduranceRow BestFairProfile;
        public RigBatteryEnduranceRow BestLeanProfile;
        public int RichVsLeanSpeedupPct;
        public string Status = "ready";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string QuietSoundPreviewCommand = "+tv/1 sound quiet";
        public string BestMinePreviewCommand = string.Empty;
    }

    public sealed class RelayManufacturingPlan
    {
        public long AlloysAskMinor;
        public long BoardsAskMinor;
        public long RelayBlankMarketMinor;
        public long BlankCraftInputMinor;
        public long BlankCraftMarginMinor;
        public long BlankMarginPerWuMinor;
        public long PairTotalChainInputMinor;
        public int StowedAlloysQty;
        public int StowedBoardsQty;
        public int StowedBlanksQty;
        public int CraftableBlanksNow;
        public int CraftablePairsNow;
        public string Status = "buy_inputs";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string RelayBlankDepthCommand = "+market/depth tacsim:relay_blank";
    }

    // Wave PO: Rig Lease vs Shipyard Build Break-Even Advisor & Instant Bid vs Personal Ask Net Proceeds Calculator DTOs

    public sealed class RigLeaseVsBuildRow
    {
        public string HullId = string.Empty;
        public string Label = string.Empty;
        public long LeaseFeeMinor;
        public long DepositMinor;
        public long LeaseUpfrontCashMinor;
        public long BuildFinishedBomMinor;
        public string LeasePreviewCommand = string.Empty;
        public string YardQuoteCommand = string.Empty;
    }

    public sealed class RigLeaseVsBuildPlan
    {
        public List<RigLeaseVsBuildRow> Rows { get; } = new List<RigLeaseVsBuildRow>();
        public RigLeaseVsBuildRow ProspectorRow;
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
    }

    public sealed class BidVsAskNetProceedsRow
    {
        public string GoodSlug = string.Empty;
        public int Quantity;
        /// <summary>How many of them the bids here take. The bid and the ask are compared for these alone.</summary>
        public int BidTakesQty;
        public long? LocalBidUnitMinor;
        public long? LocalAskUnitMinor;
        public long? SuggestedAskUnitMinor;
        public long NetBidTotalMinor;
        public long BreakEvenAskUnitMinor;
        public long NetSuggestedAskTotalMinor;
        public long ExtraNetFromAskMinor;
        public string Decision = string.Empty;
        public string DecisionLabel = string.Empty;
        public string DepthCommand = string.Empty;
    }

    public sealed class BidVsAskNetProceedsPlan
    {
        public List<BidVsAskNetProceedsRow> Rows { get; } = new List<BidVsAskNetProceedsRow>();
        public int CoopSharePermille;
        public int PostAskWinsCount;
        public int HitBidNowCount;
        public long TotalExtraGainFromPostingMinor;
        public BidVsAskNetProceedsRow TopPostAskRow;
        public string Status = "no_inventory";
        public string StatusLabel = "No Trade Cargo";
        public string AdvisoryNote = string.Empty;
        public string CheckMineCommand = "+market/mine";
    }

    // Wave PP: Polity Customs & Duty Exposure Auditor + Emergency Stockout & Orbital Reach Premium Scanner DTOs

    public sealed class CustomsDutyLotRow
    {
        public string GoodSlug = string.Empty;
        public int HoldQty;
        public int LockerQty;
        public int TotalQty;
        public long CatalogRefUnitMinor;
        public long HoldCatalogValueMinor;
        public bool IsShipStoreConsumable;
        public bool IsIsidisBeltExport;
        public long IsidisImportDutyMinor;
        public bool IsCeresRestricted;
    }

    public sealed class PolityCustomsDutyPlan
    {
        public List<CustomsDutyLotRow> Rows { get; } = new List<CustomsDutyLotRow>();
        public int HoldDutiableUnits;
        public long HoldDutiableCatalogMinor;
        public long KirkwoodTransitDutyMinor;
        public int KirkwoodRepublicCoopSharePermille;
        public int IsidisDutiableUnits;
        public long IsidisImportDutyMinor;
        public int StrategicOreQty;
        public bool? LicenseValid;
        public string LicenseLabel = "Unverified";
        public int ActiveClaimsCount;
        public string RestrictedStatus = "clear";
        public string RestrictedLabel = "No Restricted Cargo";
        public string Status = "clear";
        public string StatusLabel = "Duty Clear";
        public string AdvisoryNote = string.Empty;
        public string CheckTerritoryCommand = "+territory";
        public string CheckLawCommand = "+law";
        public string CheckLicenseCommand = "+license";
        public string CheckClaimsCommand = "+claim";
    }

    public sealed class EmergencyReachPremiumRow
    {
        public string PortId = string.Empty;
        public string PortName = string.Empty;
        public string GoodSlug = string.Empty;
        public long CatalogRefUnitMinor;
        public long BidUnitMinor;
        public int BidQty;
        public int PremiumPermille;
        public int ImpliedReachRatioPermille;
        public bool IsEmergencyLifeSupport;
        public string Tier = "elevated_premium";
        public string TierLabel = string.Empty;
        public string BestSourcePortId = string.Empty;
        public string BestSourcePortName = string.Empty;
        public long? SourceAskUnitMinor;
        public long UnitSpreadMinor;
        public int ActionableQty;
        public long EstimatedProfitMinor;
        public string PlanRouteCommand = string.Empty;
    }

    public sealed class EmergencyReachPremiumPlan
    {
        public List<EmergencyReachPremiumRow> Rows { get; } = new List<EmergencyReachPremiumRow>();
        public int EmergencyCount;
        public int ElevatedCount;
        public EmergencyReachPremiumRow TopOpportunity;
        public string Status = "calm_sky";
        public string StatusLabel = "Calm Sky (No Spikes)";
        public string AdvisoryNote = string.Empty;
        public string CheckChartCommand = "+chart";
        public string RefreshBulletinCommand = "+market";
    }

    // Wave PQ: Vendor Mill Ore Intake Saturation Tracker + Space Hull Ordnance & Defensive Screen Readiness Planner DTOs

    public sealed class VendorOreIntakeRow
    {
        public string OreSlug = string.Empty;
        public string Label = string.Empty;
        public string VendorName = string.Empty;
        public int CapTonnes;
        public int RefreshPerIcDay;
        public bool HasLiveBid;
        public int LiveBidQty;
        public long LiveBidUnitMinor;
        public int IntakeRemainingPct;
        public int DaysToRefillFull;
        public int PlayerHeldQty;
        public int DumpableNowQty;
        public int OverflowQty;
        public int DaysWaitForOverflow;
        public string MillIntoGood = string.Empty;
        public string WorksRecipeId = string.Empty;
        public long WorksRefinedValuePerOreMinor;
        public long RefinePremiumPerOreMinor;
        public string Verdict = "intake_open";
        public string VerdictLabel = string.Empty;
        public string DepthCommand = string.Empty;
        public string WorksQuoteCommand = string.Empty;
    }

    public sealed class VendorOreIntakeSaturationPlan
    {
        public List<VendorOreIntakeRow> Rows { get; } = new List<VendorOreIntakeRow>();
        public int OverflowCount;
        public int SaturatedCount;
        public int TotalPlayerOreTonnes;
        public int TotalOverflowTonnes;
        public VendorOreIntakeRow TopAttentionRow;
        public string Status = "intake_open";
        public string StatusLabel = "Intake Open";
        public string AdvisoryNote = string.Empty;
        public string CheckVendorsCommand = "+market/vendors";
    }

    public sealed class SpaceOrdnanceLineRow
    {
        public string GoodSlug = string.Empty;
        public string Label = string.Empty;
        public int FullLoadUnits;
        public int StowedUnits;
        public int MissingUnits;
        public long MissingBuyCostMinor;
        public int WorksBatchUnits;
        public int WorksBatchWu;
        public long WorksBatchInputMinor;
        public string BuyPreviewCommand = string.Empty;
        public string WorksQuoteCommand = string.Empty;
    }

    public sealed class SpaceOrdnanceReadinessPlan
    {
        public string FitId = string.Empty;
        public string FitLabel = string.Empty;
        public int RotaryCount;
        public int PdcRoundsCap;
        public int DecoysCap;
        public bool ScreenStopsLoneSalvoDefault;
        public string ScreenAdvisory = string.Empty;
        public List<SpaceOrdnanceLineRow> Lines { get; } = new List<SpaceOrdnanceLineRow>();
        public long FullReloadBuyCostMinor;
        public long MissingReloadBuyCostMinor;
        public int ReloadCoveragePct = 100;
        public string Status = "reload_ready";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string TopBuyPreviewCommand = string.Empty;
        public string TopCraftQuoteCommand = "+works/quote pd_box";
    }

    // Wave PR: Orbital Asteroid Cluster Mining & Bloom-Heat Yield Planner + Refit Power-Plant & Mind Core Budget Matrix DTOs

    public sealed class OrbitalClusterMiningRow
    {
        public string ClusterId = string.Empty;
        public string Label = string.Empty;
        public string Zone = string.Empty;
        public string AnchorBody = string.Empty;
        public int RockCount;
        public string SpectralSummary = string.Empty;
        public string BestOreSlug = string.Empty;
        public long BestOreBidMinor;
        public bool HasMTypeStrategic;
        public bool HasOpenStrategicRock;
        public int SyndicateClaimedRocks;
        public int HeatPerCycleClaimed;
        public int HeatPerCycleUnclaimed;
        public int HoldCapacityTonnes;
        /// <summary>How much of a hold the best bid takes, or null when no bid is in view (53a B-238).</summary>
        public int? BidTakesTonnes;
        public int LaserCyclesToFill;
        public int LaserIcMinutesToFill;
        public long FullHoldGrossMinor;
        public long CreditsPerIcHourMinor;
        public string AutopilotCommand = string.Empty;
    }

    public sealed class OrbitalClusterMiningPlan
    {
        public List<OrbitalClusterMiningRow> Rows { get; } = new List<OrbitalClusterMiningRow>();
        public bool IsProspectorHull;
        public int MaxCollectorDrones;
        public OrbitalClusterMiningRow BestStrategicCluster;
        public OrbitalClusterMiningRow SafestCoreCluster;
        public string Status = "need_dray_p_refit";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string MineStatusCommand = "+mine";
        public string MinePingCommand = "+mine/ping";
        public string TopAutopilotCommand = "+helm/autopilot ceres_halo";
    }

    public sealed class MindCoreTierSpec
    {
        public string CoreClass = "I";
        public string Label = string.Empty;
        public int ThinkCadenceMs;
        public int OpsPerThink;
        public int ContactRows;
        public int OddsRows;
        public int ConditionSlots;
        public int MemoryKeys;
        public string FitsHulls = string.Empty;
    }

    public sealed class RefitPlantBudgetRow
    {
        public string RecipeId = string.Empty;
        public string PartId = string.Empty;
        public string Label = string.Empty;
        public int MassKg;
        public string FitsHulls = string.Empty;
        public int OutputUnits = 1;
        public int WorkUnits;
        public long BatchInputCostMinor;
        public long UnitCraftInputMinor;
        public long UnitRetailMinor;
        public long UnitCraftSavingsMinor;
        public long BatchSavingsMinor;
        public long SavingsPerWuMinor;
        public bool CanCraftFromStowed;
        public string WorksQuoteCommand = string.Empty;
    }

    public sealed class RefitPlantAndCoreBudgetPlan
    {
        public List<RefitPlantBudgetRow> PlantRows { get; } = new List<RefitPlantBudgetRow>();
        public List<MindCoreTierSpec> CoreTiers { get; } = new List<MindCoreTierSpec>();
        public RefitPlantBudgetRow TopPlantCraftRow;
        public int CraftableNowCount;
        public string Status = "buy_inputs";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CoreShopCommand = "+core";
        public string TopPlantQuoteCommand = "+works/quote plant_light";
    }

    // Wave PS: NPC Hauler Competition Radar + Facility Ownership Upkeep & Mothball Reserve Calculator DTOs

    public sealed class NpcHaulerLaneRow
    {
        public string GoodSlug = string.Empty;
        public string OriginPortId = string.Empty;
        public string OriginPortName = string.Empty;
        public string DestPortId = string.Empty;
        public string DestPortName = string.Empty;
        public long AskUnitMinor;
        public long BidUnitMinor;
        public long UnitSpreadMinor;
        public int GrossMarginPermille;
        public int LotTonnes;
        public long LotProfitMinor;
        public bool IsVestaManifestGood;
        public string CompetitionTier = "player_uncontested";
        public string TierLabel = string.Empty;
        public string PlanDestCommand = string.Empty;
    }

    public sealed class NpcHaulerCompetitionPlan
    {
        public List<NpcHaulerLaneRow> Rows { get; } = new List<NpcHaulerLaneRow>();
        public int NpcContestedCount;
        public int PlayerUncontestedCount;
        public int VestaHullCount;
        public int VestaMarginFloorPermille;
        public NpcHaulerLaneRow TopContestedRow;
        public NpcHaulerLaneRow TopUncontestedRow;
        public string Status = "no_active_spreads";
        public string StatusLabel = "No Active Spreads";
        public string AdvisoryNote = string.Empty;
        public string RefreshMarketCommand = "+market";
        public string CheckChartCommand = "+chart";
        public string TopPlanCommand = string.Empty;
    }

    public sealed class FacilityUpkeepRow
    {
        public string FacilityId = string.Empty;
        public string Label = string.Empty;
        public string Operator = string.Empty;
        public int Slots = 1;
        public long CapitalMinor;
        public long DailyCostMinor;
        public long IdleDailyCostMinor;
        public long ReopenReserve7dMinor;
        public long SlotHourBaseMinor;
        public long SlotHourFeeWithMarginMinor;
        public int MarginPermille;
        public bool CashCoversReopen7d;
    }

    public sealed class FacilityUpkeepOwnershipPlan
    {
        public List<FacilityUpkeepRow> Rows { get; } = new List<FacilityUpkeepRow>();
        public long CashMinor;
        public int CashCoversReopenCount;
        public FacilityUpkeepRow LowestUpkeepFacility;
        public string Status = "build_reserve";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string ListAccountsCommand = "@account/list";
    }

    // Wave PT: Surface Mining Site Directory & Bonded Paper Planner + Hull Resale Admission Checklist DTOs

    public sealed class SurfaceMiningSiteRow
    {
        public string PortWord = string.Empty;
        public string Name = string.Empty;
        public string TenureTier = "commons";
        public string TierLabel = string.Empty;
        public long StakeMinor;
        public long BondMinor;
        public long UpfrontMinor;
        public long TotalWithLicenseMinor;
        public int WorkFloorTonnes;
        public int PreWorkedPct;
        public string PaperContract = string.Empty;
        public bool AffordableNow;
        public bool IsCurrentSite;
        public string PlanCommand = string.Empty;
        public string Note = string.Empty;
    }

    public sealed class SurfaceMiningSiteDirectoryPlan
    {
        public List<SurfaceMiningSiteRow> Rows { get; } = new List<SurfaceMiningSiteRow>();
        public long CashMinor;
        public bool? LicenseValid;
        public int AffordableCount;
        public SurfaceMiningSiteRow RecommendedSite;
        public string Status = "commons_starter";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckClaimsCommand = "+claim";
        public string CheckLicenseCommand = "+license";
        public string RecommendedPlanCommand = string.Empty;
    }

    // Wave PU: System Export Faucet Demand Sinks + Surface Landing TWR & Brachistochrone Throttle Optimizer DTOs

    public sealed class ExportFaucetSinkRow
    {
        public string PortId = string.Empty;
        public string PortName = string.Empty;
        public string OrgName = string.Empty;
        public string GoodSlug = string.Empty;
        public int PerIcDay;
        public int IntakeCap;
        public long EffectiveBidMinor;
        public long ExportMinorPerDay;
        public long CheapestAskMinor;
        public long UnitMarginMinor;
        public long DailyMarginMinor;
        public int PlayerStowedQty;
        public long StowedSinkValueMinor;
        public string PlanSinkCommand = string.Empty;
    }

    public sealed class ExportFaucetDemandSinkPlan
    {
        public List<ExportFaucetSinkRow> Rows { get; } = new List<ExportFaucetSinkRow>();
        public long TotalSystemFaucetMinorPerDay;
        public ExportFaucetSinkRow TopFaucetSink;
        public ExportFaucetSinkRow MatchedStowedSink;
        public string Status = "faucet_routes_open";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string RefreshMarketCommand = "+market";
        public string CheckChartCommand = "+chart";
        public string TopPlanCommand = string.Empty;
    }

    public sealed class BodyLandingTwrRow
    {
        public string BodyId = string.Empty;
        public string Label = string.Empty;
        public int SurfaceMg;
        public int AscentMps;
        public int TwrAtFullPermille;
        public int? MinSafeThrottlePermille;
        public bool CanLand;
    }

    public sealed class ThrottleTradeoffTier
    {
        public int ThrottlePermille;
        public int TimeMultiplierPct;
        public int FuelBurnPct;
        public int FuelSavedPct;
        public bool CeresLandingSafe;
        public bool VestaLandingSafe;
    }

    public sealed class LandingTwrAndThrottlePlan
    {
        public long PayloadKg;
        public long TotalDepartureMassKg;
        public List<BodyLandingTwrRow> BodyRows { get; } = new List<BodyLandingTwrRow>();
        public List<ThrottleTradeoffTier> ThrottleTiers { get; } = new List<ThrottleTradeoffTier>();
        public int CeresMinThrottlePermille;
        public int VestaMinThrottlePermille;
        public string Status = "light_eco_ready";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string PlanCeresSafeCommand = string.Empty;
        public string PlanEcoOrbitalCommand = string.Empty;
        public string CheckChartCommand = "+chart";
    }

    // Wave PV: Entanglement Relay Service Tariff Economics + Passenger Cabin Berth & Provisions Margin Advisor DTOs

    public sealed class RelayTariffTierRow
    {
        public string TierId = string.Empty;
        public string Label = string.Empty;
        public long DailyRevenueMinor;
    }

    public sealed class RelayServiceTariffPlan
    {
        public long PairInputBomMinor;
        public long RetailStandardMinor;
        public long RetailPriorityMinor;
        public List<RelayTariffTierRow> Tiers { get; } = new List<RelayTariffTierRow>();
        public int GovernmentAnchorCount;
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string RelayPairCommand = "+relaypair";
        public string RelayStockCommand = TacSimRelayFoundryAndMusterState.RelayStockReadCommand;
        public string RelayFleetCommand = "+relayfleet";
    }

    public sealed class PassengerFareRow
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string OriginPort = string.Empty;
        public string DestPort = string.Empty;
        public string RoomLabel = string.Empty;
        public long OpeningFareMinor;
        public long MaxFareMinor;
        /// <summary>Null, with the cost and the two nets, where the chart in view does not show the passage.</summary>
        public int? EstTripDays;
        public long? ExtraProvisionsCostMinor;
        public long? OpeningNetMarginMinor;
        public long? MaxNetMarginMinor;
        public bool IsAtCurrentPort;
        public bool HasFollowUpQuest;
    }

    public sealed class PassengerBerthEconomicsPlan
    {
        public int TotalBerths;
        public int SparePassengerBerths;
        public int OccupantAllowanceKg;
        public int StoresCrewDaysAboard;
        public int? RequiredTwoSoulDays;
        public int MissingProvisionsDays;
        public List<PassengerFareRow> Rows { get; } = new List<PassengerFareRow>();
        public PassengerFareRow LocalTraveler;
        public string Status = "no_local_traveler";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckPassageCommand = "+passage";
        public string CheckShipCommand = "+ship";
        public string BuyProvisionsPreviewCommand = string.Empty;
    }

    // Wave PW: Surface Sortie Crew & Tender Support Roster + Port Release Fee, Locker Arrears & Workshop Tariff Advisor DTOs

    public sealed class SortieCrewRosterRow
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string PortId = string.Empty;
        public string RoomLabel = string.Empty;
        public string MissionScope = string.Empty;
        public List<string> Duties { get; } = new List<string>();
        public long HiringFeeMinor;
        public bool IsAtCurrentPort;
        public string Note = string.Empty;
    }

    public sealed class SupportVehicleLeaseRow
    {
        public string Word = string.Empty;
        public string Label = string.Empty;
        public int Pool;
        public long FeeMinor;
        public long DepositMinor;
        public long UpfrontTotalMinor;
        public int TermIcDays;
        public int DryMassTonnes;
        public int TowRatingTonnes;
        public int StoresKg;
        public int StoresLiters;
        public bool Gated;
        public bool AffordableNow;
    }

    public sealed class SortieCrewAndSupportPlan
    {
        public bool IsAtCeres;
        public long CashMinor;
        public List<SortieCrewRosterRow> CrewRows { get; } = new List<SortieCrewRosterRow>();
        public List<SupportVehicleLeaseRow> FleetRows { get; } = new List<SupportVehicleLeaseRow>();
        public int MiningCrewCount;
        public int CombatCrewCount;
        public int AffordableFleetCount;
        public bool CanAffordTender;
        public long TenderUpfrontMinor;
        public int TenderServiceReachMeters;
        public string Status = "away_from_ceres";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckCrewCommand = "+sortie/crew";
        public string CheckTvCommand = "+tv";
    }

    public sealed class PortServiceTariffRow
    {
        public string PortId = string.Empty;
        public string PortName = string.Empty;
        public string Authority = string.Empty;
        public long ReleaseFeeMinor;
        public string WorkshopOperator = string.Empty;
        public int WorkshopBerths;
        public int WorkshopMultiplierPermille;
        public int MedicalBeds;
        public bool IsCurrentPort;
    }

    public sealed class PortServicesAndReleaseFeePlan
    {
        public string LocalPortId = "ceres";
        public string LocalPortName = string.Empty;
        public long CashMinor;
        public long ReleaseFeeMinor;
        public bool LockerOpen;
        public long LockerDailyRentMinor;
        public long LockerRent7dMinor;
        public long LockerArrearsMinor;
        public long TotalCashReserveNeededMinor;
        public bool CashCoversReleaseAndArrears;
        public int LocalWorkshopBerths;
        public int LocalWorkshopMultiplierPermille;
        public int LocalMedicalBeds;
        /// <summary>The labor of the quoted jobs. A port's rate is on labor alone: a part or a round costs the same at each.</summary>
        public long LaborQuoteMinor;
        public long StickneyLaborMinor;
        public long StickneyLaborSavingsMinor;
        public List<PortServiceTariffRow> Rows { get; } = new List<PortServiceTariffRow>();
        public string Status = "services_covered";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckLockerCommand = "+locker";
        public string PlanWorkshopPortCommand = string.Empty;
    }

    // Wave PX: Ground Combat Vehicle Munitions Refit Cost Estimator + Co-op Charter Dormancy & Release Forfeit Guard DTOs

    public sealed class GroundAmmoCraftRow
    {
        public string GoodSlug = string.Empty;
        public string Label = string.Empty;
        public string WorksRecipeId = string.Empty;
        public int BatchOutputUnits;
        public long MarketBatchValueMinor;
        public long WorksBatchBomMinor;
        public long WorksUnitBomMinor;
        public long BatchSavingsMinor;
        public int StowedUnits;
    }

    public sealed class GroundChassisMunitionsRow
    {
        public string ChassisId = string.Empty;
        public string Label = string.Empty;
        public long FullLoadMarketMinor;
        public long FullLoadWorksBomMinor;
        public long FullLoadSavingsMinor;
        public int LoadMassKg;
        public int LoadVolumeL;
        public bool StowedCoversFullLoad;
    }

    public sealed class GroundMunitionsRefitPlan
    {
        public long WorksBatchBomMinor;
        public List<GroundAmmoCraftRow> AmmoRows { get; } = new List<GroundAmmoCraftRow>();
        public List<GroundChassisMunitionsRow> ChassisRows { get; } = new List<GroundChassisMunitionsRow>();
        public GroundAmmoCraftRow BestCraftAmmo;
        public long HeavyTankFullLoadMarketMinor;
        public long LineTankFullLoadMarketMinor;
        public long ScoutFullLoadMarketMinor;
        public int TotalStowedGroundAmmoUnits;
        public string Status = "restock";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string QuoteWorksCommand = "+works/quote ap_30";
        public string CheckMarketCommand = "+market";
    }

    public sealed class CoopReleaseGateRow
    {
        public string GateId = string.Empty;
        public string Label = string.Empty;
        public bool Passed;
        public string Detail = string.Empty;
    }

    public sealed class CoopDormancyAndReleaseGuardPlan
    {
        public int DormancyRealDays;
        public int DormancyIcDays;
        public string CharterStatus = "unknown";
        public bool IsAtCeres;
        public int NonConsumableCargoUnits;
        /// <summary>Null when nobody has said.</summary>
        public bool? HasOpenBayOrder;
        public int PropellantTonnesAboard;
        public int ProvisionsDaysAboard;
        public long ForfeitValueMinor;
        public List<CoopReleaseGateRow> Gates { get; } = new List<CoopReleaseGateRow>();
        public int BlockerCount;
        public string Status = "release_ready_low_forfeit";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckCoopCommand = "+coop";
        public string CheckOrdersCommand = "+ship/orders";
        public string PlanCeresCommand = string.Empty;
    }

    // Wave PY: Multi-Port Refinery & Process Mill Feedstock Arbitrage + Sensor & EW Refit Pod Comparison Advisor DTOs

    public sealed class ProcessMillFeedstockRow
    {
        public string Id = string.Empty;
        public string PortId = string.Empty;
        public string PortName = string.Empty;
        public string OrgName = string.Empty;
        public string FeedstockSlug = string.Empty;
        public string OutputSummary = string.Empty;
        public long EffectiveBidMinor;
        public long SourceAskMinor;
        public long UnitSpreadMinor;
        public int IntakeCap;
        public int RefreshPerIcDay;
        public long DailySpreadValueMinor;
        public int StowedQty;
        public long StowedRevenueMinor;
        public string PlanCommand = string.Empty;
    }

    public sealed class ProcessMillFeedstockPlan
    {
        public List<ProcessMillFeedstockRow> Rows { get; } = new List<ProcessMillFeedstockRow>();
        /// <summary>Null when the bulletin has no bid of a mill.</summary>
        public ProcessMillFeedstockRow TopArbitrageRow;
        public ProcessMillFeedstockRow MatchedStowedRow;
        public string Status = "mill_arbitrage_open";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string PlanBestMillCommand = string.Empty;
        public string CheckMarketCommand = "+market";
        public string CheckDepthCommand = "+market/depth tacsim:volatiles";
    }

    public sealed class SensorEwPodRow
    {
        public string PartId = string.Empty;
        public string ShortId = string.Empty;
        public string Label = string.Empty;
        public string WorksRecipeId = string.Empty;
        public int BatchOutputUnits;
        public int WorkUnits;
        public long BatchBomMinor;
        public long UnitCraftBomMinor;
        public long RefMinor;
        public long VendorBuybackMinor;
        public long BatchBuybackMarginMinor;
        public int MassKg;
        public int VolumeL;
        public int StowedQty;
        public string TacticalSummary = string.Empty;
    }

    public sealed class SensorEwRefitPlan
    {
        public List<SensorEwPodRow> Rows { get; } = new List<SensorEwPodRow>();
        public SensorEwPodRow TopCraftPod;
        public int TotalStowedPods;
        public long StowedBuybackValueMinor;
        public string Status = "works_pod_margin";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string QuoteTopPodCommand = "+works/quote pod_ecm";
        public string CheckVendorsCommand = "+market/vendors";
    }

    // Wave PZ: Bulk Cargo Density Cube-Out vs Weigh-Out Optimizer + Heavy Recovery & Salvage Fleet Comparison Advisor DTOs

    public sealed class CargoDensityGoodRow
    {
        public string GoodSlug = string.Empty;
        public string Label = string.Empty;
        public int VolLPerTonne;
        public int SoloMaxTonnes;
        public int MassUtilPct;
        public int VolumeUtilPct;
        public string LimitKind = "balanced";
    }

    public sealed class BalancedCargoPairSplit
    {
        public string PairId = string.Empty;
        public string LaneLabel = string.Empty;
        public string DenseGood = string.Empty;
        public string BulkyGood = string.Empty;
        public int DenseTonnes;
        public int BulkyTonnes;
        public int TotalTonnes;
        public long TotalVolumeL;
        public int SoloBulkyMaxTonnes;
        public int ExtraTonnesUtilized;
    }

    public sealed class CargoDensityCubeOutPlan
    {
        public int HoldCapTonnes;
        public long HoldCapL;
        public int HoldNeutralLPerT;
        public long LiveCargoKg;
        public long LiveCargoL;
        public int? LiveDensityLPerT;
        public List<CargoDensityGoodRow> GoodRows { get; } = new List<CargoDensityGoodRow>();
        public List<BalancedCargoPairSplit> PairSplits { get; } = new List<BalancedCargoPairSplit>();
        public string Status = "empty_pairing_ready";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckShipCommand = "+ship";
        public string CheckMarketCommand = "+market";
        public string CheckChartCommand = "+chart";
    }

    public sealed class RecoveryFleetTierRow
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string AcquisitionMode = string.Empty;
        public int DryMassTonnes;
        public int TowCapTonnes;
        public long LeaseUpfrontMinor;
        public long YardBomMinor;
        public int WorkUnits;
        public string CapabilityNote = string.Empty;
    }

    public sealed class HeavyRecoveryFleetPlan
    {
        public long CashMinor;
        public List<RecoveryFleetTierRow> Rows { get; } = new List<RecoveryFleetTierRow>();
        public long WreckerLeaseMinor;
        public long TychoCrawlerBomMinor;
        public long TychoLifterBomMinor;
        public bool CashCoversWreckerLease;
        public string CeresHouseMarks = "TMA-LF-01 / TMA-CR-01";
        public string Status = "use_tycho_house";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckSalvageCommand = "+salvage";
        public string QuoteCrawlerCommand = "+yard/quote tycho_crawler";
        public string CheckTvCommand = "+tv";
    }

    // Wave QA: Workshop Labor Tariff Schedule Estimator + Governed Hardware Core Integration & Monthly Die Quota Advisor DTOs

    public sealed class GovernedCoreClassRow
    {
        public string CoreClass = string.Empty;
        public string Label = string.Empty;
        public string ModuleRecipeId = string.Empty;
        public long CorePriceMinor;
        public long IntegrationFeeMinor;
        public long FittingFeeMinor;
        public long TotalTurnkeyMinor;
        public int MonthlyDies;
        public long DieChainBomMinor;
        public int IntegrateWu;
        public int RefitWu;
        public int OpsPerThink;
        public int ThinkMs;
        public int ContactRows;
        public int OddsRows;
        public int MemoryKeys;
        public bool AffordableTurnkey;
    }

    public sealed class GovernedCoreDieChainPlan
    {
        public long CashMinor;
        public List<GovernedCoreClassRow> Rows { get; } = new List<GovernedCoreClassRow>();
        public int AffordableClassCount;
        public string HighestAffordableClass = "none";
        public int TotalMonthlySystemDies;
        public string Status = "build_core_capital";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckCoreCommand = "+core";
        public string QuoteModuleCommand = "+works/quote module_doctrine";
        public string CheckMindsCommand = "+minds";
    }

    // Wave QB: Surface Raider Threat & Raid Director Advisor + Core Drill Richness & Survey Mast Energy Planner DTOs

    public sealed class SurfaceRaiderSiteRow
    {
        public string Id = string.Empty;
        public string SiteWord = string.Empty;
        public string SiteName = string.Empty;
        public string Organization = string.Empty;
        public string Leader = string.Empty;
        public int ResolvePermille;
        public string CarrierName = string.Empty;
        public int ArmedHullCount;
        public string ArmedHullClass = string.Empty;
        public int PresenceFlightsTrigger;
        public int OreTriggerKg;
        public int CooldownIcHours;
        public bool IsCurrentSite;
    }

    public sealed class SurfaceRaiderThreatPlan
    {
        public string LocalPortId = string.Empty;
        public bool IsAtRaidedSite;
        public bool IsAtSafeMiningSite;
        public SurfaceRaiderSiteRow ActiveSiteRaider;
        public List<SurfaceRaiderSiteRow> RaiderRows { get; } = new List<SurfaceRaiderSiteRow>();
        public int SafeUnraidedSiteCount;
        public int DirectorFlightsTrigger;
        public int DirectorOreTriggerKg;
        public int DirectorCooldownIcHours;
        public string Status = "in_port_advisory";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckGroundChartCommand = "+chart/ground";
        public string CheckTvCommand = "+tv";
        public string PlanSafeSiteCommand = string.Empty;
    }

    public sealed class DrillRichnessTierRow
    {
        public string Richness = string.Empty;
        public string Label = string.Empty;
        public int TonnesPerCycle;
        public int CuPerTonne;
        public int CyclesPerFullHopper;
        public int HoursPerFullHopperTenths;
        public int CuPerFullHopper;
        public int NetBatteryDeltaAfterUnloadCu;
        public bool SelfSustainingOnUnload;
        public long MetalOreHourlyValueMinor;
    }

    public sealed class CoreDrillAndMastEnergyPlan
    {
        public int BatteryCapacityCu;
        public int UsableBatteryCu;
        public int UnloadRegainCu;
        public int DriveRegolithCuPerKm;
        public long MetalOreBidMinor;
        public string BestOreSlug = string.Empty;
        public long BestOreBidMinor;
        public long BestOreRichHopperMinor;
        public List<DrillRichnessTierRow> RichnessRows { get; } = new List<DrillRichnessTierRow>();
        public string Status = "rich_self_sustaining";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckTvCommand = "+tv";
        public string CheckSurveyCommand = "+survey";
        public string CheckGroundChartCommand = "+chart/ground";
    }

    // Wave QC: Space Interdiction Encounter & Kirkwood Route Threat Advisor + Shipyard Light vs Heavy Hull Commission & Lead-Time Scheduler DTOs
    public sealed class SpaceEncounterActorRow
    {
        public string Id = string.Empty;
        public string HullName = string.Empty;
        public string Commander = string.Empty;
        public string Organization = string.Empty;
        public int SpawnRangeKm;
        public int SpinalMuzzleKps;
        public int SpinalDamage;
        public int TorpedoSalvo;
        public int TorpedoDamage;
        public int LaserMaxDamage;
        public int RotaryPdCount;
        public int Decoys;
        public string TacticalNote = string.Empty;
    }

    public sealed class SpaceInterdictionThreatPlan
    {
        public string LocalPortId = string.Empty;
        public int KirkwoodHazard;
        public int KirkwoodInterdiction;
        public long StowedCargoValueMinor;
        public int HaulerLaserCount;
        public int HaulerRotaryPdCount;
        public string HaulerDefenseRule = string.Empty;
        public List<SpaceEncounterActorRow> EncounterCast { get; } = new List<SpaceEncounterActorRow>();
        public string Status = "corridor_advisory";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckChartCommand = "+chart";
        public string CheckShipCommand = "+ship";
        public string PlanDirectCommand = string.Empty;
    }

    public sealed class ShipyardHullCommissionRow
    {
        public string HullId = string.Empty;
        public string Label = string.Empty;
        public string YardTier = "light";
        public int AlloysQty;
        public int PartsQty;
        public int WorkUnits;
        public int LeadTimeDaysTenths;
        public long BomCostMinor;
        public bool LocalYardEligible;
        public bool HoldCanSupply;
        public string QuoteCommand = string.Empty;
    }

    public sealed class ShipyardHullCommissionPlan
    {
        public string LocalPortId = string.Empty;
        public string LocalYardCapability = "none";
        public int LocalYardSlots;
        public long CashMinor;
        public int HoldAlloysTonnes;
        public int HoldPartsTonnes;
        public int LightHullCount;
        public int HeavyHullCount;
        public int EligibleHereCount;
        public List<ShipyardHullCommissionRow> Rows { get; } = new List<ShipyardHullCommissionRow>();
        public string RecommendedHullId = string.Empty;
        public string Status = "no_local_yard";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string QuoteBestHullCommand = string.Empty;
        public string CheckAlloysDepthCommand = "+market/depth tacsim:structural_alloys";
        public string PlanHeavyYardCommand = string.Empty;
    }

    // Wave QD: Ground Weapon Mount Craft-vs-Buyback & Beam Anti-Drone Refit Advisor
    public sealed class WeaponMountCraftRow
    {
        public string RecipeId = string.Empty;
        public string PartId = string.Empty;
        public string Label = string.Empty;
        public int WorkUnits;
        public int OutputQty;
        public int MassKg;
        public long BomCostMinor;
        public long BuybackUnitMinor;
        /// <summary>Units of the batch that the port buys now.</summary>
        public int SellableQty;
        public long BatchBuybackMinor;
        /// <summary>The buyback over the inputs, before the works fee.</summary>
        public long BatchOverInputsMinor;
        public long OverInputsPerWuMinor;
        public int CycleMs;
        public int DamagePerVolley;
        public int LoadRounds;
        public bool Affordable;
        public string RoleSummary = string.Empty;
        public string QuoteCommand = string.Empty;
    }

    public sealed class GroundWeaponMountCraftPlan
    {
        public long CashMinor;
        public int BeamArmorMultiplierPct;
        public int BeamInternalMultiplierPct;
        public int LaserHeatPerShot;
        public int LaserHeatCeiling;
        public string TopPerWuRecipeId = string.Empty;
        public long TopPerWuMinor;
        public string TopBatchRecipeId = string.Empty;
        public long TopBatchMinor;
        public List<WeaponMountCraftRow> Rows { get; } = new List<WeaponMountCraftRow>();
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string QuoteTopMarginCommand = "+works/quote mount_mg";
        public string QuoteLaserMountCommand = "+works/quote mount_laser";
    }

    // Wave QE: Interplanetary Corridor Matrix & Provisions Endurance Planner + Two-Stage Entanglement Relay Chain & Coverage Planner DTOs
    public sealed class InterplanetaryCorridorRow
    {
        public string ToPort = string.Empty;
        public string Label = string.Empty;
        public int TransitDaysTenths;
        public int SoloProvisionsNeededDays;
        public int TwoCrewProvisionsNeededDays;
        public bool SoloStoresCleared;
        public bool TwoCrewExceedsDrayLocker;
    }

    public sealed class InterplanetaryCorridorMatrixPlan
    {
        public int StoresCrewDays;
        public int DrayLockerMaxCrewDays;
        public int SoloClearedCount;
        /// <summary>The passages of the chart in view, the longest first.</summary>
        public List<InterplanetaryCorridorRow> Rows { get; } = new List<InterplanetaryCorridorRow>();
        public string Status = "stores_low";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckChartCommand = "+chart";
        public string PlanCoreLegCommand = string.Empty;
        public string CheckShipCommand = "+ship";
    }

    public sealed class RelayNetworkNodeRow
    {
        public string NodeId = string.Empty;
        public string Label = string.Empty;
        public int CoveredRoomCount;
        public int TrunkCapacityUnitsPerSec;
        public int TrunkBytesPerSec;
    }

    public sealed class TwoStageRelayChainPlan
    {
        public string LocalPortId = string.Empty;
        public bool AtLunaFoundry;
        public long AlloysAskMinor;
        public long BoardsAskMinor;
        public int Stage1BlankWorkUnits;
        public long Stage1BlankBomMinor;
        public string Stage1StowageRestriction = string.Empty;
        public int Stage2PairWorkUnits;
        public long Stage2AdditionalBomMinor;
        public int TotalChainWorkUnits;
        public int TotalChainDaysTenths;
        public long TotalChainBomMinor;
        public long RetailStandardDayMinor;
        public long RetailPriorityDayMinor;
        public long RetailSovereignDayMinor;
        public int TrunkCount;
        public bool TitanHasPublicRelay;
        public List<RelayNetworkNodeRow> Nodes { get; } = new List<RelayNetworkNodeRow>();
        public string Status = "remote_port_advisory";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckRelayPairCommand = "+relaypair";
        public string CheckRelayStockCommand = TacSimRelayFoundryAndMusterState.RelayStockReadCommand;
        public string CheckRelayFleetCommand = "+relayfleet";
    }

    // Wave QF: Power Plant Works Production & Refit Economics Advisor
    public sealed class PowerPlantWorksRow
    {
        public string RecipeId = string.Empty;
        public string PartId = string.Empty;
        public string Label = string.Empty;
        public int WorkUnits;
        public int OutputQty;
        public int MassKg;
        public long BomCostMinor;
        public long BuybackUnitMinor;
        /// <summary>Units of the batch that the port buys now.</summary>
        public int SellableQty;
        public long BatchBuybackMinor;
        /// <summary>The buyback over the inputs, before the works fee.</summary>
        public long BatchOverInputsMinor;
        public long OverInputsPerWuMinor;
        public bool Affordable;
        public string FittedHullsSummary = string.Empty;
        public string QuoteCommand = string.Empty;
    }

    public sealed class PowerPlantWorksEconomicsPlan
    {
        public long CashMinor;
        public int NonBuildablePlantCount;
        public string TopPerWuRecipeId = string.Empty;
        public long TopPerWuMinor;
        public List<PowerPlantWorksRow> Rows { get; } = new List<PowerPlantWorksRow>();
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string QuoteTopPlantCommand = "+works/quote plant_light";
        public string QuoteVehiclePlantCommand = "+works/quote plant_vehicle";
    }

    // Wave QG: Space Ordnance Works Production & Reload Cost Estimator + Corridor Passenger Fare Negotiation & Follow-Up Directory DTOs
    public sealed class SpaceOrdnanceWorksRow
    {
        public string RecipeId = string.Empty;
        public string GoodSlug = string.Empty;
        public string Label = string.Empty;
        public int WorkUnits;
        public int OutputQty;
        public long BatchBomMinor;
        public long CraftedUnitMinor;
        public long ReferenceUnitMinor;
        public long BatchRefValueMinor;
        public int DrayReloadUnits;
        public int CorvetteReloadUnits;
        public int HalcyonReloadUnits;
        public string TacticalRole = string.Empty;
        public string QuoteCommand = string.Empty;
    }

    public sealed class SpaceOrdnanceWorksPlan
    {
        public long AlloysAskMinor;
        public long CarbonOreAskMinor;
        public long VolatilesAskMinor;
        public long SharedBatchBomMinor;
        public long DrayFullPdVendorMinor;
        public long DrayFullPdCraftedMinor;
        public long CorvetteFullReloadVendorMinor;
        public long CorvetteFullReloadCraftedMinor;
        public List<SpaceOrdnanceWorksRow> Rows { get; } = new List<SpaceOrdnanceWorksRow>();
        public string Status = "works_ordnance_ready";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string QuotePdBoxCommand = "+works/quote pd_box";
        public string QuoteTorpedoCommand = "+works/quote torpedo";
    }

    public sealed class CorridorPassengerOpportunityRow
    {
        public string PassengerId = string.Empty;
        public string Name = string.Empty;
        public string OriginPortId = string.Empty;
        public string DestinationPortId = string.Empty;
        public string LoungeLocation = string.Empty;
        public long OpeningFareMinor;
        public long MaxFareMinor;
        /// <summary>Null, with the two nets, where the chart in view does not show the passage.</summary>
        public long? ProvisionsCostMinor;
        public long? OpeningNetMarginMinor;
        public long? MaxNetMarginMinor;
        public string FollowUpQuestTitle = string.Empty;
        public string FollowUpSummary = string.Empty;
        public bool IsAtCurrentPort;
    }

    public sealed class CorridorPassengerDirectoryPlan
    {
        public string LocalPortId = string.Empty;
        /// <summary>The days of stores for the local traveler, where the chart in view shows the passage.</summary>
        public int? DirectTransitDays;
        /// <summary>Both fares together, before the stores: no chart shows both passages.</summary>
        public long RoundTripMaxFareMinor;
        public CorridorPassengerOpportunityRow LocalTraveler;
        public List<CorridorPassengerOpportunityRow> Travelers { get; } = new List<CorridorPassengerOpportunityRow>();
        public string Status = "remote_corridor_advisory";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckPassageCommand = "+passage";
        public string CheckQuestCommand = "+quest";
        public string PlanPassageLegCommand = string.Empty;
    }

    // Wave QH: Dray-P Vehicle Bay Fit & Surface Sortie Pairing Planner
    public sealed class DrayPBayPairingRow
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public int MassTonnes;
        public int VolumeM3;
        public int MassMarginTonnes;
        public int VolumeMarginM3;
        public bool FitsBay;
        public int MaxTowTonnes;
        public string RoleSummary = string.Empty;
    }

    public sealed class DrayPBayPairingPlan
    {
        public string HullClass = string.Empty;
        public bool IsDrayP;
        public int DrayHoldTonnes;
        public int DrayHoldM3;
        public int DrayPHoldTonnes;
        public int DrayPHoldVolumeL;
        public int BaySlotLimit;
        public int BayMassLimitTonnes;
        public int BayVolumeLimitM3;
        public int RailPayloadCeilingKg;
        public int DrayPRailHeadroomKg;
        public int ValidPairingCount;
        public List<DrayPBayPairingRow> Pairings { get; } = new List<DrayPBayPairingRow>();
        public string Status = "hauler_refit_needed";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckTvCommand = "+tv";
        public string CheckShipCommand = "+ship";
        public string CheckCoopCommand = "+coop";
    }

    // Wave QJ: Outer-System Grand Arbitrage & Concord Relief Planner + Five-Port Bunkering, Provisions & Emergency Scarcity Atlas DTOs
    public sealed class OuterSystemArbitrageLegRow
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string OriginPortId = string.Empty;
        public string DestPortId = string.Empty;
        /// <summary>Null, with the margin a day, where the chart in view does not show the passage.</summary>
        public int? TransitDaysTenths;
        public string LoadMixSummary = string.Empty;
        public long GrossMarginMinor;
        public long PureSingleGoodBestMinor;
        public long MixBonusMinor;
        public long? MarginPerIcDayMinor;
        public string BuyerOrgSummary = string.Empty;
    }

    public sealed class OuterSystemArbitragePlan
    {
        public string LocalPortId = string.Empty;
        public bool AtLunaReliefOffice;
        public string ConcordReliefHullName = string.Empty;
        public string ConcordReliefUnit = string.Empty;
        public string ConcordReliefPrefix = "CF-H-";
        public long ConcordReliefStakeMinor;
        public long ConcordReliefBuyoutMinor;
        public int ConcordReliefSharePermille;
        public int ConcordReliefDormancyRealDays;
        public long TopSingleTripMarginMinor;
        public List<OuterSystemArbitrageLegRow> Legs { get; } = new List<OuterSystemArbitrageLegRow>();
        public string Status = "regional_arbitrage_ready";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckMarketCommand = "+market";
        public string PlanTopRunCommand = string.Empty;
        public string CheckDepthBoardsCommand = "+market/depth tacsim:instrument_boards";
    }

    public sealed class PortBunkeringAtlasRow
    {
        public string PortId = string.Empty;
        public string Label = string.Empty;
        public long? PropellantAskMinor;
        public long? ProvisionsAskMinor;
        public string EmergencyOrg;
        public int EmergencyRatioPermille;
        public string EmergencyGoodsSummary = string.Empty;
        public int ScarcityKPermille;
        public int ScarcityCapPermille;
        public long ImpoundReleaseFeeMinor;
        public bool IsCurrentPort;
    }

    public sealed class FivePortPriceAtlasPlan
    {
        public string LocalPortId = string.Empty;
        public string CheapestPropellantPortId = string.Empty;
        public long CheapestPropellantAskMinor;
        public string CostliestProvisionsPortId = string.Empty;
        public long CostliestProvisionsAskMinor;
        public long Locker120dFillSavingsVsTitanMinor;
        public long Tank40tBunkerSavingsAtTitanMinor;
        public long UniformImpoundReleaseFeeMinor;
        public List<PortBunkeringAtlasRow> Ports { get; } = new List<PortBunkeringAtlasRow>();
        public string Status = "inner_standard_port";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckMarketVendorsCommand = "+market/vendors";
        public string CheckPropellantDepthCommand = "+market/depth tacsim:propellant";
        public string CheckProvisionsDepthCommand = "+market/depth tacsim:provisions";
    }

    // Wave QL: Slack Line Persistent Crew Directory DTOs

    public sealed class SlackLineCrewOfferRow
    {
        public string NpcId = string.Empty;
        public string Name = string.Empty;
        public string LoungeRoom = string.Empty;
        public string MissionScope = string.Empty;
        public List<string> Duties { get; } = new List<string>();
        public bool CanMine;
        public bool CanRecover;
        public bool CanEscortCombat;
        public long UpfrontWageMinor;
        public string RoleSummary = string.Empty;
    }

    public sealed class SlackLineCrewDirectoryPlan
    {
        public string LocalPortId = string.Empty;
        public bool AtCeresSlackLinePort;
        public int CrewCount;
        public int MiningCapableCount;
        public int CommanderCapableCount;
        public int CombatEscortCount;
        public List<SlackLineCrewOfferRow> Crew { get; } = new List<SlackLineCrewOfferRow>();
        public string Status = "remote_hiring_advisory";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckSortieCrewCommand = "+sortie/crew";
        public string CheckTvCommand = "+tv";
    }

    // Wave QO: Space Combat Mount & Point-Defense Screen Calculator
    public sealed class SpaceCombatFitScreenRow
    {
        public string FitId = string.Empty;
        public string Label = string.Empty;
        public int Decoys;
        public int TorpedoMag;
        public int SpinalMag;
        public int SpinalMuzzleKms;
        public int RotaryCount;
        public int RotaryTotalMag;
        public int DefaultDefenseLasers;
        public bool StopsLoneTorpedoSalvoDefault;
        public string ScreenVerdict = string.Empty;
    }

    public sealed class SpaceCombatMountAndScreenPlan
    {
        public string ActiveHullClass = string.Empty;
        public int TorpedoSalvoSize;
        public int TorpedoWarheadDamage;
        public int TorpedoIntegrity;
        public int TorpedoReloadMs;
        public int LaserDefenseRangeKm;
        public int LaserDefenseCycleMs;
        public int LaserFalloffHalfKm;
        public int RotaryEnvelopeMeters;
        public int RotaryBurstDamage;
        public int SpinalDamage;
        public int SpinalStandardMuzzleKms;
        public int SpinalRaiderMuzzleKms;
        public List<SpaceCombatFitScreenRow> Fits { get; } = new List<SpaceCombatFitScreenRow>();
        public string Status = "hauler_screen_leaks";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckShipCommand = "+ship";
        public string QuotePdBoxCommand = "+works/quote pd_box";
        public string QuoteTorpedoCommand = "+works/quote torpedo";
    }

    // Wave QS: Six-Port Institutional Liquidity & Buyer Solvency Atlas + Six-Port Signatory & Desk NPC Directory DTOs
    public sealed class PortLiquidityAtlasRow
    {
        public string PortId = string.Empty;
        public string Label = string.Empty;
        public int OrgCount;
        public long TotalCapitalMajor;
        public string LeadBuyerOrgId = string.Empty;
        public long LeadBuyerCapitalMajor;
        public string LiquidityWarning;
        public bool IsCurrentPort;
    }

    public sealed class PortOrgLiquidityPlan
    {
        public string LocalPortId = string.Empty;
        public int TotalOrgCount;
        public long TotalSystemCapitalMajor;
        public int CeresLiquiditySharePct;
        public string DeepestSingleBuyerOrgId = string.Empty;
        public long DeepestSingleBuyerCapitalMajor;
        public List<PortLiquidityAtlasRow> Ports { get; } = new List<PortLiquidityAtlasRow>();
        public string Status = "deep_liquidity_port";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckMarketCommand = "+market";
        public string CheckVendorsCommand = "+market/vendors";
        public string CheckChartCommand = "+chart";
    }

    public sealed class PortCastDeskRow
    {
        public string PortId = string.Empty;
        public string Label = string.Empty;
        public int NpcCount;
        public string ExchangeContacts = string.Empty;
        public string ReceivingContacts = string.Empty;
        public string SupplyAndDockContacts = string.Empty;
        public string LoungeAndRegistryContacts = string.Empty;
        public bool IsCurrentPort;
    }

    public sealed class SixPortCastDirectoryPlan
    {
        public string LocalPortId = string.Empty;
        public int TotalNamedNpcs;
        public PortCastDeskRow CurrentPortEntry;
        public List<PortCastDeskRow> Ports { get; } = new List<PortCastDeskRow>();
        public string Status = "cast_directory_ready";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckVendorsCommand = "+market/vendors";
        public string CheckQuestCommand = "+quest";
        public string CheckPassageCommand = "+passage";
    }

    public sealed class OuterSystemBodyRow
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string OuterKind = string.Empty;
        public string ParentBody = string.Empty;
        public int SurfaceMg;
        public int RadiusKm;
        public float OrbitAu;
        public float PeriodDays;
        public string Zone = string.Empty;
        public string OreFamilies = string.Empty;
        public bool DrayLandable;
        public bool CorvetteLandable;
    }

    public sealed class OuterSystemBodiesAtlasPlan
    {
        public string HullClass = string.Empty;
        public int TotalBodyCount;
        public int ClusterCount;
        public int OuterMoonCount;
        public int IceGiantCount;
        public int DrayLandableCount;
        public int CorvetteLandableCount;
        public int CurrentHullLandableCount;
        public List<OuterSystemBodyRow> Bodies { get; } = new List<OuterSystemBodyRow>();
        public string Status = "clusters_only_ceiling";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckChartCommand = "+chart";
        public string CheckShipCommand = "+ship";
        public string CheckSurveyCommand = "+survey";
    }

    public sealed class ShipInteriorLayoutRow
    {
        public string HullId = string.Empty;
        public string Label = string.Empty;
        public int DryMassT;
        public int Berths;
        public int WalkableRoomCount;
        public bool HasVehicleBay;
        public bool HasRelayRoom;
        public int CargoMassT;
        public float CargoVolumeM3;
        public int PropellantMassT;
        public int ProvisionsCrewDays;
        public string LayoutNote = string.Empty;
    }

    public sealed class ShipInteriorAndStowagePlan
    {
        public string ActiveHullClass = string.Empty;
        public int SpacecraftCount;
        public int DrayToDrayPCargoTradeoffT;
        public float DrayToDrayPCargoTradeoffM3;
        public int HalcyonCrewDays;
        public int HalcyonBerths;
        public ShipInteriorLayoutRow ActiveEntry;
        public List<ShipInteriorLayoutRow> Hulls { get; } = new List<ShipInteriorLayoutRow>();
        public string Status = "bulk_only_hull";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckShipCommand = "+ship";
        public string CheckPassageCommand = "+passage";
    }

    public sealed class WorkshopLaborOperationRow
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public int BaseCostMinor;
        public float BaseCostCr;
        public int DurationIcSeconds;
        public float DurationIcHours;
        public string Note = string.Empty;
    }

    public sealed class WorkshopLaborTariffPlan
    {
        public string LocalPortId = "ceres";
        public int LocalMultiplierPermille;
        public int BaseHourlyRateCr;
        public int MinMultiplierPermille;
        public int MaxMultiplierPermille;
        public int BayRefitFeeCeilingCr;
        public int LocalRefitCostCr;
        public List<WorkshopLaborOperationRow> Operations { get; } = new List<WorkshopLaborOperationRow>();
        public string Status = "premium_rate_workshop";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckMarketCommand = "+market";
    }

    public sealed class RelayTrunkNodeRow
    {
        public string NodeId = string.Empty;
        public string Label = string.Empty;
        public int CoveredRoomCount;
        public string TrunkPairId;
        public int CapacityUnitsPerSec;
        public string CoverageNote = string.Empty;
    }

    public sealed class RelayTrunkCoveragePlan
    {
        public string LocalPortId = "ceres";
        public int FixedTrunkPairCount;
        public int FixedNodeCount;
        public int TotalCoveredRooms;
        public int TrunkUnitsPerIcSec;
        public int TrunkBytesPerIcSec;
        public int BlankWorkUnits;
        public int PrivatePairWorkUnits;
        public bool IsLocalPortCovered;
        public List<RelayTrunkNodeRow> Nodes { get; } = new List<RelayTrunkNodeRow>();
        public string Status = "covered_by_fixed_trunk";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckRelayPairCommand = "+relaypair";
        public string CheckRelayFleetCommand = "+relayfleet";
        public string CheckChartCommand = "+chart";
    }

    public sealed class SpaceRcsFitRow
    {
        public string FitId = string.Empty;
        public string Label = string.Empty;
        public int Decoys;
        public int TransMmpsPerFrame;
        public int ClosureMmpsPerFrame;
        public int AttitudeMdegPerFrame;
        public int RollMdegPerFrame;
        public int KgPerPulseBatch;
        public int TorpedoMag;
        public int SpinalMag;
        public int PdRoundsTotal;
        public string FitNote = string.Empty;
    }

    public sealed class SpaceRcsAndMagazinePlan
    {
        public string ActiveHullClass = string.Empty;
        public int SpaceFitCount;
        public string MostAgileFitId = string.Empty;
        public int HalcyonSpinalMag;
        public int HalcyonTorpedoMag;
        public int HalcyonPdRoundsTotal;
        public int DrayPTransAdvantageMmps;
        public SpaceRcsFitRow ActiveEntry;
        public List<SpaceRcsFitRow> Fits { get; } = new List<SpaceRcsFitRow>();
        public string Status = "hauler_defense_fit";
        public string StatusLabel = string.Empty;
        public string AdvisoryNote = string.Empty;
        public string CheckShipCommand = "+ship";
        public string CheckMarketCommand = "+market";
    }
}
