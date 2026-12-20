using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TacSim.World;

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

    public struct JobCardEconomics
    {
        public double PayMajor;
        public long BondMinor;
        public int BondRoiPct;
        public int HaulTonnes;
        public int PayPerTonneCr;
        public string DestinationPortId;
        public string DestinationPortLabel;
        public bool IsRouteSynergy;
        public string SynergyReason;
        public bool HasHoldCheck;
        public bool FitsHold;
        public int HoldDeficitTonnes;
        public string HoldFitText;
        public bool HasBondCheck;
        public bool AffordsBond;
        public long BondDeficitMinor;
        public string BondFitText;
        public bool MissingHull;
        public bool IsTakeable;
    }

    public sealed class RankedJobBoardCard
    {
        public ParsedJobBoardCard Card;
        public JobCardEconomics Economics;
        public int OriginalIndex;
    }

    public enum IndustryOrderPhase
    {
        NeedsBill = 0,
        Queued = 1,
        Running = 2,
        Ready = 3,
        Closed = 4
    }

    public struct IndustryOrderShortfall
    {
        public string GoodSlug;
        public int RequiredQty;
    }

    public struct IndustryOrderHoldDelivery
    {
        public string GoodSlug;
        public int DeliverQty;
        public int RequiredQty;
        public string Label;
        public string Command;
    }

    public sealed class IndustryOrderBillAudit
    {
        public readonly List<IndustryOrderHoldDelivery> Deliveries = new List<IndustryOrderHoldDelivery>();
        public string DeliverAllLabel = string.Empty;
        public readonly List<string> DeliverAllCommands = new List<string>();
        public long FullBillAskMinor;
        public long HoldSavingsMinor;
        public long NextLineAskMinor;
        public bool HasPricedShortfall;
        public bool CanAffordNextLine = true;
        public long NextLineShortfallMinor;
        public long FullBillShortfallMinor;
        public bool IsCancelPastHalf;
        public string SummaryBadge = string.Empty;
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
        public List<IndustryOrderShortfall> Shortfalls = new List<IndustryOrderShortfall>();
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
        public const int MaxOrders = 16;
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

    public sealed class ParsedActiveContractCard
    {
        public string Kind = string.Empty; // Haul | Escort | Survey | Retrieval
        public string ContractId = string.Empty;
        public string Title = string.Empty;
        public string Stage = string.Empty;
        public string DestinationPort = string.Empty;
        public string PrimaryLabel = string.Empty;
        public string PrimaryCommand = string.Empty;
        public string SecondaryLabel = string.Empty;
        public string SecondaryCommand = string.Empty;
        public bool IsUrgentOrActive;
    }

    public sealed class ParsedPersonalListingCard
    {
        public string ListingId = string.Empty;
        public bool IsBid;
        public string ItemName = string.Empty;
        public string QuantityText = string.Empty;
        public string UnitPriceText = string.Empty;
        public string Venue = string.Empty;
        public string WithdrawCommand = string.Empty;
        public string InspectCommand = string.Empty;
        public bool IsPrivate;
        public string OrgLabel = string.Empty;
    }

    // Wave NX: Inventory Lot Inspector (`@inv/lots`, `@inv/lot`) and Market Directory (`+market/show`, `+market/vendors`) models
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

    public sealed class ParsedListingShowDetail
    {
        public string ListingId = string.Empty;
        public bool IsBid;
        public string ItemName = string.Empty;
        public string QuantityText = string.Empty;
        public string UnitPriceText = string.Empty;
        public string Venue = string.Empty;
        public string ShopName = string.Empty;
        public bool IsPrivate;
        public string SupplyText = string.Empty;
    }

    public sealed class ParsedMarketVendorRow
    {
        public string VendorId = string.Empty;
        public string Name = string.Empty;
        public string Venue = string.Empty;
    }

    public sealed class ParsedMarketDirectoryView
    {
        public ParsedListingShowDetail ListingDetail;
        public readonly List<ParsedMarketVendorRow> Vendors = new List<ParsedMarketVendorRow>();
        public bool EmptyVendors;
        public string Notice = string.Empty;
    }

    public sealed class ParsedOpenQuoteCard
    {
        public string QuoteId = string.Empty;
        public string Summary = string.Empty;
        public string StateText = string.Empty;
        public bool IsOpen;
        public int Quantity;
        public long TotalMinor;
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
        public string Notice = string.Empty;
        public bool EmptyListings;
        public bool EmptyOrders;
        public readonly List<ParsedPersonalListingCard> Listings = new List<ParsedPersonalListingCard>();
        public readonly List<ParsedOpenQuoteCard> Quotes = new List<ParsedOpenQuoteCard>();
    }

    /// <summary>
    /// Wave B (P0): Deterministic parsers turning `+market/jobs`, `+sortie/crew`, `+works`, `+yard`,
    /// and `+debts` server replies into structured interactive cards with direct 1-click actions.
    /// </summary>
    public static partial class TacSimEconomyParsers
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

        // Review B-18: Fines in grace contain `(about N real hours)` before `(+debts/pay ID)` (`tacsim/src/port/record.rs:350`).
        private static readonly Regex RxFineLine = new Regex(
            @"fine\s+#(\d+)\s+of\s+([^,]+),\s*(past its grace|due).*?\(\+debts/pay\s+\d+\)",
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

        // Wave G: `+haul`, `+escort`, `+survey`, `+salvage/jobs`, `+market/mine`, `+market/orders`
        private static readonly Regex RxHaulRow = new Regex(
            @"^([A-Za-z0-9_#-]+)\s+(\d+)\s+(.+?)\s+on\s+hire\s+from\s+(.+?)\s+to\s+([^:]+):\s*(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxEscortRow = new Regex(
            @"^([A-Za-z0-9_#-]+)\s+([^,]+),\s*escorted\s+on\s+([^:]+):\s*(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxSurveyRow = new Regex(
            @"^([a-z0-9][a-z0-9_-]{1,31}):\s+(.+?),\s+block\s+([A-Z])\s+[—-]\s+([^,]+),\s+(\d+)\s+IC\s+days;\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxRetrievalRow = new Regex(
            @"^([A-Za-z0-9_#-]+)\s+(.+?)\s+[—-]\s+lies\s+([^;]+);\s*to\s+([^;]+);\s*fee\s+([^;]+);\s*(\d+)\s+IC\s+days\s+left(.*)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxMineBidRow = new Regex(
            @"^#(\d+)\s+(.+?)\s+[—-]\s+wanted\s+(\d+)\s+[×x]\s+(.+?)\s+\[([^\]]+)\](.*)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxMineAskRow = new Regex(
            @"^#(\d+)\s+(.+?)\s+[—-]\s+(\d+)\s+[×x]\s+(.+?)\s+\[([^\]]+)\](.*)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxMineCountRow = new Regex(
            @"^You\s+hold\s+(\d+)\s+of\s+the\s+(\d+)\s+listings",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxOpenQuoteRow = new Regex(
            @"^#(\d+)\s+(\d+\s+[×x]\s+.+?\s+=\s+[^—]+?)\s+[—-]\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // Review B-58 / Wave NX: Server `+market/post` & `+market/bid` usage/refusal/confirmation notices.
        private static readonly Regex RxPersonalMarketNotice = new Regex(
            @"^(?:Usage:\s*\+market/(?:post|bid)\b|No such (?:lot|vault|player|listing)\.|That lot is\b|Only a titled object or inventory lot\b|You don't hold\b|You do not act for\b|Listing fee\b|Listed for sale as #\d+|Put the .+ up for sale as #\d+|Bid #\d+:)",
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
        private static readonly Regex RxMarketShowSupply = new Regex(
            @"^supply:\s*(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxMarketVendorRow = new Regex(
            @"^#(\d+)\s+([^—\n]+?)\s+[—-]\s+([a-z0-9_.-]+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxMarketShowShop = new Regex(
            @"\bat\s+([^(]+?)(?:\s*\(|$)",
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

        private static readonly Regex RxJobPayNumber = new Regex(@"([\d,]+(?:\.\d+)?)", RegexOptions.Compiled);
        // Review B-66: Real server haul subject (`crates/tacsim/src/services/haul.rs:1611-1615`):
        // `carry {qty} {label} to {venue_name}[ (duty ...)][ [OP]]`
        private static readonly Regex RxHaulCarrySubject = new Regex(@"\bcarry\s+(\d+)\s+(.+?)\s+to\s+([^([]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxHaulTonnesExplicit = new Regex(@"\b(\d+)\s*(?:t\b|tonnes?\b)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxHaulTonnesLeading = new Regex(@"^\s*(\d+)\s+[a-z]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxJobDestTo = new Regex(@"\bto\s+([^([]{2,48})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Dictionary<string, double> DefaultGoodUnitMassKg = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["metals"] = 1000.0, ["metal concentrate"] = 1000.0,
            ["volatiles"] = 1000.0, ["water ice"] = 1000.0,
            ["structural_alloys"] = 1000.0, ["structural alloy stock"] = 1000.0,
            ["industrial_parts"] = 1000.0, ["yard fittings, crated"] = 1000.0, ["yard fittings"] = 1000.0,
            ["propellant"] = 1000.0, ["reaction mass"] = 1000.0,
            ["provisions"] = 4.0, ["voyage provisions"] = 4.0,
            ["instrument_boards"] = 1000.0, ["instrument boards, crated"] = 1000.0, ["instrument boards"] = 1000.0,
            ["carbon_feedstock"] = 1000.0, ["carbon billet, pressed"] = 1000.0, ["carbon billet"] = 1000.0,
            ["metal_ore"] = 1000.0, ["metal ore, run-of-mine"] = 1000.0, ["metal ore"] = 1000.0,
            ["ice_ore"] = 1000.0, ["ice ore, run-of-mine"] = 1000.0, ["ice ore"] = 1000.0,
            ["carbon_ore"] = 1000.0, ["carbon ore, run-of-mine"] = 1000.0, ["carbon ore"] = 1000.0,
            ["strategic_ore"] = 1000.0, ["strategic ore, run-of-mine"] = 1000.0, ["strategic ore"] = 1000.0,
            ["ammo_ap_30"] = 1.0, ["30 mm ap rounds"] = 1.0,
            ["ammo_ball_762"] = 3.0, ["7.62 mm ball, boxed"] = 3.0,
            ["ammo_he_105"] = 21.0, ["105 mm he rounds"] = 21.0,
            ["ammo_missile"] = 50.0, ["anti-armor missiles, canistered"] = 50.0,
            ["torpedo"] = 400.0, ["space torpedoes, canistered"] = 400.0,
            ["spinal_round"] = 120.0, ["spinal gun rounds"] = 120.0,
            ["pd_box"] = 80.0, ["point-defense rounds, boxed"] = 80.0,
            ["relay_blank"] = 1200.0, ["relay blanks, crated"] = 1200.0,
            ["105 mm cannon mount"] = 2400.0, ["30 mm autocannon mount"] = 500.0,
            ["laser mount, mark 1"] = 1200.0, ["long-range missile rack"] = 800.0,
            ["coaxial machine gun"] = 40.0, ["visual sight, mark 1"] = 90.0,
            ["thermal sight, mark 1"] = 130.0, ["jamming pod, mark 1"] = 160.0,
            ["counter-jamming pod, mark 1"] = 120.0, ["light power plant"] = 300.0,
            ["vehicle power plant"] = 1800.0, ["walker power plant"] = 2500.0,
            ["hauler power plant"] = 30000.0, ["doctrine core module"] = 150.0,
            ["line core module"] = 250.0, ["command core module"] = 500.0,
        };

        private static readonly Dictionary<string, double> DefaultGoodUnitVolumeL = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["metals"] = 400.0, ["metal concentrate"] = 400.0,
            ["volatiles"] = 1400.0, ["water ice"] = 1400.0,
            ["structural_alloys"] = 300.0, ["structural alloy stock"] = 300.0,
            ["industrial_parts"] = 2300.0, ["yard fittings, crated"] = 2300.0, ["yard fittings"] = 2300.0,
            ["propellant"] = 1000.0, ["reaction mass"] = 1000.0,
            ["provisions"] = 10.0, ["voyage provisions"] = 10.0,
            ["instrument_boards"] = 2550.0, ["instrument boards, crated"] = 2550.0, ["instrument boards"] = 2550.0,
            ["carbon_feedstock"] = 600.0, ["carbon billet, pressed"] = 600.0, ["carbon billet"] = 600.0,
            ["metal_ore"] = 500.0, ["metal ore, run-of-mine"] = 500.0, ["metal ore"] = 500.0,
            ["ice_ore"] = 1000.0, ["ice ore, run-of-mine"] = 1000.0, ["ice ore"] = 1000.0,
            ["carbon_ore"] = 1200.0, ["carbon ore, run-of-mine"] = 1200.0, ["carbon ore"] = 1200.0,
            ["strategic_ore"] = 600.0, ["strategic ore, run-of-mine"] = 600.0, ["strategic ore"] = 600.0,
            ["ammo_ap_30"] = 1.0, ["30 mm ap rounds"] = 1.0,
            ["ammo_ball_762"] = 3.0, ["7.62 mm ball, boxed"] = 3.0,
            ["ammo_he_105"] = 30.0, ["105 mm he rounds"] = 30.0,
            ["ammo_missile"] = 100.0, ["anti-armor missiles, canistered"] = 100.0,
            ["torpedo"] = 500.0, ["space torpedoes, canistered"] = 500.0,
            ["spinal_round"] = 120.0, ["spinal gun rounds"] = 120.0,
            ["pd_box"] = 80.0, ["point-defense rounds, boxed"] = 80.0,
            ["relay_blank"] = 2000.0, ["relay blanks, crated"] = 2000.0,
            ["105 mm cannon mount"] = 2400.0, ["30 mm autocannon mount"] = 500.0,
            ["laser mount, mark 1"] = 1200.0, ["long-range missile rack"] = 800.0,
            ["coaxial machine gun"] = 40.0, ["visual sight, mark 1"] = 90.0,
            ["thermal sight, mark 1"] = 130.0, ["jamming pod, mark 1"] = 160.0,
            ["counter-jamming pod, mark 1"] = 120.0, ["light power plant"] = 300.0,
            ["vehicle power plant"] = 1800.0, ["walker power plant"] = 2500.0,
            ["hauler power plant"] = 30000.0, ["doctrine core module"] = 150.0,
            ["line core module"] = 250.0, ["command core module"] = 500.0,
        };

        private static readonly Dictionary<string, string> DefaultGoodStowage = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["propellant"] = "stow.propellant", ["reaction mass"] = "stow.propellant",
            ["provisions"] = "stow.provisions", ["voyage provisions"] = "stow.provisions",
            ["metal_ore"] = "stow.ore", ["metal ore, run-of-mine"] = "stow.ore", ["metal ore"] = "stow.ore",
            ["ice_ore"] = "stow.ore", ["ice ore, run-of-mine"] = "stow.ore", ["ice ore"] = "stow.ore",
            ["carbon_ore"] = "stow.ore", ["carbon ore, run-of-mine"] = "stow.ore", ["carbon ore"] = "stow.ore",
            ["strategic_ore"] = "stow.ore", ["strategic ore, run-of-mine"] = "stow.ore", ["strategic ore"] = "stow.ore",
        };

        private static (double massKg, double volumeL, string stowage) ResolveHaulGoodSpec(
            string rawGoodText,
            Func<string, double> resolveGoodMassKg,
            Func<string, (double massKg, double volumeL, string stowage)> resolveGoodSpec = null)
        {
            string clean = (rawGoodText ?? string.Empty).Trim().ToLowerInvariant();
            if (clean.StartsWith("tacsim:", StringComparison.Ordinal)) clean = clean.Substring(7);
            if (string.IsNullOrEmpty(clean)) return (1000.0, 1000.0, "stow.bulk");
            int commaIdx = clean.IndexOf(',');
            string slugGuess = (commaIdx >= 0 ? clean.Substring(0, commaIdx) : clean).Trim().Replace('-', '_').Replace(' ', '_');
            while (slugGuess.Contains("__")) slugGuess = slugGuess.Replace("__", "_");

            double massKg = 0.0;
            double volumeL = 0.0;
            string stowage = string.Empty;

            if (resolveGoodSpec != null)
            {
                var spec = resolveGoodSpec(clean);
                if (spec.massKg <= 0.0 && spec.volumeL <= 0.0 && string.IsNullOrEmpty(spec.stowage))
                    spec = resolveGoodSpec(slugGuess);
                massKg = spec.massKg;
                volumeL = spec.volumeL;
                stowage = (spec.stowage ?? string.Empty).Trim().ToLowerInvariant();
            }
            if (massKg <= 0.0 && resolveGoodMassKg != null)
            {
                double m = resolveGoodMassKg(clean);
                if (m <= 0.0) m = resolveGoodMassKg(slugGuess);
                massKg = m;
            }
            if (massKg <= 0.0)
            {
                if (DefaultGoodUnitMassKg.TryGetValue(clean, out double byClean)) massKg = byClean;
                else if (DefaultGoodUnitMassKg.TryGetValue(slugGuess, out double bySlug)) massKg = bySlug;
                else massKg = 1000.0;
            }
            if (volumeL <= 0.0)
            {
                if (DefaultGoodUnitVolumeL.TryGetValue(clean, out double byCleanV)) volumeL = byCleanV;
                else if (DefaultGoodUnitVolumeL.TryGetValue(slugGuess, out double bySlugV)) volumeL = bySlugV;
                else volumeL = massKg;
            }
            if (string.IsNullOrEmpty(stowage))
            {
                if (DefaultGoodStowage.TryGetValue(clean, out string byCleanS)) stowage = byCleanS;
                else if (DefaultGoodStowage.TryGetValue(slugGuess, out string bySlugS)) stowage = bySlugS;
                else stowage = "stow.bulk";
            }
            return (massKg, volumeL, stowage);
        }

        private static string FormatTonnesCompact(double tonnes)
        {
            if (tonnes <= 0.0 || double.IsNaN(tonnes) || double.IsInfinity(tonnes)) return "0";
            if (tonnes < 1.0)
            {
                string s = tonnes.ToString("0.##", CultureInfo.InvariantCulture);
                return string.IsNullOrEmpty(s) ? "0.01" : s;
            }
            double rounded = Math.Round(tonnes, 1, MidpointRounding.AwayFromZero);
            return Math.Abs(rounded - Math.Truncate(rounded)) < 0.001
                ? ((long)Math.Truncate(rounded)).ToString(CultureInfo.InvariantCulture)
                : rounded.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static bool HullClassRejectsOreStowage(string hullClass, string hullUnit)
        {
            string cls = (hullClass ?? string.Empty).Trim().ToLowerInvariant();
            string unit = (hullUnit ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(cls) && string.IsNullOrEmpty(unit)) return false;
            if (cls.Contains("dray-p") || cls.Contains("prospector") || cls.Contains("lifter") ||
                unit.Contains("dray_p") || unit.Contains("lifter"))
                return false;
            return true;
        }

        private static double ResolveHaulGoodUnitMassKg(string rawGoodText, Func<string, double> resolveGoodMassKg)
        {
            return ResolveHaulGoodSpec(rawGoodText, resolveGoodMassKg).massKg;
        }

        /// <summary>
        /// Review B-66: Canonical venue table matching shipped server ports and surface sites
        /// (`crates/tacsim/content/lane/ceres_phobos.json`).
        /// </summary>
        public static string NormalizeJobPortToken(string raw, out string displayLabel)
        {
            displayLabel = string.Empty;
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string low = raw.Trim().ToLowerInvariant();
            if (low == "stickney" || low.Contains("stickney") || low == "phobos")
            {
                displayLabel = "Stickney Yards";
                return "stickney";
            }
            if (low == "ceres" || low.Contains("ceres") || low.Contains("ceres_freeport") ||
                (low.Contains("freeport") && !low.Contains("commons")))
            {
                displayLabel = "Ceres Freeport";
                return "ceres";
            }
            if (low == "luna" || low.Contains("aitken") || low.Contains("luna_port"))
            {
                displayLabel = "Aitken Highport";
                return "luna";
            }
            if (low == "deimos" || low.Contains("voltaire") || low.Contains("deimos_port"))
            {
                displayLabel = "Voltaire Anchorage";
                return "deimos";
            }
            if (low == "isidis" || low.Contains("isidis") || low.Contains("mars_port"))
            {
                displayLabel = "Isidis Concession";
                return "isidis";
            }
            if (low == "titan" || low.Contains("ligeia") || low.Contains("titan_port"))
            {
                displayLabel = "Ligeia Terminal";
                return "titan";
            }
            if (low == "commons" || low.Contains("freeport commons") || low.Contains("ceres_commons"))
            {
                displayLabel = "Freeport Commons";
                return "commons";
            }
            if (low == "kerwan" || low.Contains("kerwan"))
            {
                displayLabel = "Kerwan Floor";
                return "kerwan";
            }
            if (low == "ahuna" || low.Contains("ahuna"))
            {
                displayLabel = "Ahuna Flank";
                return "ahuna";
            }
            if (low == "juling" || low.Contains("juling"))
            {
                displayLabel = "Juling Shadow";
                return "juling";
            }
            if (low == "occator" || low.Contains("occator"))
            {
                displayLabel = "Occator Rim";
                return "occator";
            }
            if (low == "rheasilvia" || low.Contains("rheasilvia"))
            {
                displayLabel = "Rheasilvia Commons";
                return "rheasilvia";
            }
            if (low == "urvara" || low.Contains("urvara"))
            {
                displayLabel = "Urvara Reach";
                return "urvara";
            }
            return string.Empty;
        }

        /// <summary>
        /// Wave MG / Review B-66: Evaluates job contract unit yield (<c>cr/t</c>), route synergy against the
        /// captain's selected route or stowed cargo destination, and ship hold capacity fit,
        /// ranking route-synergy contracts first and computing a stackable synergy payout summary.
        /// </summary>
        public static List<RankedJobBoardCard> EvaluateAndRankJobCards(
            IReadOnlyList<ParsedJobBoardCard> cards,
            string selectedDestPort,
            string bestCargoDestPort,
            int freeHoldTonnes,
            bool hasHoldCapacity,
            out string synergySummary)
        {
            return EvaluateAndRankJobCards(
                cards,
                selectedDestPort,
                bestCargoDestPort,
                freeHoldTonnes,
                hasHoldCapacity,
                0L,
                out synergySummary,
                null,
                hasKnownBalance: false);
        }

        public static List<RankedJobBoardCard> EvaluateAndRankJobCards(
            IReadOnlyList<ParsedJobBoardCard> cards,
            string selectedDestPort,
            string bestCargoDestPort,
            int freeHoldTonnes,
            bool hasHoldCapacity,
            long availCreditsMinor,
            out string synergySummary,
            Func<string, double> resolveGoodMassKg = null,
            bool? hasKnownBalance = null,
            long? freeHoldKg = null,
            long? freeHoldL = null,
            long? freeTankKg = null,
            int? freeStoresDays = null,
            string hullClass = null,
            string hullUnit = null,
            string activeHullRef = null,
            Func<string, (double massKg, double volumeL, string stowage)> resolveGoodSpec = null)
        {
            synergySummary = string.Empty;
            var ranked = new List<RankedJobBoardCard>();
            if (cards == null || cards.Count == 0) return ranked;

            string selPort = NormalizeJobPortToken(selectedDestPort, out string selLabel);
            string cargoPort = NormalizeJobPortToken(bestCargoDestPort, out string cargoLabel);
            int safeFreeHold = Math.Max(0, freeHoldTonnes);
            long safeFreeHoldKg = freeHoldKg.HasValue && freeHoldKg.Value >= 0L
                ? freeHoldKg.Value
                : (long)safeFreeHold * 1000L;
            bool hasVolumeCheck = freeHoldL.HasValue && freeHoldL.Value >= 0L;
            long safeFreeHoldL = hasVolumeCheck ? freeHoldL.Value : 0L;
            bool hasTankCheck = freeTankKg.HasValue && freeTankKg.Value >= 0L;
            long safeFreeTankKg = hasTankCheck ? freeTankKg.Value : 0L;
            bool hasStoresCheck = freeStoresDays.HasValue && freeStoresDays.Value >= 0;
            int safeFreeStoresDays = hasStoresCheck ? freeStoresDays.Value : 0;
            bool rejectsOre = HullClassRejectsOreStowage(hullClass, hullUnit);
            // Review B-157: When balance is explicitly known (even 0.00cr), enforce bond check against 0.
            bool balanceKnown = hasKnownBalance.HasValue ? hasKnownBalance.Value : availCreditsMinor > 0L;
            long safeAvailCredits = Math.Max(0L, availCreditsMinor);

            int synergyCount = 0;
            double synergyPayTotal = 0.0;
            string synergyPortLabel = !string.IsNullOrEmpty(cargoLabel) ? cargoLabel : selLabel;

            for (int i = 0; i < cards.Count; i++)
            {
                var card = cards[i];
                if (card == null) continue;
                var econ = new JobCardEconomics();

                var pm = RxJobPayNumber.Match(card.PayText ?? string.Empty);
                if (pm.Success && double.TryParse(pm.Groups[1].Value.Replace(",", string.Empty), NumberStyles.Float, CultureInfo.InvariantCulture, out double payVal) && payVal > 0.0)
                    econ.PayMajor = payVal;

                bool isHaul = !string.IsNullOrEmpty(card.Kind) &&
                    card.Kind.IndexOf("haul", StringComparison.OrdinalIgnoreCase) >= 0;
                double haulMassKgExact = 0.0;
                double haulMassTonnesExact = 0.0;
                double haulVolumeLExact = 0.0;
                int haulQtyUnits = 0;
                string haulStowage = "stow.bulk";
                string carryDestRaw = null;
                if (isHaul && !string.IsNullOrEmpty(card.Subject))
                {
                    var cm = RxHaulCarrySubject.Match(card.Subject);
                    if (cm.Success &&
                        int.TryParse(cm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int qtyUnits) &&
                        qtyUnits > 0)
                    {
                        var spec = ResolveHaulGoodSpec(cm.Groups[2].Value, resolveGoodMassKg, resolveGoodSpec);
                        carryDestRaw = cm.Groups[3].Value;
                        if (spec.massKg > 0.0)
                        {
                            haulQtyUnits = qtyUnits;
                            haulMassKgExact = qtyUnits * spec.massKg;
                            haulMassTonnesExact = haulMassKgExact / 1000.0;
                            haulVolumeLExact = qtyUnits * spec.volumeL;
                            haulStowage = spec.stowage;
                            econ.HaulTonnes = haulMassTonnesExact >= 1.0 ? (int)Math.Ceiling(haulMassTonnesExact) : 1;
                        }
                    }
                    else
                    {
                        var tm = RxHaulTonnesExplicit.Match(card.Subject);
                        if (!tm.Success) tm = RxHaulTonnesLeading.Match(card.Subject);
                        if (tm.Success && int.TryParse(tm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int t) && t > 0)
                        {
                            econ.HaulTonnes = t;
                            haulMassTonnesExact = t;
                            haulMassKgExact = t * 1000.0;
                            haulQtyUnits = t;
                            string goodHint = Regex.Replace(card.Subject, @"^\s*\d+\s*(?:t\b|tonnes?\b)?\s*", string.Empty, RegexOptions.IgnoreCase);
                            int toIdx = goodHint.IndexOf(" to ", StringComparison.OrdinalIgnoreCase);
                            if (toIdx >= 0) goodHint = goodHint.Substring(0, toIdx);
                            var spec = ResolveHaulGoodSpec(goodHint.Trim(), resolveGoodMassKg, resolveGoodSpec);
                            haulVolumeLExact = t * spec.volumeL;
                            haulStowage = spec.stowage;
                        }
                    }
                }

                if (econ.PayMajor > 0.0 && haulMassTonnesExact > 0.0)
                    econ.PayPerTonneCr = Math.Max(1, (int)Math.Round(econ.PayMajor / haulMassTonnesExact, MidpointRounding.AwayFromZero));

                string destId = string.Empty;
                string destLbl = string.Empty;
                if (!string.IsNullOrEmpty(carryDestRaw))
                    destId = NormalizeJobPortToken(carryDestRaw, out destLbl);
                if (string.IsNullOrEmpty(destId) && !string.IsNullOrEmpty(card.Subject))
                {
                    var dm = RxJobDestTo.Match(card.Subject);
                    if (dm.Success)
                        destId = NormalizeJobPortToken(dm.Groups[1].Value, out destLbl);
                    if (string.IsNullOrEmpty(destId))
                        destId = NormalizeJobPortToken(card.Subject, out destLbl);
                }
                econ.DestinationPortId = destId;
                econ.DestinationPortLabel = destLbl;

                if (!string.IsNullOrEmpty(destId))
                {
                    bool matchesCargo = !string.IsNullOrEmpty(cargoPort) && string.Equals(destId, cargoPort, StringComparison.Ordinal);
                    bool matchesSelected = !string.IsNullOrEmpty(selPort) && string.Equals(destId, selPort, StringComparison.Ordinal);
                    if (matchesCargo || matchesSelected)
                    {
                        econ.IsRouteSynergy = true;
                        econ.SynergyReason = matchesCargo
                            ? $"Stacks with hold cargo -> {destLbl}"
                            : $"Matches planned route -> {destLbl}";
                        synergyCount++;
                        synergyPayTotal += econ.PayMajor;
                        if (string.IsNullOrEmpty(synergyPortLabel))
                            synergyPortLabel = destLbl;
                    }
                }

                // Review B-176: Mirror server `PortCapacity::plan_check` (compartment stowage, exact mass kg, packed volume L).
                if (isHaul && haulMassKgExact > 0.0 && hasHoldCapacity)
                {
                    econ.HasHoldCheck = true;
                    if (string.Equals(haulStowage, "stow.provisions", StringComparison.Ordinal))
                    {
                        if (hasStoresCheck)
                        {
                            if (haulQtyUnits <= safeFreeStoresDays)
                            {
                                econ.FitsHold = true;
                                econ.HoldFitText = $"Fits locker ({haulQtyUnits}/{safeFreeStoresDays}d free)";
                            }
                            else
                            {
                                econ.FitsHold = false;
                                econ.HoldDeficitTonnes = Math.Max(1, (int)Math.Ceiling(((haulQtyUnits - safeFreeStoresDays) * 4.0) / 1000.0));
                                econ.HoldFitText = $"Over locker (+{haulQtyUnits - safeFreeStoresDays}d short)";
                            }
                        }
                        else if (haulMassKgExact <= safeFreeHoldKg)
                        {
                            econ.FitsHold = true;
                            econ.HoldFitText = $"Fits hold ({FormatTonnesCompact(haulMassTonnesExact)}/{FormatTonnesCompact(safeFreeHoldKg / 1000.0)}t free)";
                        }
                        else
                        {
                            econ.FitsHold = false;
                            econ.HoldDeficitTonnes = Math.Max(1, (int)Math.Ceiling((haulMassKgExact - safeFreeHoldKg) / 1000.0));
                            econ.HoldFitText = $"Over hold (+{econ.HoldDeficitTonnes}t short)";
                        }
                    }
                    else if (string.Equals(haulStowage, "stow.propellant", StringComparison.Ordinal))
                    {
                        if (hasTankCheck)
                        {
                            if (haulMassKgExact <= safeFreeTankKg)
                            {
                                econ.FitsHold = true;
                                econ.HoldFitText = $"Fits tank ({FormatTonnesCompact(haulMassTonnesExact)}/{FormatTonnesCompact(safeFreeTankKg / 1000.0)}t free)";
                            }
                            else
                            {
                                econ.FitsHold = false;
                                econ.HoldDeficitTonnes = Math.Max(1, (int)Math.Ceiling((haulMassKgExact - safeFreeTankKg) / 1000.0));
                                econ.HoldFitText = $"Over tank (+{econ.HoldDeficitTonnes}t short)";
                            }
                        }
                        else if (haulMassKgExact <= safeFreeHoldKg)
                        {
                            econ.FitsHold = true;
                            econ.HoldFitText = $"Fits hold ({FormatTonnesCompact(haulMassTonnesExact)}/{FormatTonnesCompact(safeFreeHoldKg / 1000.0)}t free)";
                        }
                        else
                        {
                            econ.FitsHold = false;
                            econ.HoldDeficitTonnes = Math.Max(1, (int)Math.Ceiling((haulMassKgExact - safeFreeHoldKg) / 1000.0));
                            econ.HoldFitText = $"Over hold (+{econ.HoldDeficitTonnes}t short)";
                        }
                    }
                    else if (string.Equals(haulStowage, "stow.ore", StringComparison.Ordinal) && rejectsOre)
                    {
                        econ.FitsHold = false;
                        econ.HoldDeficitTonnes = Math.Max(1, (int)Math.Ceiling(haulMassTonnesExact));
                        econ.HoldFitText = "Ore hold required (Dray-P)";
                    }
                    else
                    {
                        bool massFits = haulMassKgExact <= safeFreeHoldKg;
                        bool volumeFits = !hasVolumeCheck || haulVolumeLExact <= safeFreeHoldL;
                        if (massFits && volumeFits)
                        {
                            econ.FitsHold = true;
                            econ.HoldFitText = $"Fits hold ({FormatTonnesCompact(haulMassTonnesExact)}/{FormatTonnesCompact(safeFreeHoldKg / 1000.0)}t free)";
                        }
                        else if (!massFits)
                        {
                            econ.FitsHold = false;
                            econ.HoldDeficitTonnes = Math.Max(1, (int)Math.Ceiling((haulMassKgExact - safeFreeHoldKg) / 1000.0));
                            econ.HoldFitText = $"Over hold (+{econ.HoldDeficitTonnes}t short)";
                        }
                        else
                        {
                            econ.FitsHold = false;
                            double volShortM3 = Math.Max(0.1, (haulVolumeLExact - safeFreeHoldL) / 1000.0);
                            econ.HoldDeficitTonnes = Math.Max(1, (int)Math.Ceiling(volShortM3));
                            econ.HoldFitText = string.Format(CultureInfo.InvariantCulture, "Over volume (+{0:0.0} m³ short)", volShortM3);
                        }
                    }
                }
                else
                {
                    econ.FitsHold = true;
                }

                // Wave NS / Review B-157: Parse hauler bond, compute Bond ROI, and audit against known credits (including 0cr).
                econ.AffordsBond = true;
                if (!string.IsNullOrEmpty(card.BondText))
                {
                    var bm = RxJobPayNumber.Match(card.BondText);
                    if (bm.Success &&
                        double.TryParse(bm.Groups[1].Value.Replace(",", string.Empty), NumberStyles.Float, CultureInfo.InvariantCulture, out double bondVal) &&
                        bondVal > 0.0)
                    {
                        econ.BondMinor = (long)Math.Round(bondVal * 100.0);
                        if (econ.PayMajor > 0.0)
                            econ.BondRoiPct = (int)Math.Round((econ.PayMajor * 100.0) / bondVal);
                        if (balanceKnown)
                        {
                            econ.HasBondCheck = true;
                            if (econ.BondMinor <= safeAvailCredits)
                            {
                                econ.AffordsBond = true;
                                econ.BondFitText = econ.BondRoiPct > 0
                                    ? $"Bond OK ({econ.BondRoiPct}% ROI)"
                                    : "Bond OK";
                            }
                            else
                            {
                                econ.AffordsBond = false;
                                econ.BondDeficitMinor = econ.BondMinor - safeAvailCredits;
                                econ.BondFitText = string.Format(
                                    CultureInfo.InvariantCulture,
                                    "Short Bond (-{0:0.00}cr)",
                                    econ.BondDeficitMinor / 100m);
                            }
                        }
                    }
                }
                // Review B-175: Escort jobs missing a `#<u32>` hull are NOT takeable and excluded by Takeable Only.
                bool requiresHull = !string.IsNullOrEmpty(card.PrimaryCommand) &&
                    card.PrimaryCommand.IndexOf("<hull>", StringComparison.OrdinalIgnoreCase) >= 0;
                econ.MissingHull = requiresHull && activeHullRef != null &&
                    string.IsNullOrEmpty(ResolveJobCommandWithHull(card.PrimaryCommand, activeHullRef));
                econ.IsTakeable = (!econ.HasHoldCheck || econ.FitsHold) && (!econ.HasBondCheck || econ.AffordsBond) && !econ.MissingHull;

                ranked.Add(new RankedJobBoardCard
                {
                    Card = card,
                    Economics = econ,
                    OriginalIndex = i
                });
            }

            ranked.Sort((a, b) =>
            {
                int aTier = a.Economics.IsRouteSynergy
                    ? (a.Economics.IsTakeable ? 3 : 2)
                    : (a.Economics.IsTakeable ? 1 : 0);
                int bTier = b.Economics.IsRouteSynergy
                    ? (b.Economics.IsTakeable ? 3 : 2)
                    : (b.Economics.IsTakeable ? 1 : 0);
                if (bTier != aTier) return bTier.CompareTo(aTier);
                if (b.Economics.PayPerTonneCr != a.Economics.PayPerTonneCr)
                    return b.Economics.PayPerTonneCr.CompareTo(a.Economics.PayPerTonneCr);
                int payCmp = b.Economics.PayMajor.CompareTo(a.Economics.PayMajor);
                if (payCmp != 0) return payCmp;
                return a.OriginalIndex.CompareTo(b.OriginalIndex);
            });

            if (synergyCount > 0)
            {
                string noun = synergyCount == 1 ? "contract" : "contracts";
                string portPart = !string.IsNullOrEmpty(synergyPortLabel) ? $" -> {synergyPortLabel}" : string.Empty;
                string payPart = synergyPayTotal > 0.0
                    ? string.Format(CultureInfo.InvariantCulture, " (+{0:0}cr stackable)", Math.Round(synergyPayTotal))
                    : string.Empty;
                synergySummary = $"[ROUTE SYNERGY] {synergyCount} {noun}{portPart}{payPart}";
            }

            return ranked;
        }

        private static readonly Regex RxValidHullDbref = new Regex(@"^#\d+$", RegexOptions.Compiled);

        /// <summary>
        /// Review B-14 / B-158: Substitutes the server's `&lt;hull&gt;` placeholder (`+escort/accept N with=&lt;hull&gt;`)
        /// strictly with a valid `#&lt;u32&gt;` hull dbref (`crates/tacsim/src/services/escort.rs:1221-1227`) and refuses
        /// any hull name or command that still contains `&lt;` or `&gt;`.
        /// </summary>
        public static string ResolveJobCommandWithHull(string rawCmd, string activeHullRef)
        {
            string cmd = (rawCmd ?? string.Empty).Trim().Replace('‹', '<').Replace('›', '>');
            if (string.IsNullOrEmpty(cmd)) return string.Empty;
            string resolved = cmd;
            if (resolved.IndexOf("<hull>", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string hull = (activeHullRef ?? string.Empty).Trim();
                if (!RxValidHullDbref.IsMatch(hull))
                    return string.Empty;
                resolved = Regex.Replace(resolved, @"<hull>", hull, RegexOptions.IgnoreCase);
            }
            if (resolved.IndexOf('<') >= 0 || resolved.IndexOf('>') >= 0)
                return string.Empty;
            return resolved;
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
            var indexByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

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
                        // Review B-179: Fresh facility status header replaces previous dump so stale progress/shortfalls never stick.
                        isYard = string.Equals(fh.Groups[1].Value, "yard", StringComparison.OrdinalIgnoreCase);
                        slotsSummary = $"{(isYard ? "Shipyard" : "Works")}: {fh.Groups[2].Value.Trim()}";
                        result.Clear();
                        indexByKey.Clear();
                        continue;
                    }

                    var om = RxOrderLine.Match(line);
                    if (om.Success)
                    {
                        string id = om.Groups[1].Value;
                        string key = (isYard ? "yard:" : "works:") + id;

                        int qty = 1;
                        int.TryParse(om.Groups[3].Value, out qty);
                        if (qty < 1) qty = 1;
                        string state = om.Groups[4].Value.Trim();
                        string low = state.ToLowerInvariant();

                        var phase = IndustryOrderPhase.Queued;
                        if (low.Contains("ready to collect") || low.Contains("delivered")) phase = IndustryOrderPhase.Ready;
                        else if (low.Contains("short") || low == "booked") phase = IndustryOrderPhase.NeedsBill;
                        else if (low.Contains("running") || low.Contains("delivering")) phase = IndustryOrderPhase.Running;
                        else if (low.Contains("cancelled") || low.Contains("canceled") || low.Contains("failed")) phase = IndustryOrderPhase.Closed;

                        int done = 0, total = 0;
                        var pm = RxOrderProgress.Match(state);
                        if (pm.Success)
                        {
                            int.TryParse(pm.Groups[1].Value, out done);
                            int.TryParse(pm.Groups[2].Value, out total);
                        }

                        string prefix = isYard ? "+yard" : "+works";
                        var card = new ParsedIndustryOrderCard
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
                            CancelCommand = $"{prefix}/cancel {id}",
                            Shortfalls = ParseIndustryOrderShortfalls(state)
                        };
                        if (indexByKey.TryGetValue(key, out int existingIdx))
                            result[existingIdx] = card;
                        else
                        {
                            indexByKey[key] = result.Count;
                            result.Add(card);
                        }
                    }
                }
            }
            return result;
        }

        private static readonly Regex RxOrderShortTail = new Regex(@"\bshort\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // Review B-156: Include `.` so canonical Shipyard part slugs (`tacsim.part.plant.hauler_mk1`) are not truncated to `tacsim`.
        private static readonly Regex RxOrderShortItem = new Regex(@"^\s*(\d+)\s+([a-z0-9_.:-]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static List<IndustryOrderShortfall> ParseIndustryOrderShortfalls(string stateText)
        {
            var list = new List<IndustryOrderShortfall>();
            if (string.IsNullOrWhiteSpace(stateText)) return list;
            var tm = RxOrderShortTail.Match(stateText);
            if (!tm.Success) return list;
            string[] parts = tm.Groups[1].Value.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                var im = RxOrderShortItem.Match(parts[i]);
                if (!im.Success) continue;
                if (!int.TryParse(im.Groups[1].Value, out int qty) || qty <= 0) continue;
                string slug = im.Groups[2].Value.Trim().TrimEnd('.').ToLowerInvariant();
                if (slug.StartsWith("tacsim:", StringComparison.Ordinal))
                    slug = slug.Substring("tacsim:".Length);
                if (string.IsNullOrEmpty(slug)) continue;
                list.Add(new IndustryOrderShortfall { GoodSlug = slug, RequiredQty = qty });
            }
            return list;
        }

        /// <summary>
        /// Wave NU / Review B-173: Mirrors `crates/mush-industry/src/provider.rs::cancel_cutoff`
        /// (`progress_units * 2 > total_units`) and `WorkOrderState::AwaitingDelivery` (`"done, delivering"`).
        /// </summary>
        public static bool IsIndustryOrderCancelPastHalf(ParsedIndustryOrderCard ord)
        {
            if (ord == null || ord.Phase != IndustryOrderPhase.Running) return false;
            if (!string.IsNullOrEmpty(ord.StateText) &&
                ord.StateText.IndexOf("delivering", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return ord.ProgressTotal > 0 &&
                (long)ord.ProgressDone * 2L > (long)ord.ProgressTotal;
        }

        /// <summary>
        /// Wave NU / Review B-178: Audits an active Works/Shipyard order for multi-input hold deliveries,
        /// live market ask buy-in cost (strictly pricing `shortfalls[0]` capped by ask depth for `+works/buy`),
        /// hold savings, credit affordability, and the server's past-half / delivering cancel cutoff.
        /// </summary>
        public static IndustryOrderBillAudit AuditIndustryOrder(
            ParsedIndustryOrderCard ord,
            Func<string, int> resolveHoldQty,
            Func<string, long> resolveBestLocalAskMinor,
            long availableCreditsMinor,
            bool hasKnownBalance)
        {
            return AuditIndustryOrder(
                ord,
                resolveHoldQty,
                resolveBestLocalAskMinor != null
                    ? (Func<string, int, (long nextLineCost, long fullLineCost, long cheapestUnit)>)(
                        (slug, reqQty) =>
                        {
                            long u = Math.Max(0L, resolveBestLocalAskMinor(slug));
                            long c = u * Math.Max(0, reqQty);
                            return (c, c, u);
                        })
                    : null,
                availableCreditsMinor,
                hasKnownBalance);
        }

        public static IndustryOrderBillAudit AuditIndustryOrder(
            ParsedIndustryOrderCard ord,
            Func<string, int> resolveHoldQty,
            Func<string, int, (long nextLineCost, long fullLineCost, long cheapestUnit)> resolveLocalAskBook,
            long availableCreditsMinor,
            bool hasKnownBalance)
        {
            var audit = new IndustryOrderBillAudit();
            if (ord == null) return audit;

            audit.IsCancelPastHalf = IsIndustryOrderCancelPastHalf(ord);
            string pfx = ord.IsYard ? "+yard" : "+works";

            if (ord.Phase == IndustryOrderPhase.NeedsBill && ord.Shortfalls != null && ord.Shortfalls.Count > 0)
            {
                bool firstValidShortfall = true;
                for (int i = 0; i < ord.Shortfalls.Count; i++)
                {
                    var sf = ord.Shortfalls[i];
                    if (sf.RequiredQty <= 0 || string.IsNullOrEmpty(sf.GoodSlug)) continue;
                    bool isFirstLine = firstValidShortfall;
                    firstValidShortfall = false;

                    int held = resolveHoldQty != null ? Math.Max(0, resolveHoldQty(sf.GoodSlug)) : 0;
                    int deliverQty = Math.Min(sf.RequiredQty, held);
                    if (deliverQty > 0)
                    {
                        string lbl = deliverQty >= sf.RequiredQty
                            ? $"DELIVER {deliverQty} {sf.GoodSlug.ToUpperInvariant()}"
                            : $"DELIVER {deliverQty}/{sf.RequiredQty} {sf.GoodSlug.ToUpperInvariant()}";
                        string cmd = $"{pfx}/deliver {ord.OrderId}={sf.GoodSlug} {deliverQty}";
                        audit.Deliveries.Add(new IndustryOrderHoldDelivery
                        {
                            GoodSlug = sf.GoodSlug,
                            DeliverQty = deliverQty,
                            RequiredQty = sf.RequiredQty,
                            Label = lbl,
                            Command = cmd
                        });
                        audit.DeliverAllCommands.Add(cmd);
                    }

                    if (resolveLocalAskBook != null)
                    {
                        var book = resolveLocalAskBook(sf.GoodSlug, sf.RequiredQty);
                        if (isFirstLine && book.nextLineCost > 0L)
                            audit.NextLineAskMinor = book.nextLineCost;
                        if (book.fullLineCost > 0L)
                            audit.FullBillAskMinor += book.fullLineCost;
                        if (deliverQty > 0 && book.cheapestUnit > 0L)
                            audit.HoldSavingsMinor += book.cheapestUnit * deliverQty;
                    }
                }

                if (audit.Deliveries.Count == 1)
                {
                    audit.DeliverAllLabel = audit.Deliveries[0].Label;
                }
                else if (audit.Deliveries.Count >= 2)
                {
                    audit.DeliverAllLabel = $"DELIVER ALL HELD ({audit.Deliveries.Count})";
                    // Review B-153: Multi-item works/yard delivery uses the atomic `=all` server verb
                    // so all held shortfalls move in one WorksAct without hitting the 5s `c.owed` lock.
                    audit.DeliverAllCommands.Clear();
                    audit.DeliverAllCommands.Add($"{pfx}/deliver {ord.OrderId}=all");
                }

                audit.HasPricedShortfall = audit.FullBillAskMinor > 0L || audit.NextLineAskMinor > 0L;
                if (audit.HasPricedShortfall && hasKnownBalance)
                {
                    long avail = Math.Max(0L, availableCreditsMinor);
                    if (audit.NextLineAskMinor > 0L && avail < audit.NextLineAskMinor)
                    {
                        audit.CanAffordNextLine = false;
                        audit.NextLineShortfallMinor = audit.NextLineAskMinor - avail;
                    }
                    if (audit.FullBillAskMinor > avail)
                    {
                        audit.FullBillShortfallMinor = audit.FullBillAskMinor - avail;
                    }
                }
            }

            if (audit.IsCancelPastHalf)
            {
                audit.SummaryBadge = (!string.IsNullOrEmpty(ord.StateText) &&
                    ord.StateText.IndexOf("delivering", StringComparison.OrdinalIgnoreCase) >= 0)
                    ? "Done · Delivering (Cancel Locked)"
                    : "Past 50% (Cancel Locked)";
            }
            else if (audit.HasPricedShortfall)
            {
                var parts = new List<string>(3);
                parts.Add(string.Format(CultureInfo.InvariantCulture, "Bill ~{0:0.00}cr", audit.FullBillAskMinor / 100.0));
                if (audit.HoldSavingsMinor > 0L)
                    parts.Add(string.Format(CultureInfo.InvariantCulture, "Hold saves ~{0:0.00}cr", audit.HoldSavingsMinor / 100.0));
                if (!audit.CanAffordNextLine && audit.NextLineShortfallMinor > 0L)
                    parts.Add(string.Format(CultureInfo.InvariantCulture, "Short {0:0.00}cr", audit.NextLineShortfallMinor / 100.0));
                else if (audit.FullBillShortfallMinor > 0L)
                    parts.Add(string.Format(CultureInfo.InvariantCulture, "Full bill short {0:0.00}cr", audit.FullBillShortfallMinor / 100.0));
                audit.SummaryBadge = string.Join(" · ", parts);
            }

            return audit;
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

        public const int MaxSailingPlanOrders = ParsedSailingPlan.MaxOrders;
        public const int MaxBayRigSlots = 4;
        public const int MaxAwaitRigIcHours = 288;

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

        /// <summary>
        /// Review B-58: Server `+market/post` accepts only a 16-hex lot ID (with optional `lot#`)
        /// or a titled `#object` ref (`crates/mush-market/src/commands.rs:1255-1273`).
        /// </summary>
        public static bool IsValidPersonalPostTarget(string targetLotOrHull)
        {
            string clean = (targetLotOrHull ?? string.Empty).Trim();
            return !string.IsNullOrEmpty(clean) && RxValidPersonalPostTarget.IsMatch(clean);
        }

        private static string SanitizeSingleToken(string raw)
        {
            string clean = (raw ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean)) return string.Empty;
            for (int i = 0; i < clean.Length; i++)
            {
                if (char.IsWhiteSpace(clean[i])) return string.Empty;
            }
            return clean;
        }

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
            string cleanTo = SanitizeSingleToken(privateTo);
            if (!string.IsNullOrEmpty(cleanTo)) sb.Append(" to=").Append(cleanTo);
            string cleanOrg = SanitizeSingleToken(asOrg);
            if (!string.IsNullOrEmpty(cleanOrg)) sb.Append(" as=").Append(cleanOrg);
            string cleanVenue = SanitizeSingleToken(marketVenue);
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
            string cleanTo = SanitizeSingleToken(privateTo);
            if (!string.IsNullOrEmpty(cleanTo)) sb.Append(" to=").Append(cleanTo);
            string cleanVenue = SanitizeSingleToken(marketVenue);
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
            string cleanFilter = SanitizeSingleToken(commodityFilter);
            if (cleanFilter.StartsWith("tacsim:", StringComparison.OrdinalIgnoreCase))
                cleanFilter = cleanFilter.Substring("tacsim:".Length);
            if (!string.IsNullOrEmpty(cleanFilter)) sb.Append(' ').Append(cleanFilter);
            string cleanAfter = SanitizeSingleToken(afterCursor);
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

        // Wave NY: Multi-venue History, Multi-venue Jobs (`+market/jobs [kind] [market=<venue>]`), & Remote Quote
        public static string FormatMarketHistoryCommand(string goodSlug, string venueId = null)
        {
            string cleanGood = (goodSlug ?? string.Empty).Trim().ToLowerInvariant();
            if (cleanGood.StartsWith("tacsim:", StringComparison.Ordinal)) cleanGood = cleanGood.Substring("tacsim:".Length);
            if (string.IsNullOrEmpty(cleanGood)) cleanGood = "volatiles";
            string ven = Regex.Replace((venueId ?? string.Empty).Trim().ToLowerInvariant(), @"[^a-z0-9_-]", string.Empty);
            return string.IsNullOrEmpty(ven)
                ? $"+market/history tacsim:{cleanGood}"
                : $"+market/history tacsim:{cleanGood} market={ven}";
        }

        public static string FormatMarketJobsCommand(string kind = null, string venueId = null)
        {
            string k = (kind ?? string.Empty).Trim().ToLowerInvariant();
            bool validKind = k == "haul" || k == "escort" || k == "survey" || k == "retrieval" || k == "passage" || k == "crew";
            string ven = Regex.Replace((venueId ?? string.Empty).Trim().ToLowerInvariant(), @"[^a-z0-9_-]", string.Empty);
            var sb = new System.Text.StringBuilder(48);
            sb.Append("+market/jobs");
            if (validKind) sb.Append(' ').Append(k);
            if (!string.IsNullOrEmpty(ven)) sb.Append(" market=").Append(ven);
            return sb.ToString();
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

        /// <summary>
        /// Wave NX: Parses `+market/show &lt;id&gt;` and `+market/vendors` server replies.
        /// </summary>
        public static ParsedMarketDirectoryView ParseMarketDirectoryLines(IReadOnlyList<string> rawLines)
        {
            var view = new ParsedMarketDirectoryView();
            if (rawLines == null || rawLines.Count == 0) return view;
            var vendorIndexById = new Dictionary<string, int>(StringComparer.Ordinal);
            ParsedListingShowDetail pendingShow = null;

            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    string line = lines[j].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    if (line.Equals("Nobody is trading.", StringComparison.OrdinalIgnoreCase))
                    {
                        view.EmptyVendors = true;
                        view.Vendors.Clear();
                        vendorIndexById.Clear();
                        continue;
                    }
                    if (line.Equals("No such listing.", StringComparison.OrdinalIgnoreCase))
                    {
                        view.Notice = line;
                        pendingShow = null;
                        continue;
                    }
                    var sm = RxMarketShowSupply.Match(line);
                    if (sm.Success && pendingShow != null)
                    {
                        pendingShow.SupplyText = sm.Groups[1].Value.Trim();
                        view.ListingDetail = pendingShow;
                        pendingShow = null;
                        continue;
                    }
                    var bm = RxMineBidRow.Match(line);
                    if (bm.Success)
                    {
                        string tail = bm.Groups[6].Value.Trim();
                        var atM = RxMarketShowShop.Match(tail);
                        pendingShow = new ParsedListingShowDetail
                        {
                            ListingId = bm.Groups[1].Value,
                            IsBid = true,
                            ItemName = bm.Groups[2].Value.Trim(),
                            QuantityText = bm.Groups[3].Value.Trim(),
                            UnitPriceText = bm.Groups[4].Value.Trim(),
                            Venue = bm.Groups[5].Value.Trim(),
                            ShopName = atM.Success ? atM.Groups[1].Value.Trim() : string.Empty,
                            IsPrivate = tail.IndexOf("(private offer)", StringComparison.OrdinalIgnoreCase) >= 0
                        };
                        continue;
                    }
                    var am = RxMineAskRow.Match(line);
                    if (am.Success)
                    {
                        string tail = am.Groups[6].Value.Trim();
                        var atM = RxMarketShowShop.Match(tail);
                        pendingShow = new ParsedListingShowDetail
                        {
                            ListingId = am.Groups[1].Value,
                            IsBid = false,
                            ItemName = am.Groups[2].Value.Trim(),
                            QuantityText = am.Groups[3].Value.Trim(),
                            UnitPriceText = am.Groups[4].Value.Trim(),
                            Venue = am.Groups[5].Value.Trim(),
                            ShopName = atM.Success ? atM.Groups[1].Value.Trim() : string.Empty,
                            IsPrivate = tail.IndexOf("(private offer)", StringComparison.OrdinalIgnoreCase) >= 0
                        };
                        continue;
                    }
                    var vm = RxMarketVendorRow.Match(line);
                    if (vm.Success)
                    {
                        string vid = vm.Groups[1].Value;
                        var vRow = new ParsedMarketVendorRow
                        {
                            VendorId = vid,
                            Name = vm.Groups[2].Value.Trim(),
                            Venue = vm.Groups[3].Value.Trim()
                        };
                        if (vendorIndexById.TryGetValue(vid, out int idx)) view.Vendors[idx] = vRow;
                        else { vendorIndexById[vid] = view.Vendors.Count; view.Vendors.Add(vRow); }
                        view.EmptyVendors = false;
                    }
                }
            }
            if (view.Vendors.Count > 0) view.EmptyVendors = false;
            return view;
        }

        public const int MinDepartThrottlePermille = 250;
        public const int MaxDepartThrottlePermille = 1000;

        public static readonly string[] EscortFieldSites =
        {
            "commons", "kerwan", "ahuna", "juling", "occator", "rheasilvia", "urvara"
        };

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
            1000, 750, 500, 250
        };

        private static readonly Regex RxSafeEconomyOptToken = new Regex(
            @"^[A-Za-z0-9_.-]+$",
            RegexOptions.Compiled);

        private static readonly Regex RxDepartRelWindow = new Regex(
            @"^\+([1-9]\d*)([hm])$",
            RegexOptions.Compiled);

        private static readonly Regex RxDepartDailyClock = new Regex(
            @"^daily\s+(\d{2}):(\d{2})$",
            RegexOptions.Compiled);

        private static readonly Regex RxDepartClock = new Regex(
            @"^(\d{2}):(\d{2})$",
            RegexOptions.Compiled);

        private static string SanitizeEconomyOptionToken(string raw)
        {
            string clean = (raw ?? string.Empty).Trim();
            return RxSafeEconomyOptToken.IsMatch(clean) ? clean : string.Empty;
        }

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
            string org = SanitizeEconomyOptionToken(asOrg);
            if (!string.IsNullOrEmpty(org))
            {
                sb.Append(" as=").Append(org);
                string into = SanitizeEconomyOptionToken(intoOrg);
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
            string org = SanitizeEconomyOptionToken(asOrg);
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
            string org = SanitizeEconomyOptionToken(asOrg);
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
                string site = SanitizeEconomyOptionToken(fieldSite).ToLowerInvariant();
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
            string org = SanitizeEconomyOptionToken(asOrg);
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
                int n = int.Parse(mRel.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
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
            int n = int.Parse(mRel.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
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
            int throttlePermille = MaxDepartThrottlePermille)
        {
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
                if (throttlePermille < MinDepartThrottlePermille || throttlePermille > MaxDepartThrottlePermille)
                    return string.Empty;
                var dsb = new System.Text.StringBuilder(72);
                dsb.Append("+ship/order depart ").Append(port);
                if (!string.IsNullOrEmpty(atTok)) dsb.Append(" at=").Append(atTok);
                if (!string.IsNullOrEmpty(untilTok)) dsb.Append(" until=").Append(untilTok);
                if (viaKirkwood) dsb.Append(" via=kirkwood");
                if (throttlePermille < MaxDepartThrottlePermille) dsb.Append(" throttle=").Append(throttlePermille);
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

        public static List<ParsedActiveContractCard> ParseActiveContractsLines(IReadOnlyList<string> rawLines)
        {
            var result = new List<ParsedActiveContractCard>();
            if (rawLines == null || rawLines.Count == 0) return result;
            var byKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            void Upsert(string key, ParsedActiveContractCard card)
            {
                if (byKey.TryGetValue(key, out int idx))
                    result[idx] = card;
                else
                {
                    byKey[key] = result.Count;
                    result.Add(card);
                }
            }

            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    string line = lines[j].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    var hm = RxHaulRow.Match(line);
                    if (hm.Success)
                    {
                        string id = hm.Groups[1].Value.Trim();
                        string qty = hm.Groups[2].Value.Trim();
                        string good = hm.Groups[3].Value.Trim();
                        string origin = hm.Groups[4].Value.Trim();
                        string dest = hm.Groups[5].Value.Trim();
                        string stage = hm.Groups[6].Value.Trim();
                        string stageLow = stage.ToLowerInvariant();
                        var card = new ParsedActiveContractCard
                        {
                            Kind = "Haul",
                            ContractId = id,
                            Title = $"{qty} {good} ({origin} -> {dest})",
                            Stage = stage,
                            DestinationPort = dest,
                            IsUrgentOrActive = stageLow.Contains("aboard") || stageLow.Contains("taken")
                        };
                        if (stageLow.Contains("aboard"))
                        {
                            card.PrimaryLabel = "DELIVER HAUL";
                            card.PrimaryCommand = $"+haul/deliver {id} go";
                        }
                        else if (stageLow.StartsWith("posted"))
                        {
                            card.PrimaryLabel = "WITHDRAW";
                            card.PrimaryCommand = $"+haul/withdraw {id} go";
                        }
                        Upsert("haul:" + id, card);
                        continue;
                    }

                    var em = RxEscortRow.Match(line);
                    if (em.Success)
                    {
                        string id = em.Groups[1].Value.Trim();
                        string hull = em.Groups[2].Value.Trim();
                        string journey = em.Groups[3].Value.Trim();
                        string stage = em.Groups[4].Value.Trim();
                        string stageLow = stage.ToLowerInvariant();
                        var card = new ParsedActiveContractCard
                        {
                            Kind = "Escort",
                            ContractId = id,
                            Title = $"Escort {hull} ({journey})",
                            Stage = stage,
                            IsUrgentOrActive = stageLow.Contains("under way") || stageLow.Contains("taken")
                        };
                        if (stageLow.StartsWith("posted"))
                        {
                            card.PrimaryLabel = "WITHDRAW";
                            card.PrimaryCommand = $"+escort/withdraw {id} go";
                        }
                        Upsert("escort:" + id, card);
                        continue;
                    }

                    var sm = RxSurveyRow.Match(line);
                    if (sm.Success)
                    {
                        string id = sm.Groups[1].Value.Trim();
                        string site = sm.Groups[2].Value.Trim();
                        string block = sm.Groups[3].Value.Trim();
                        string reward = sm.Groups[4].Value.Trim();
                        string days = sm.Groups[5].Value.Trim();
                        string state = sm.Groups[6].Value.Trim();
                        string stateLow = state.ToLowerInvariant();
                        var card = new ParsedActiveContractCard
                        {
                            Kind = "Survey",
                            ContractId = id,
                            Title = $"{site} Block {block} ({reward} · {days}d)",
                            Stage = state,
                            IsUrgentOrActive = stateLow.StartsWith("yours:")
                        };
                        if (stateLow.StartsWith("yours:"))
                        {
                            card.PrimaryLabel = "CANCEL SURVEY";
                            card.PrimaryCommand = $"+survey/cancel {id} go";
                        }
                        else if (stateLow == "open")
                        {
                            card.PrimaryLabel = "ACCEPT SURVEY";
                            card.PrimaryCommand = $"+survey/accept {id} go";
                        }
                        Upsert("survey:" + id, card);
                        continue;
                    }

                    var rm = RxRetrievalRow.Match(line);
                    if (rm.Success)
                    {
                        string id = rm.Groups[1].Value.Trim();
                        string hull = rm.Groups[2].Value.Trim();
                        string lies = rm.Groups[3].Value.Trim();
                        string port = rm.Groups[4].Value.Trim();
                        string fee = rm.Groups[5].Value.Trim();
                        string days = rm.Groups[6].Value.Trim();
                        string tail = rm.Groups[7].Value.Trim();
                        bool taken = tail.IndexOf("taken", StringComparison.OrdinalIgnoreCase) >= 0;
                        var card = new ParsedActiveContractCard
                        {
                            Kind = "Retrieval",
                            ContractId = id,
                            Title = $"Retrieve {hull} ({lies} -> {port}) · {fee}",
                            Stage = $"{days} IC days left{(string.IsNullOrEmpty(tail) ? string.Empty : " " + tail)}",
                            DestinationPort = port,
                            IsUrgentOrActive = !taken
                        };
                        if (!taken)
                        {
                            card.PrimaryLabel = "ACCEPT RETRIEVAL";
                            card.PrimaryCommand = $"+salvage/accept {id} go";
                        }
                        Upsert("retrieval:" + id, card);
                    }
                }
            }
            return result;
        }

        public static ParsedPersonalMarketDesk ParsePersonalMarketLines(IReadOnlyList<string> rawLines)
        {
            var desk = new ParsedPersonalMarketDesk();
            if (rawLines == null || rawLines.Count == 0) return desk;
            var listingsById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var quotesById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            // Review B-20: Only accept listing rows inside an active `"Your listings:"` or `"Listed as <org>:"` section.
            bool inPersonalListings = false;
            string activeOrgLabel = string.Empty;

            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    string line = lines[j].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    if (line.Equals("Your listings:", StringComparison.OrdinalIgnoreCase) ||
                        line.Equals("Your listings", StringComparison.OrdinalIgnoreCase))
                    {
                        inPersonalListings = true;
                        activeOrgLabel = string.Empty;
                        desk.Listings.Clear();
                        listingsById.Clear();
                        desk.EmptyListings = false;
                        continue;
                    }
                    if (line.StartsWith("Listed as ", StringComparison.OrdinalIgnoreCase) && line.EndsWith(":", StringComparison.Ordinal))
                    {
                        inPersonalListings = true;
                        activeOrgLabel = line.Substring("Listed as ".Length, line.Length - "Listed as ".Length - 1).Trim();
                        continue;
                    }

                    if (line.Equals("You have nothing listed.", StringComparison.OrdinalIgnoreCase))
                    {
                        inPersonalListings = false;
                        desk.EmptyListings = true;
                        desk.Listings.Clear();
                        listingsById.Clear();
                        continue;
                    }
                    if (line.Equals("You have no orders.", StringComparison.OrdinalIgnoreCase))
                    {
                        inPersonalListings = false;
                        desk.EmptyOrders = true;
                        desk.Quotes.Clear();
                        quotesById.Clear();
                        continue;
                    }
                    if (RxPersonalMarketNotice.IsMatch(line))
                    {
                        inPersonalListings = false;
                        desk.Notice = line;
                        continue;
                    }

                    var cm = RxMineCountRow.Match(line);
                    if (cm.Success)
                    {
                        inPersonalListings = false;
                        desk.SlotSummary = $"{cm.Groups[1].Value}/{cm.Groups[2].Value} listings";
                        continue;
                    }

                    var bm = inPersonalListings ? RxMineBidRow.Match(line) : Match.Empty;
                    if (bm.Success)
                    {
                        string id = bm.Groups[1].Value;
                        string tail = bm.Groups[6].Value.Trim();
                        var card = new ParsedPersonalListingCard
                        {
                            ListingId = id,
                            IsBid = true,
                            ItemName = bm.Groups[2].Value.Trim(),
                            QuantityText = bm.Groups[3].Value.Trim(),
                            UnitPriceText = bm.Groups[4].Value.Trim(),
                            Venue = bm.Groups[5].Value.Trim(),
                            WithdrawCommand = $"+market/withdraw {id}",
                            InspectCommand = $"+market/show {id}",
                            IsPrivate = tail.IndexOf("(private offer)", StringComparison.OrdinalIgnoreCase) >= 0,
                            OrgLabel = activeOrgLabel
                        };
                        if (listingsById.TryGetValue(id, out int idx)) desk.Listings[idx] = card;
                        else { listingsById[id] = desk.Listings.Count; desk.Listings.Add(card); }
                        desk.EmptyListings = false;
                        continue;
                    }

                    var am = inPersonalListings ? RxMineAskRow.Match(line) : Match.Empty;
                    if (am.Success)
                    {
                        string id = am.Groups[1].Value;
                        string tail = am.Groups[6].Value.Trim();
                        var card = new ParsedPersonalListingCard
                        {
                            ListingId = id,
                            IsBid = false,
                            ItemName = am.Groups[2].Value.Trim(),
                            QuantityText = am.Groups[3].Value.Trim(),
                            UnitPriceText = am.Groups[4].Value.Trim(),
                            Venue = am.Groups[5].Value.Trim(),
                            WithdrawCommand = $"+market/withdraw {id}",
                            InspectCommand = $"+market/show {id}",
                            IsPrivate = tail.IndexOf("(private offer)", StringComparison.OrdinalIgnoreCase) >= 0,
                            OrgLabel = activeOrgLabel
                        };
                        if (listingsById.TryGetValue(id, out int idx)) desk.Listings[idx] = card;
                        else { listingsById[id] = desk.Listings.Count; desk.Listings.Add(card); }
                        desk.EmptyListings = false;
                        continue;
                    }

                    var qm = RxOpenQuoteRow.Match(line);
                    if (qm.Success)
                    {
                        inPersonalListings = false;
                        string id = qm.Groups[1].Value;
                        string summary = qm.Groups[2].Value.Trim();
                        string state = qm.Groups[3].Value.Trim();
                        bool isOpen = state.StartsWith("open", StringComparison.OrdinalIgnoreCase);
                        int parsedQty = 0;
                        var qtyM = Regex.Match(summary, @"^(\d+)");
                        if (qtyM.Success)
                            int.TryParse(qtyM.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedQty);
                        long totalMinor = 0L;
                        var eqM = Regex.Match(summary, @"=\s*([0-9,]+(?:\.[0-9]+)?)");
                        if (eqM.Success &&
                            double.TryParse(eqM.Groups[1].Value.Replace(",", string.Empty), NumberStyles.Float, CultureInfo.InvariantCulture, out double totCr) &&
                            totCr > 0.0)
                        {
                            totalMinor = (long)Math.Round(totCr * 100.0);
                        }
                        var qCard = new ParsedOpenQuoteCard
                        {
                            QuoteId = id,
                            Summary = summary,
                            StateText = state,
                            IsOpen = isOpen,
                            Quantity = parsedQty,
                            TotalMinor = totalMinor,
                            AcceptCommand = $"+market/accept #{id}"
                        };
                        if (quotesById.TryGetValue(id, out int idx)) desk.Quotes[idx] = qCard;
                        else { quotesById[id] = desk.Quotes.Count; desk.Quotes.Add(qCard); }
                        desk.EmptyOrders = false;
                        continue;
                    }

                    // Review B-20: Stop accepting listing rows at the first non-listing line.
                    inPersonalListings = false;
                }
            }

            return desk;
        }

        // ── Wave J: Visual Ship Bay & Ordnance (`+bay`), Core Shop (`+core`), Credit & License (`+credit`, `+license`) ──

        private static readonly Regex RxBayStands = new Regex(
            @"^(.+?)\s*\((#\d+)\)\s+stands\s+in\s+a\s+(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Review B-42: Tighten fallback bay header so `+sortie/crew` lines (`Mitya (#801): gunner...`) never overwrite the bay report.
        private static readonly Regex RxBayOtherHead = new Regex(
            @"^(.+?)\s*\((#\d+)\):\s+(?:not\s+in\s+a\s+(?:workshop|carrier\s+bay)|stands\s+in\b|(?:workshop|carrier\s+bay|berth|dock|hull|bay)\b)(.*)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayCondition = new Regex(
            @"^Condition:\s*([a-z0-9_-]+)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBaySection = new Regex(
            @"^([a-z0-9_.-]+(?:\s+[a-z0-9_.-]+)?)\s{2,}([a-z0-9_-]+)\s+(\d+)\s*\/\s*(\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBaySectionCompact = new Regex(
            @"^([a-z0-9_.-]+)\s+([a-z0-9_-]+)\s+(\d+)\/(\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayCompRounds = new Regex(
            @"^([a-z0-9_.-]+(?:\s+[a-z0-9_.-]+)?)\s+([a-z0-9_-]+)\s+(\d+)\/(\d+)\s+rounds$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayCompIndent = new Regex(
            @"^\s{6,}([a-z0-9_.-]+(?:\s+[a-z0-9_.-]+)?)\s{2,}([a-z0-9_-]+)(?:\s+(\d+)\/(\d+)\s+rounds)?\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayAllQuote = new Regex(
            @"^all\s{2,}(.+?)\s{2,}(\d+h\d{2})$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayFloorQuote = new Regex(
            @"^floor\s{2,}(.+?)\s{2,}the\s+berth's\s+cost",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayJobQuote = new Regex(
            @"^(armor|rebuild|mend|unjam|replace|rearm|recharge|fit)\s+(.+?)\s{2,}(no\s+fee|[0-9,.]+\s*cr)\s{2,}(\d+h\d{2})$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayStorePartPrice = new Regex(
            @"^the\s+part\s{2,}(.+?)\s{2,}from\s+the\s+workshop's\s+stores$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayStorePartNone = new Regex(
            @"^No\s+.+in\s+the\s+workshop's\s+stores\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayHoldDraw = new Regex(
            @"^From\s+the\s+carrier's\s+hold,\s+all\s+of\s+it:\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayMagSplit = new Regex(
            @"^Rounds\s+(?:from\s+her\s+hold|bought\s+from\s+the\s+workshop's\s+stores):.+$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayBaleAfter = new Regex(
            @"^Her\s+bale\s+after\s+it:\s*(\d+)\s+kg\s+of\s+alloys\s+and\s+(\d+)\s+kg\s+of\s+fittings\s+left\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayElsewhere = new Regex(
            @"^(.+?)\s+needs\s+a\s+workshop\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayHeldFor = new Regex(
            @"^(.+?)\s+is\s+held\s+for\s+(.+?):",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayAtRisk = new Regex(
            @"^At\s+your\s+risk:\s+the\s+claim\s+on\s+her\s+is\s+open",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayActionNotice = new Regex(
            @"^(?:.+?\s+is\s+(?:towed\s+out\s+of\s+her\s+carrier's\s+bay|stowed\s+(?:back\s+)?in\s+the?\s*.+?'s\s+bay)|.+?\s+comes\s+off\s+#\d+\s+and\s+goes\s+to\s+the\s+carrier's\s+hold|#\d+\s+is\s+broken\s+up:|#\d+'s\s+bale\s+goes\s+back\s+to\s+the\s+workshop:)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayRight = new Regex(
            @"^Your\s+right:\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayNoRight = new Regex(
            @"^You\s+hold\s+no\s+right\s+to\s+have\s+this\s+hull\s+worked\s+on\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayOrderRow = new Regex(
            @"^Order\s+(\d+):\s+(.+?)\s+for\s+([^,]+),\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxBayOrderTaken = new Regex(
            @"^Order\s+(\d+)\s+taken\s+in\s+the\s+([^:]+):\s*(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static ParsedBayReport ParseBayLines(IReadOnlyList<string> rawLines)
        {
            var rep = new ParsedBayReport();
            if (rawLines == null || rawLines.Count == 0) return rep;
            string lastSection = string.Empty;

            for (int i = 0; i < rawLines.Count; i++)
            {
                string rawBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(rawBlock)) continue;
                string[] sublines = rawBlock.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int s = 0; s < sublines.Length; s++)
                {
                    string raw = sublines[s];
                    string line = raw.Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    if (RxBayAtRisk.IsMatch(line))
                    {
                        rep.HasReport = true;
                        rep.SalvorAtRisk = true;
                        continue;
                    }

                    var heldM = RxBayHeldFor.Match(line);
                    if (heldM.Success)
                    {
                        rep.HasReport = true;
                        rep.HeldForOwner = heldM.Groups[2].Value.Trim();
                        continue;
                    }

                    if (RxBayActionNotice.IsMatch(line))
                    {
                        rep.HasReport = true;
                        rep.ActionNotice = line;
                        if (line.IndexOf("berthed in the workshop", StringComparison.OrdinalIgnoreCase) >= 0)
                            rep.BerthState = "workshop";
                        else if (line.IndexOf("stowed ", StringComparison.OrdinalIgnoreCase) >= 0)
                            rep.BerthState = "none";
                        else if (line.IndexOf("is broken up:", StringComparison.OrdinalIgnoreCase) >= 0)
                            rep.IsScrapped = true;
                        continue;
                    }

                    var sm = RxBayStands.Match(line);
                    if (sm.Success)
                    {
                        rep.HasReport = true;
                        rep.HullName = sm.Groups[1].Value.Trim();
                        rep.HullRef = sm.Groups[2].Value.Trim();
                        rep.FacilitySummary = sm.Groups[3].Value.Trim();
                        string fLow = rep.FacilitySummary.ToLowerInvariant();
                        rep.InWorkshop = fLow.Contains("workshop");
                        rep.InCarrierBay = fLow.Contains("carrier bay");
                        rep.AwayFromPort = fLow.Contains("away from port");
                        continue;
                    }

                    if (!RxBayOrderRow.IsMatch(line))
                    {
                        var om = RxBayOtherHead.Match(line);
                        if (om.Success)
                        {
                            rep.HasReport = true;
                            rep.HullName = om.Groups[1].Value.Trim();
                            rep.HullRef = om.Groups[2].Value.Trim();
                            rep.FacilitySummary = om.Groups[3].Value.Trim();
                            continue;
                        }
                    }

                    var cm = RxBayCondition.Match(line);
                    if (cm.Success)
                    {
                        rep.HasReport = true;
                        rep.ConditionState = cm.Groups[1].Value.Trim().ToLowerInvariant();
                        continue;
                    }

                    if (line.Equals("Nothing needs doing.", StringComparison.OrdinalIgnoreCase) ||
                        line.Equals("Nothing needs doing", StringComparison.OrdinalIgnoreCase))
                    {
                        rep.HasReport = true;
                        rep.NothingNeedsDoing = true;
                        continue;
                    }

                    var am = RxBayAllQuote.Match(line);
                    if (am.Success)
                    {
                        rep.HasReport = true;
                        rep.AllQuoteCost = am.Groups[1].Value.Trim();
                        rep.AllQuoteHours = am.Groups[2].Value.Trim();
                        continue;
                    }

                    var fm = RxBayFloorQuote.Match(line);
                    if (fm.Success)
                    {
                        rep.HasReport = true;
                        rep.FloorCostText = fm.Groups[1].Value.Trim();
                        continue;
                    }

                    var jm = RxBayJobQuote.Match(line);
                    if (jm.Success)
                    {
                        rep.HasReport = true;
                        string kind = jm.Groups[1].Value.Trim().ToLowerInvariant();
                        string targetRaw = jm.Groups[2].Value.Trim();
                        int spIdx = targetRaw.IndexOf(' ');
                        string targetWord = spIdx > 0 ? targetRaw.Substring(0, spIdx) : targetRaw;
                        string orderTok = kind == "recharge" ? "rearm" : targetWord;
                        rep.QuotedJobs.Add(new ParsedBayQuotedJob
                        {
                            Description = $"{kind} {targetRaw}",
                            Kind = kind,
                            Target = targetWord,
                            OrderToken = orderTok,
                            CostText = jm.Groups[3].Value.Trim(),
                            HoursText = jm.Groups[4].Value.Trim()
                        });
                        continue;
                    }

                    var spm = RxBayStorePartPrice.Match(line);
                    if (spm.Success && rep.QuotedJobs.Count > 0)
                    {
                        rep.QuotedJobs[rep.QuotedJobs.Count - 1].StorePartCostText = spm.Groups[1].Value.Trim();
                        continue;
                    }
                    if (RxBayStorePartNone.IsMatch(line) && rep.QuotedJobs.Count > 0)
                    {
                        rep.QuotedJobs[rep.QuotedJobs.Count - 1].StorePartUnavailable = line;
                        continue;
                    }

                    var hdm = RxBayHoldDraw.Match(line);
                    if (hdm.Success)
                    {
                        rep.HasReport = true;
                        rep.HoldDrawSummary = hdm.Groups[1].Value.Trim();
                        continue;
                    }

                    if (RxBayMagSplit.IsMatch(line))
                    {
                        rep.HasReport = true;
                        rep.MagazineSplitSummary = line;
                        continue;
                    }

                    var bm = RxBayBaleAfter.Match(line);
                    if (bm.Success)
                    {
                        rep.HasReport = true;
                        rep.HasBale = true;
                        int.TryParse(bm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out rep.BaleAlloysKg);
                        int.TryParse(bm.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out rep.BaleFittingsKg);
                        continue;
                    }

                    if (RxBayElsewhere.IsMatch(line))
                    {
                        rep.HasReport = true;
                        rep.ElsewhereNotices.Add(line);
                        continue;
                    }

                    if (line.StartsWith("Built on this floor;", StringComparison.OrdinalIgnoreCase))
                    {
                        rep.HasReport = true;
                        rep.BerthState = "yard_floor";
                        continue;
                    }
                    if (line.StartsWith("Berthed in this workshop;", StringComparison.OrdinalIgnoreCase))
                    {
                        rep.HasReport = true;
                        rep.BerthState = "workshop";
                        continue;
                    }
                    if (line.StartsWith("Scrapped:", StringComparison.OrdinalIgnoreCase))
                    {
                        rep.HasReport = true;
                        rep.IsScrapped = true;
                        continue;
                    }
                    if (line.StartsWith("The bay's stores are still settling", StringComparison.OrdinalIgnoreCase))
                    {
                        rep.HasReport = true;
                        rep.IsSettling = true;
                        continue;
                    }

                    var rm = RxBayRight.Match(line);
                    if (rm.Success)
                    {
                        rep.HasReport = true;
                        rep.RightSummary = rm.Groups[1].Value.Trim();
                        rep.HasTitleRight = rep.RightSummary.StartsWith("title", StringComparison.OrdinalIgnoreCase);
                        continue;
                    }
                    if (RxBayNoRight.IsMatch(line))
                    {
                        rep.HasReport = true;
                        rep.RightSummary = "No bay right";
                        rep.HasTitleRight = false;
                        continue;
                    }

                    var ordM = RxBayOrderRow.Match(line);
                    if (ordM.Success)
                    {
                        rep.HasReport = true;
                        int.TryParse(ordM.Groups[1].Value, out int seq);
                        rep.ActiveOrderSeq = seq;
                        string st = ordM.Groups[4].Value.Trim();
                        string lowSt = st.ToLowerInvariant();
                        rep.ActiveOrderStatus = lowSt.StartsWith("open", StringComparison.Ordinal) ? "open"
                            : lowSt.StartsWith("done", StringComparison.Ordinal) ? "done"
                            : lowSt.StartsWith("cancel", StringComparison.Ordinal) ? "canceled"
                            : string.Empty;
                        rep.ActiveOrderSummary = $"Order #{ordM.Groups[1].Value} ({ordM.Groups[2].Value.Trim()}, {ordM.Groups[3].Value.Trim()}): {st}";
                        continue;
                    }

                    var takenM = RxBayOrderTaken.Match(line);
                    if (takenM.Success)
                    {
                        rep.HasReport = true;
                        int.TryParse(takenM.Groups[1].Value, out int seq);
                        rep.ActiveOrderSeq = seq;
                        rep.ActiveOrderStatus = "open";
                        rep.ActiveOrderSummary = $"Order #{takenM.Groups[1].Value} ({takenM.Groups[2].Value.Trim()}): {takenM.Groups[3].Value.Trim()}";
                        continue;
                    }

                    var compRounds = RxBayCompRounds.Match(line);
                    if (compRounds.Success)
                    {
                        rep.HasReport = true;
                        int.TryParse(compRounds.Groups[3].Value, out int cur);
                        int.TryParse(compRounds.Groups[4].Value, out int max);
                        max = Math.Max(1, max);
                        rep.Components.Add(new ParsedBayComponent
                        {
                            Section = lastSection,
                            Name = compRounds.Groups[1].Value.Trim(),
                            Condition = compRounds.Groups[2].Value.Trim().ToLowerInvariant(),
                            HasAmmo = true,
                            AmmoCurrent = cur,
                            AmmoMax = max,
                            AmmoPct = Math.Max(0, Math.Min(100, (int)Math.Round(cur * 100.0 / max)))
                        });
                        continue;
                    }

                    var secM = RxBaySection.Match(line);
                    if (!secM.Success) secM = RxBaySectionCompact.Match(line);
                    if (secM.Success)
                    {
                        rep.HasReport = true;
                        string name = secM.Groups[1].Value.Trim();
                        string cond = secM.Groups[2].Value.Trim().ToLowerInvariant();
                        int.TryParse(secM.Groups[3].Value, out int cur);
                        int.TryParse(secM.Groups[4].Value, out int max);
                        max = Math.Max(1, max);
                        lastSection = name;
                        rep.Sections.Add(new ParsedBaySection
                        {
                            Name = name,
                            Condition = cond,
                            Current = cur,
                            Max = max,
                            Pct = Math.Max(0, Math.Min(100, (int)Math.Round(cur * 100.0 / max)))
                        });
                        continue;
                    }

                    var compInd = RxBayCompIndent.Match(raw);
                    if (compInd.Success)
                    {
                        rep.HasReport = true;
                        bool hasAmmo = compInd.Groups[3].Success && compInd.Groups[4].Success;
                        int cur = 0, max = 0, pct = 0;
                        if (hasAmmo)
                        {
                            int.TryParse(compInd.Groups[3].Value, out cur);
                            int.TryParse(compInd.Groups[4].Value, out max);
                            max = Math.Max(1, max);
                            pct = Math.Max(0, Math.Min(100, (int)Math.Round(cur * 100.0 / max)));
                        }
                        rep.Components.Add(new ParsedBayComponent
                        {
                            Section = lastSection,
                            Name = compInd.Groups[1].Value.Trim(),
                            Condition = compInd.Groups[2].Value.Trim().ToLowerInvariant(),
                            HasAmmo = hasAmmo,
                            AmmoCurrent = cur,
                            AmmoMax = max,
                            AmmoPct = pct
                        });
                    }
                }
            }

            if (!string.IsNullOrEmpty(rep.ConditionState) &&
                rep.ConditionState != "nominal" && rep.ConditionState != "intact" && rep.ConditionState != "ok")
            {
                rep.HasDamage = true;
            }
            for (int i = 0; i < rep.Sections.Count; i++)
            {
                var sec = rep.Sections[i];
                if (sec.Current < sec.Max || (sec.Condition != "nominal" && sec.Condition != "intact"))
                    rep.HasDamage = true;
            }
            for (int i = 0; i < rep.Components.Count; i++)
            {
                var c = rep.Components[i];
                if (c.Condition != "nominal" && c.Condition != "intact")
                    rep.HasDamage = true;
                if (c.HasAmmo && c.AmmoCurrent < c.AmmoMax)
                    rep.HasShortAmmo = true;
            }
            for (int i = 0; i < rep.QuotedJobs.Count; i++)
            {
                var j = rep.QuotedJobs[i];
                if (j.Kind == "rearm" || j.Kind == "recharge")
                    rep.HasShortAmmo = true;
                else
                    rep.HasDamage = true;
            }
            return rep;
        }

        public static string BuildBaySelectiveOrderCommand(string hullRef, IReadOnlyList<string> workTokens)
        {
            string safeHull = SanitizeOrgBeneficiary(hullRef);
            if (string.IsNullOrEmpty(safeHull) || workTokens == null || workTokens.Count == 0)
                return string.Empty;
            var clean = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < workTokens.Count; i++)
            {
                string tok = SanitizeIndustryToken(workTokens[i]).Replace("#", string.Empty);
                if (string.IsNullOrEmpty(tok) || !seen.Add(tok)) continue;
                clean.Add(tok);
            }
            return clean.Count > 0 ? $"+bay/order {safeHull}={string.Join(",", clean)}" : string.Empty;
        }

        public static string BuildBayBerthCommand(string hullRef)
        {
            string safeHull = SanitizeOrgBeneficiary(hullRef);
            return string.IsNullOrEmpty(safeHull) ? string.Empty : $"+bay/berth {safeHull}";
        }

        public static string BuildBayFitCommand(string hullRef, string slot, string partOrLot)
        {
            string safeHull = SanitizeOrgBeneficiary(hullRef);
            string safeSlot = SanitizeIndustryToken(slot).Replace("#", string.Empty);
            string safePart = SanitizeIndustryToken(partOrLot);
            if (string.IsNullOrEmpty(safeHull) || string.IsNullOrEmpty(safeSlot) || string.IsNullOrEmpty(safePart))
                return string.Empty;
            return $"+bay/fit {safeHull}={safeSlot} {safePart}";
        }

        public static string BuildBayStripCommand(string hullRef, string part)
        {
            string safeHull = SanitizeOrgBeneficiary(hullRef);
            string safePart = SanitizeIndustryToken(part).Replace("#", string.Empty);
            if (string.IsNullOrEmpty(safeHull) || string.IsNullOrEmpty(safePart))
                return string.Empty;
            return $"+bay/strip {safeHull}={safePart}";
        }

        public static string BuildBayScrapCommand(string hullRef)
        {
            string safeHull = SanitizeOrgBeneficiary(hullRef);
            return string.IsNullOrEmpty(safeHull) ? string.Empty : $"+bay/scrap {safeHull}";
        }

        public static string BuildBayReturnBaleCommand(string hullRef)
        {
            string safeHull = SanitizeOrgBeneficiary(hullRef);
            return string.IsNullOrEmpty(safeHull) ? string.Empty : $"+bay/return {safeHull}";
        }

        public static string BuildCoopRefitCommand(bool toProspector)
        {
            return toProspector ? "+coop/refit prospector" : "+coop/refit standard";
        }

        public static CoopDrydockReadiness EvaluateCoopDrydockReadiness(
            TacSimTradeAndShipState trade,
            ParsedBayReport bayReport)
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
            long cargoKg = trade != null ? Math.Max(0L, trade.HoldMassKg) : 0L;
            bool cargoOk = cargoKg <= 0L;
            int storesD = trade != null ? Math.Max(0, trade.StoresCrewDays) : 0;
            bool storesOk = storesD <= 0;
            bool noOpenOrder = bayReport == null || !string.Equals(bayReport.ActiveOrderStatus, "open", StringComparison.OrdinalIgnoreCase);
            bool undamaged = bayReport == null || !bayReport.HasDamage;

            res.Checks.Add(new CoopDrydockCheck { Label = "Docked at Co-op Port", Ok = dockedOk, Detail = dockedOk ? "Ship berthed & stationary" : "Must be docked (not under way)" });
            res.Checks.Add(new CoopDrydockCheck { Label = "Cargo Hold Empty", Ok = cargoOk, Detail = cargoOk ? "0 t cargo (tank allowed)" : $"{cargoKg / 1000.0:0.0} t cargo must be cleared" });
            res.Checks.Add(new CoopDrydockCheck { Label = "Provisions Empty", Ok = storesOk, Detail = storesOk ? "0 d crew stores" : $"{storesD} d provisions must be cleared" });
            res.Checks.Add(new CoopDrydockCheck { Label = "Bay Clear & Sound", Ok = noOpenOrder && undamaged, Detail = !noOpenOrder ? "Open bay order in progress" : (!undamaged ? "Repair hull damage before refit" : "No open bay work or damage") });

            bool allOk = dockedOk && cargoOk && storesOk && noOpenOrder && undamaged && res.CurrentVariant != "other";
            res.AllChecksGreen = allOk;
            res.CanRefitProspector = allOk && res.CurrentVariant != "prospector";
            res.CanRefitStandard = allOk && res.CurrentVariant != "standard";
            return res;
        }

        private static readonly Regex RxCoreShop = new Regex(
            @"^The\s+(.+?)\s+stands\s+at\s+(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreShopWire = new Regex(
            @"^The\s+(.+?)\s+takes\s+orders\s+by\s+wire;",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreInHand = new Regex(
            @"^In\s+your\s+hands:\s*(.+?),\s+a\s+governed\s+Class\s+(I{1,3})\s+core\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreDelivered = new Regex(
            @"^The\s+shop\s+delivers\s+(.+?)\s+into\s+your\s+hands:\s+a\s+governed\s+Class\s+(I{1,3})\s+core",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreWorking = new Regex(
            @"^The\s+counter\s+is\s+(.+?):\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreNothing = new Regex(
            @"^You\s+hold\s+no\s+governed\s+core\s+and\s+the\s+counter\s+is\s+doing\s+nothing\s+for\s+you\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreBuyPreview = new Regex(
            @"^A\s+governed\s+Class\s+(I{1,3})\s+core:\s*(.+?),\s*made\s+in\s+([^\s]+)\s+IC\s+hours",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreBuyQueued = new Regex(
            @"^The\s+counter\s+takes\s+your\s+order\s+for\s+a\s+Class\s+(I{1,3})\s+core,\s*(.+?)\.(?:\s|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreFitPreview = new Regex(
            @"^Fitting\s+(.+?)\s+to\s+the\s+(.+?):\s*([^,]+),\s*([^\s]+)\s+IC\s+hours",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreFitQueued = new Regex(
            @"^The\s+counter\s+takes\s+the\s+(.+?)\s+in\s+hand\s+to\s+fit\s+(.+?),\s*(.+?)\.(?:\s|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreOfferRow = new Regex(
            @"^Core\s+#(\d+)([^:]*):\s*(.+?)\s+to\s+(.+?),\s*([^;]+);\s*(\d+)\s+days?\s+left\s+to\s+accept\s+it\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreNoOffers = new Regex(
            @"^No\s+core\s+offers\s+stand\s+to\s+or\s+from\s+you\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreSellQuote = new Regex(
            @"^The\s+fitting\s+shop\s+pays\s+(.+?)\s+for\s+core\s+#(\d+)\s+and\s+takes\s+its\s+title\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreSellSubmitted = new Regex(
            @"^You\s+hand\s+core\s+#(\d+)\s+across\s+the\s+counter\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreOfferPosted = new Regex(
            @"^You\s+offer\s+(?:the\s+.+?\s+with\s+her\s+)?core\s+#(\d+)\s+to\s+(.+?)\s+for\s+([^;]+);",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreOfferWithdrawn = new Regex(
            @"^Your\s+offer\s+of\s+core\s+#(\d+)\s+is\s+withdrawn\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxEndUserUnlisted = new Regex(
            @"^The\s+Registry\s+does\s+not\s+list\s+you\s+as\s+a\s+Class\s+III\s+end\s+user\.\s*\+enduser/apply\s+registers\s+you:\s*(.+?),\s+",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxEndUserRequired = new Regex(
            @"^A\s+Class\s+III\s+core\s+is\s+built\s+only\s+for\s+a\s+registered\s+end\s+user;\s*\+enduser/apply\s+registers\s+you\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxEndUserPreview = new Regex(
            @"^The\s+Registry\s+registers\s+you\s+as\s+a\s+Class\s+III\s+end\s+user\s+for\s+(.+?),\s*once\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxEndUserListed = new Regex(
            @"^The\s+Registry\s+lists\s+you\s+as\s+a\s+Class\s+III\s+end\s+user,\s*account\s+#(\d+)\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxEndUserDone = new Regex(
            @"^The\s+Registry\s+lists\s+you\s+as\s+a\s+Class\s+III\s+end\s+user:\s*([^\s]+)\s+paid,\s*account\s+#(\d+)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxEndUserSuspended = new Regex(
            @"^The\s+Registry\s+has\s+suspended\s+your\s+Class\s+III\s+end-user\s+registration,\s*account\s+#(\d+)\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCoreRefToken = new Regex(@"(#\d+)", RegexOptions.Compiled);

        public static string FormatCoreSellCommand(string coreRef, bool confirm)
        {
            string clean = (coreRef ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean)) return string.Empty;
            return confirm ? $"+core/sell {clean}=go" : $"+core/sell {clean}";
        }

        public static string FormatCoreOfferCommand(string targetRef, string buyer, decimal priceCredits)
        {
            string cleanTarget = (targetRef ?? string.Empty).Trim();
            string cleanBuyer = (buyer ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(cleanTarget) || string.IsNullOrEmpty(cleanBuyer) || priceCredits <= 0m)
                return string.Empty;
            long priceMinor = Math.Max(1L, (long)Math.Round(priceCredits * 100m, MidpointRounding.AwayFromZero));
            return $"+core/offer {cleanTarget}={cleanBuyer} price={priceMinor}";
        }

        public static string FormatCoreOfferWithdrawCommand(string targetRef)
        {
            string clean = (targetRef ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean)) return string.Empty;
            bool allDigits = true;
            for (int i = 0; i < clean.Length; i++)
            {
                if (!char.IsDigit(clean[i])) { allDigits = false; break; }
            }
            string normalized = allDigits ? $"#{clean}" : clean;
            return $"+core/offer {normalized}=withdraw";
        }

        public static ParsedCoreDesk ParseCoreLines(IReadOnlyList<string> rawLines)
        {
            var desk = new ParsedCoreDesk();
            if (rawLines == null || rawLines.Count == 0) return desk;
            var handIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var offerIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < rawLines.Count; i++)
            {
                string rawBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(rawBlock)) continue;
                string[] sublines = rawBlock.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int s = 0; s < sublines.Length; s++)
                {
                    string line = sublines[s].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    var sm = RxCoreShop.Match(line);
                    if (sm.Success)
                    {
                        desk.HasData = true;
                        desk.ShopName = sm.Groups[1].Value.Trim();
                        desk.ShopLocation = sm.Groups[2].Value.Trim();
                        continue;
                    }

                    var sw = RxCoreShopWire.Match(line);
                    if (sw.Success)
                    {
                        desk.HasData = true;
                        desk.ShopName = sw.Groups[1].Value.Trim();
                        desk.ShopLocation = "Wire counter";
                        continue;
                    }

                    var hm = RxCoreInHand.Match(line);
                    if (!hm.Success) hm = RxCoreDelivered.Match(line);
                    if (hm.Success)
                    {
                        desk.HasData = true;
                        desk.EmptyDesk = false;
                        string label = hm.Groups[1].Value.Trim();
                        var rm = RxCoreRefToken.Match(label);
                        string coreRef = rm.Success ? rm.Groups[1].Value : label;
                        var item = new ParsedCoreInHand
                        {
                            Label = label,
                            CoreRef = coreRef,
                            CoreClass = hm.Groups[2].Value.ToUpperInvariant()
                        };
                        if (handIdx.TryGetValue(coreRef, out int idx)) desk.CoresInHand[idx] = item;
                        else { handIdx[coreRef] = desk.CoresInHand.Count; desk.CoresInHand.Add(item); }
                        continue;
                    }

                    if (RxCoreNothing.IsMatch(line))
                    {
                        desk.HasData = true;
                        desk.EmptyDesk = true;
                        continue;
                    }

                    var wm = RxCoreWorking.Match(line);
                    if (wm.Success)
                    {
                        desk.HasData = true;
                        desk.EmptyDesk = false;
                        desk.CounterStatus = $"{wm.Groups[1].Value.Trim()}: {wm.Groups[2].Value.Trim()}";
                        continue;
                    }

                    var bqm = RxCoreBuyQueued.Match(line);
                    if (bqm.Success)
                    {
                        desk.HasData = true;
                        desk.EmptyDesk = false;
                        desk.CounterStatus = $"Class {bqm.Groups[1].Value.ToUpperInvariant()} core ordered ({bqm.Groups[2].Value.Trim()})";
                        continue;
                    }

                    var fqm = RxCoreFitQueued.Match(line);
                    if (fqm.Success)
                    {
                        desk.HasData = true;
                        desk.EmptyDesk = false;
                        desk.CounterStatus = $"Fitting {fqm.Groups[2].Value.Trim()} to {fqm.Groups[1].Value.Trim()} ({fqm.Groups[3].Value.Trim()})";
                        continue;
                    }

                    var bpm = RxCoreBuyPreview.Match(line);
                    if (bpm.Success)
                    {
                        desk.HasData = true;
                        desk.BuyPreviewClass = bpm.Groups[1].Value.ToUpperInvariant();
                        desk.BuyPreviewPrice = bpm.Groups[2].Value.Trim();
                        desk.BuyPreviewHours = bpm.Groups[3].Value.Trim();
                        continue;
                    }

                    var fpm = RxCoreFitPreview.Match(line);
                    if (fpm.Success)
                    {
                        desk.HasData = true;
                        desk.FitPreviewText = $"Fit {fpm.Groups[1].Value.Trim()} -> {fpm.Groups[2].Value.Trim()}: {fpm.Groups[3].Value.Trim()} ({fpm.Groups[4].Value.Trim()} IC hrs)";
                        continue;
                    }

                    if (RxCoreNoOffers.IsMatch(line))
                    {
                        desk.HasData = true;
                        desk.NoOffers = true;
                        continue;
                    }

                    var om = RxCoreOfferRow.Match(line);
                    if (om.Success)
                    {
                        desk.HasData = true;
                        desk.NoOffers = false;
                        string id = om.Groups[1].Value.Trim();
                        string withHull = om.Groups[2].Value.Trim().Trim('(', ')', ',', ' ');
                        int.TryParse(om.Groups[6].Value, out int days);
                        var offer = new ParsedCoreOffer
                        {
                            CoreId = id,
                            WithHull = withHull,
                            Seller = om.Groups[3].Value.Trim(),
                            Buyer = om.Groups[4].Value.Trim(),
                            PriceText = om.Groups[5].Value.Trim(),
                            DaysLeft = days,
                            InspectCommand = $"+core/accept #{id}",
                            AcceptCommand = $"+core/accept #{id}=go",
                            WithdrawCommand = FormatCoreOfferWithdrawCommand(id)
                        };
                        if (offerIdx.TryGetValue(id, out int idx)) desk.Offers[idx] = offer;
                        else { offerIdx[id] = desk.Offers.Count; desk.Offers.Add(offer); }
                        continue;
                    }

                    var sq = RxCoreSellQuote.Match(line);
                    if (sq.Success)
                    {
                        desk.HasData = true;
                        string cid = sq.Groups[2].Value.Trim();
                        desk.SellQuote = new ParsedCoreSellQuote
                        {
                            CoreId = cid,
                            PriceText = sq.Groups[1].Value.Trim(),
                            ConfirmCommand = $"+core/sell #{cid}=go"
                        };
                        continue;
                    }

                    var ss = RxCoreSellSubmitted.Match(line);
                    if (ss.Success)
                    {
                        desk.HasData = true;
                        string cid = ss.Groups[1].Value.Trim();
                        desk.SellQuote = null;
                        desk.CounterStatus = $"Core #{cid} handed across the counter for buy-back";
                        string key = $"#{cid}";
                        if (handIdx.TryGetValue(key, out int ridx))
                        {
                            desk.CoresInHand.RemoveAt(ridx);
                            handIdx.Clear();
                            for (int hi = 0; hi < desk.CoresInHand.Count; hi++)
                                handIdx[desk.CoresInHand[hi].CoreRef] = hi;
                        }
                        continue;
                    }

                    var op = RxCoreOfferPosted.Match(line);
                    if (op.Success)
                    {
                        desk.HasData = true;
                        desk.OfferStatusNotice = $"Private offer posted: Core #{op.Groups[1].Value.Trim()} -> {op.Groups[2].Value.Trim()} for {op.Groups[3].Value.Trim()} (28d)";
                        continue;
                    }

                    var ow = RxCoreOfferWithdrawn.Match(line);
                    if (ow.Success)
                    {
                        desk.HasData = true;
                        string cid = ow.Groups[1].Value.Trim();
                        if (offerIdx.TryGetValue(cid, out int oidx))
                        {
                            desk.Offers.RemoveAt(oidx);
                            offerIdx.Clear();
                            for (int oi = 0; oi < desk.Offers.Count; oi++)
                                offerIdx[desk.Offers[oi].CoreId] = oi;
                        }
                        desk.OfferStatusNotice = $"Private offer on Core #{cid} withdrawn.";
                        continue;
                    }

                    var eud = RxEndUserDone.Match(line);
                    if (eud.Success)
                    {
                        desk.HasData = true;
                        desk.EndUserStatus = new ParsedEndUserStatus
                        {
                            State = EndUserStandingState.Registered,
                            FeeText = eud.Groups[1].Value.Trim(),
                            AccountId = eud.Groups[2].Value.Trim(),
                            DetailText = $"Registered Class III end user (account #{eud.Groups[2].Value.Trim()}; {eud.Groups[1].Value.Trim()} paid)"
                        };
                        continue;
                    }

                    var eul = RxEndUserListed.Match(line);
                    if (eul.Success)
                    {
                        desk.HasData = true;
                        desk.EndUserStatus = new ParsedEndUserStatus
                        {
                            State = EndUserStandingState.Registered,
                            AccountId = eul.Groups[1].Value.Trim(),
                            DetailText = $"Registered Class III end user (account #{eul.Groups[1].Value.Trim()})"
                        };
                        continue;
                    }

                    var eus = RxEndUserSuspended.Match(line);
                    if (eus.Success)
                    {
                        desk.HasData = true;
                        desk.EndUserStatus = new ParsedEndUserStatus
                        {
                            State = EndUserStandingState.Suspended,
                            AccountId = eus.Groups[1].Value.Trim(),
                            DetailText = $"Class III end-user registration suspended (account #{eus.Groups[1].Value.Trim()})"
                        };
                        continue;
                    }

                    var eup = RxEndUserPreview.Match(line);
                    if (eup.Success)
                    {
                        desk.HasData = true;
                        desk.EndUserStatus = new ParsedEndUserStatus
                        {
                            State = EndUserStandingState.Preview,
                            FeeText = eup.Groups[1].Value.Trim(),
                            DetailText = $"Class III end-user registration: {eup.Groups[1].Value.Trim()} once (+enduser/apply go)"
                        };
                        continue;
                    }

                    var euu = RxEndUserUnlisted.Match(line);
                    if (euu.Success)
                    {
                        desk.HasData = true;
                        desk.EndUserStatus = new ParsedEndUserStatus
                        {
                            State = EndUserStandingState.Unlisted,
                            FeeText = euu.Groups[1].Value.Trim(),
                            DetailText = $"Not registered as Class III end user ({euu.Groups[1].Value.Trim()} one-time fee)"
                        };
                        continue;
                    }

                    if (RxEndUserRequired.IsMatch(line))
                    {
                        desk.HasData = true;
                        desk.EndUserStatus = new ParsedEndUserStatus
                        {
                            State = EndUserStandingState.Unlisted,
                            DetailText = "Class III core requires Registry end-user registration (+enduser/apply)"
                        };
                    }
                }
            }

            return desk;
        }

        private static readonly Regex RxCreditLine = new Regex(
            @"^Credit:\s*([^,]+?)\s+posted,\s*([^,]+?)\s+held,\s*(.+?)\s+available\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCreditNone = new Regex(
            @"^No\s+credit\s+account\s+is\s+open\s+in\s+your\s+name\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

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

                    var cm = RxCreditLine.Match(line);
                    if (cm.Success)
                    {
                        res.HasCredit = true;
                        res.HasCreditAccount = true;
                        res.PostedText = cm.Groups[1].Value.Trim();
                        res.HeldText = cm.Groups[2].Value.Trim();
                        res.AvailableText = cm.Groups[3].Value.Trim();
                        continue;
                    }

                    if (RxCreditNone.IsMatch(line))
                    {
                        res.HasCredit = true;
                        res.HasCreditAccount = false;
                        res.PostedText = "0.00cr";
                        res.HeldText = "0.00cr";
                        res.AvailableText = "0.00cr";
                        continue;
                    }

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

    public sealed class ParsedBaySection
    {
        public string Name = string.Empty;
        public string Condition = string.Empty;
        public int Current;
        public int Max;
        public int Pct;
    }

    public sealed class ParsedBayComponent
    {
        public string Section = string.Empty;
        public string Name = string.Empty;
        public string Condition = string.Empty;
        public bool HasAmmo;
        public int AmmoCurrent;
        public int AmmoMax;
        public int AmmoPct;
    }

    public sealed class ParsedBayQuotedJob
    {
        public string Description = string.Empty;
        public string Kind = string.Empty;
        public string Target = string.Empty;
        public string OrderToken = string.Empty;
        public string CostText = string.Empty;
        public string HoursText = string.Empty;
        public string StorePartCostText = string.Empty;
        public string StorePartUnavailable = string.Empty;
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

    public sealed class ParsedBayReport
    {
        public bool HasReport;
        public string HullName = string.Empty;
        public string HullRef = string.Empty;
        public string FacilitySummary = string.Empty;
        public bool InWorkshop;
        public bool InCarrierBay;
        public bool AwayFromPort;
        public string ConditionState = string.Empty;
        public bool NothingNeedsDoing;
        public string AllQuoteCost = string.Empty;
        public string AllQuoteHours = string.Empty;
        public string FloorCostText = string.Empty;
        public string HoldDrawSummary = string.Empty;
        public string MagazineSplitSummary = string.Empty;
        public bool HasBale;
        public int BaleAlloysKg;
        public int BaleFittingsKg;
        public bool SalvorAtRisk;
        public string HeldForOwner = string.Empty;
        public string BerthState = "none";
        public bool IsScrapped;
        public bool IsSettling;
        public string RightSummary = string.Empty;
        public bool HasTitleRight;
        public int ActiveOrderSeq;
        public string ActiveOrderStatus = string.Empty;
        public string ActiveOrderSummary = string.Empty;
        public List<ParsedBaySection> Sections { get; } = new List<ParsedBaySection>();
        public List<ParsedBayComponent> Components { get; } = new List<ParsedBayComponent>();
        public List<ParsedBayQuotedJob> QuotedJobs { get; } = new List<ParsedBayQuotedJob>();
        public List<string> ElsewhereNotices { get; } = new List<string>();
        public string ActionNotice = string.Empty;
        public bool HasDamage;
        public bool HasShortAmmo;
    }

    public sealed class ParsedCoreInHand
    {
        public string Label = string.Empty;
        public string CoreRef = string.Empty;
        public string CoreClass = string.Empty;
    }

    public sealed class ParsedCoreOffer
    {
        public string CoreId = string.Empty;
        public string WithHull = string.Empty;
        public string Seller = string.Empty;
        public string Buyer = string.Empty;
        public string PriceText = string.Empty;
        public int DaysLeft;
        public string InspectCommand = string.Empty;
        public string AcceptCommand = string.Empty;
        public string WithdrawCommand = string.Empty;
    }

    public sealed class ParsedCoreSellQuote
    {
        public string CoreId = string.Empty;
        public string PriceText = string.Empty;
        public string ConfirmCommand = string.Empty;
    }

    public enum EndUserStandingState
    {
        Unknown = 0,
        Unlisted = 1,
        Preview = 2,
        Registered = 3,
        Suspended = 4
    }

    public sealed class ParsedEndUserStatus
    {
        public EndUserStandingState State = EndUserStandingState.Unknown;
        public string AccountId = string.Empty;
        public string FeeText = string.Empty;
        public string DetailText = string.Empty;
    }

    public sealed class ParsedCoreDesk
    {
        public bool HasData;
        public string ShopName = string.Empty;
        public string ShopLocation = string.Empty;
        public string CounterStatus = string.Empty;
        public bool EmptyDesk;
        public bool NoOffers;
        public string BuyPreviewClass = string.Empty;
        public string BuyPreviewPrice = string.Empty;
        public string BuyPreviewHours = string.Empty;
        public string FitPreviewText = string.Empty;
        public ParsedCoreSellQuote SellQuote;
        public ParsedEndUserStatus EndUserStatus;
        public string OfferStatusNotice = string.Empty;
        public List<ParsedCoreInHand> CoresInHand { get; } = new List<ParsedCoreInHand>();
        public List<ParsedCoreOffer> Offers { get; } = new List<ParsedCoreOffer>();
    }

    public sealed class ParsedAccountStanding
    {
        public bool HasCredit;
        public bool HasCreditAccount;
        public string PostedText = string.Empty;
        public string HeldText = string.Empty;
        public string AvailableText = string.Empty;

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

    // ── Wave K: Visual Sortie Roster & Launch Board (`+sortie`) + Pilot Medical & Condition Strip ──

    public sealed class ParsedSortieDraft
    {
        public int DraftId;
        public int Revision;
        public int OrganizerId;
        public string InspectCommand = string.Empty;
        public string ActiveCommand = string.Empty;
        public string DiscardCommand = string.Empty;
        public string ActivateMiningCommand = string.Empty;
        public string ActivateCombatCommand = string.Empty;
        public string ActivateRecoveryCommand = string.Empty;
    }

    public sealed class ParsedSortieSlot
    {
        public int Slot;
        public string UnitId = string.Empty;
        public string ControllerKind = "unknown";
        public string ControllerId = string.Empty;
        public bool NeedsNpcSeat;
        public string SeatCommand = string.Empty;
        public string LaunchCommand = string.Empty;
        public string RecoverCommand = string.Empty;
        public string CancelLaunchCommand = string.Empty;
        public bool? AboardOk;
        public bool? DeployOk;
        public bool? OperateOk;
        public string UnitCondition = string.Empty;
        public bool? UnitReady;
        public string PersonnelStatus = string.Empty;
        public bool? PersonnelOk;
        public string FlightPhase = string.Empty;
        public string HistoryRef = string.Empty;
    }

    public sealed class ParsedSortieBoard
    {
        public bool HasData;
        public List<ParsedSortieDraft> Drafts { get; } = new List<ParsedSortieDraft>();
        public string WorkPointText = string.Empty;
        public int ActiveDraftId;
        public int ActivationRev;
        public int SourceDraftRev;
        public string ActiveState = string.Empty;
        public string DutyLabel = string.Empty;
        public bool? ReservationsOk;
        public string BerthSummary = string.Empty;
        public bool? BerthReady;
        public bool DepartureBlocked;
        public List<ParsedSortieSlot> Slots { get; } = new List<ParsedSortieSlot>();
        public string PreflightCommand = string.Empty;
        public string LaunchAllCommand = string.Empty;
        public string OperationCommand = string.Empty;
        public string DeactivateCommand = string.Empty;
        public string EndOperationCommand = string.Empty;
    }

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
        private static readonly Regex RxSortieDraft = new Regex(
            @"^Draft\s+(\d+),\s*revision\s+(\d+),\s*organizer\s+#(\d+)\s+—\s+\+sortie/plan\s+(\d+):(\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieWpNamed = new Regex(
            @"^Work\s+point:\s+cell\s+(\d+),(\d+)\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieWpNone = new Regex(
            @"^Work\s+point:\s+none\s+named\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieActiveHead = new Regex(
            @"^(Prepared|Closed)\s+detachment\s+for\s+draft\s+(\d+),\s*activation\s+revision\s+(\d+)\s*\(source\s+draft\s+revision\s+(\d+),\s*duty\s+([^)]+)\)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortiePreflightHead = new Regex(
            @"^Launch\s+preflight\s+for\s+draft\s+(\d+),\s*activation\s+revision\s+(\d+)\s*\(accepted\s+draft\s+revision\s+(\d+),\s*([^)]+)\)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieOpHead = new Regex(
            @"^(Open|Ended)\s+operation\s+(\d+):(\d+):(\d+);\s*accepted\s+draft\s+revision\s+(\d+)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieActiveSlot = new Regex(
            @"^Slot\s+(\d+):\s*unit\s+(#\d+)\s+—\s+(player|NPC)\s+(#\d+)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieSeatCmd = new Regex(
            @"^Arrange\s+NPC\s+station:\s*\+sortie/seat\s+(\d+):(\d+)=(\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortiePreflightSlot = new Regex(
            @"^Slot\s+(\d+):\s*unit\s+(#\d+);\s*operator\s+(#\d+)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieOpSlot = new Regex(
            @"^Slot\s+(\d+):\s*unit\s+(#\d+)\s+—\s+last\s+confirmed\s+([^;]+);\s*history:\s*\+sortie/history\s+(#\d+:\d+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieOpSlotNone = new Regex(
            @"^Slot\s+(\d+):\s*unit\s+(#\d+)\s+—\s+no\s+departure\s+recorded\s+for\s+this\s+operation\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieResOk = new Regex(
            @"^Accepted\s+unit/person\s+reservations\s+intact:\s*(yes|no)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieBerthOk = new Regex(
            @"^Carrier\s+surface\s+berth:\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieBerthBad = new Regex(
            @"^Carrier\s+surface\s+berth\s+unavailable:\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieUnitAboard = new Regex(
            @"^Unit\s+currently\s+aboard\s+selected\s+carrier:\s*(yes|no)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieDeployAuth = new Regex(
            @"^Your\s+Deploy\s+authority:\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieCrewAuth = new Regex(
            @"^Operator\s+OperateCrew\s+authority:\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieUnitCond = new Regex(
            @"^Unit\s+condition:\s*([^;]+);\s*power\s+(yes|no);\s*control\s+(yes|no);\s*self\s+movement\s+(yes|no);\s*weapons\s+(yes|no)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieNpcPers = new Regex(
            @"^NPC\s+personnel:\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortiePlayerPers = new Regex(
            @"^Player\s+currently\s+aboard\s+selected\s+carrier:\s*(yes|no);\s*accepted\s+physical\s+helm\s+station\s+present:\s*(yes|no)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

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

        public static ParsedSortieBoard ParseSortieBoardLines(IReadOnlyList<string> rawLines)
        {
            var board = new ParsedSortieBoard();
            if (rawLines == null || rawLines.Count == 0) return board;

            var draftMap = new Dictionary<int, ParsedSortieDraft>();
            var slotMap = new Dictionary<int, ParsedSortieSlot>();
            int currentSlot = 0;

            ParsedSortieSlot GetSlot(int num, string unitId)
            {
                if (!slotMap.TryGetValue(num, out var s))
                {
                    s = new ParsedSortieSlot { Slot = num, UnitId = unitId ?? string.Empty };
                    slotMap[num] = s;
                }
                else if (!string.IsNullOrEmpty(unitId))
                {
                    s.UnitId = unitId;
                }
                return s;
            }

            for (int i = 0; i < rawLines.Count; i++)
            {
                string rawBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(rawBlock)) continue;
                string[] sublines = rawBlock.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int k = 0; k < sublines.Length; k++)
                {
                    string line = sublines[k].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    var dm = RxSortieDraft.Match(line);
                    if (dm.Success)
                    {
                        board.HasData = true;
                        int.TryParse(dm.Groups[1].Value, out int dId);
                        int.TryParse(dm.Groups[2].Value, out int rev);
                        int.TryParse(dm.Groups[3].Value, out int orgId);
                        draftMap[dId] = new ParsedSortieDraft
                        {
                            DraftId = dId,
                            Revision = rev,
                            OrganizerId = orgId,
                            InspectCommand = $"+sortie/plan {orgId}:{dId}",
                            ActiveCommand = $"+sortie/active {dId}",
                            DiscardCommand = $"+sortie/discard {dId}:{rev}",
                            ActivateMiningCommand = $"+sortie/activate {dId}:{rev}=mining",
                            ActivateCombatCommand = $"+sortie/activate {dId}:{rev}=combat",
                            ActivateRecoveryCommand = $"+sortie/activate {dId}:{rev}=recovery"
                        };
                        continue;
                    }

                    var wpm = RxSortieWpNamed.Match(line);
                    if (wpm.Success)
                    {
                        board.HasData = true;
                        board.WorkPointText = $"Cell {wpm.Groups[1].Value},{wpm.Groups[2].Value}";
                        continue;
                    }
                    if (RxSortieWpNone.IsMatch(line))
                    {
                        board.HasData = true;
                        board.WorkPointText = "Default (6 cells off ramp)";
                        continue;
                    }

                    var ah = RxSortieActiveHead.Match(line);
                    if (ah.Success)
                    {
                        board.HasData = true;
                        board.ActiveState = ah.Groups[1].Value.Equals("Prepared", StringComparison.OrdinalIgnoreCase) ? "prepared" : "closed";
                        int.TryParse(ah.Groups[2].Value, out board.ActiveDraftId);
                        int.TryParse(ah.Groups[3].Value, out board.ActivationRev);
                        int.TryParse(ah.Groups[4].Value, out board.SourceDraftRev);
                        board.DutyLabel = ah.Groups[5].Value.Trim();
                        currentSlot = 0;
                        continue;
                    }

                    var ph = RxSortiePreflightHead.Match(line);
                    if (ph.Success)
                    {
                        board.HasData = true;
                        if (string.IsNullOrEmpty(board.ActiveState)) board.ActiveState = "prepared";
                        int.TryParse(ph.Groups[1].Value, out board.ActiveDraftId);
                        int.TryParse(ph.Groups[2].Value, out board.ActivationRev);
                        int.TryParse(ph.Groups[3].Value, out board.SourceDraftRev);
                        board.DutyLabel = ph.Groups[4].Value.Trim();
                        currentSlot = 0;
                        continue;
                    }

                    var oh = RxSortieOpHead.Match(line);
                    if (oh.Success)
                    {
                        board.HasData = true;
                        board.ActiveState = oh.Groups[1].Value.Equals("Open", StringComparison.OrdinalIgnoreCase) ? "open_op" : "ended_op";
                        int.TryParse(oh.Groups[3].Value, out board.ActiveDraftId);
                        int.TryParse(oh.Groups[4].Value, out board.ActivationRev);
                        int.TryParse(oh.Groups[5].Value, out board.SourceDraftRev);
                        currentSlot = 0;
                        continue;
                    }

                    var resM = RxSortieResOk.Match(line);
                    if (resM.Success)
                    {
                        board.HasData = true;
                        board.ReservationsOk = resM.Groups[1].Value.Equals("yes", StringComparison.OrdinalIgnoreCase);
                        continue;
                    }

                    var bOk = RxSortieBerthOk.Match(line);
                    if (bOk.Success)
                    {
                        board.HasData = true;
                        board.BerthReady = true;
                        board.BerthSummary = bOk.Groups[1].Value.Trim();
                        continue;
                    }

                    var bBad = RxSortieBerthBad.Match(line);
                    if (bBad.Success)
                    {
                        board.HasData = true;
                        board.BerthReady = false;
                        board.BerthSummary = bBad.Groups[1].Value.Trim();
                        continue;
                    }

                    if (line.StartsWith("Carrier departure clearance is filed", StringComparison.OrdinalIgnoreCase))
                    {
                        board.HasData = true;
                        board.DepartureBlocked = true;
                        continue;
                    }

                    var asM = RxSortieActiveSlot.Match(line);
                    if (asM.Success)
                    {
                        board.HasData = true;
                        int.TryParse(asM.Groups[1].Value, out int sNum);
                        var s = GetSlot(sNum, asM.Groups[2].Value);
                        s.ControllerKind = asM.Groups[3].Value.Equals("NPC", StringComparison.OrdinalIgnoreCase) ? "npc" : "player";
                        s.ControllerId = asM.Groups[4].Value;
                        currentSlot = sNum;
                        continue;
                    }

                    var seatM = RxSortieSeatCmd.Match(line);
                    if (seatM.Success)
                    {
                        board.HasData = true;
                        int.TryParse(seatM.Groups[3].Value, out int sNum);
                        var s = GetSlot(sNum, string.Empty);
                        s.NeedsNpcSeat = true;
                        s.SeatCommand = $"+sortie/seat {seatM.Groups[1].Value}:{seatM.Groups[2].Value}={sNum}";
                        continue;
                    }

                    var psM = RxSortiePreflightSlot.Match(line);
                    if (psM.Success)
                    {
                        board.HasData = true;
                        int.TryParse(psM.Groups[1].Value, out int sNum);
                        var s = GetSlot(sNum, psM.Groups[2].Value);
                        if (string.IsNullOrEmpty(s.ControllerId)) s.ControllerId = psM.Groups[3].Value;
                        currentSlot = sNum;
                        continue;
                    }

                    var opSM = RxSortieOpSlot.Match(line);
                    if (opSM.Success)
                    {
                        board.HasData = true;
                        int.TryParse(opSM.Groups[1].Value, out int sNum);
                        var s = GetSlot(sNum, opSM.Groups[2].Value);
                        s.FlightPhase = opSM.Groups[3].Value.Trim();
                        s.HistoryRef = opSM.Groups[4].Value.Trim();
                        currentSlot = sNum;
                        continue;
                    }

                    var opNone = RxSortieOpSlotNone.Match(line);
                    if (opNone.Success)
                    {
                        board.HasData = true;
                        int.TryParse(opNone.Groups[1].Value, out int sNum);
                        var s = GetSlot(sNum, opNone.Groups[2].Value);
                        s.FlightPhase = "unlaunched";
                        currentSlot = sNum;
                        continue;
                    }

                    if (currentSlot > 0 && slotMap.TryGetValue(currentSlot, out var cur))
                    {
                        var ua = RxSortieUnitAboard.Match(line);
                        if (ua.Success) { cur.AboardOk = ua.Groups[1].Value.Equals("yes", StringComparison.OrdinalIgnoreCase); continue; }
                        var da = RxSortieDeployAuth.Match(line);
                        if (da.Success) { cur.DeployOk = da.Groups[1].Value.IndexOf("allowed", StringComparison.OrdinalIgnoreCase) >= 0; continue; }
                        var ca = RxSortieCrewAuth.Match(line);
                        if (ca.Success) { cur.OperateOk = ca.Groups[1].Value.IndexOf("allowed", StringComparison.OrdinalIgnoreCase) >= 0; continue; }
                        var uc = RxSortieUnitCond.Match(line);
                        if (uc.Success)
                        {
                            cur.UnitCondition = uc.Groups[1].Value.Trim();
                            cur.UnitReady =
                                uc.Groups[2].Value.Equals("yes", StringComparison.OrdinalIgnoreCase) &&
                                uc.Groups[3].Value.Equals("yes", StringComparison.OrdinalIgnoreCase) &&
                                uc.Groups[4].Value.Equals("yes", StringComparison.OrdinalIgnoreCase);
                            continue;
                        }
                        var np = RxSortieNpcPers.Match(line);
                        if (np.Success)
                        {
                            cur.ControllerKind = "npc";
                            cur.PersonnelStatus = np.Groups[1].Value.Trim();
                            cur.PersonnelOk = cur.PersonnelStatus.IndexOf("aboard now", StringComparison.OrdinalIgnoreCase) >= 0;
                            continue;
                        }
                        var pp = RxSortiePlayerPers.Match(line);
                        if (pp.Success)
                        {
                            cur.ControllerKind = "player";
                            bool aboard = pp.Groups[1].Value.Equals("yes", StringComparison.OrdinalIgnoreCase);
                            bool helm = pp.Groups[2].Value.Equals("yes", StringComparison.OrdinalIgnoreCase);
                            cur.PersonnelOk = aboard && helm;
                            cur.PersonnelStatus = aboard ? (helm ? "Aboard · helm ready" : "Aboard · helm missing") : "Not aboard carrier";
                        }
                    }
                }
            }

            foreach (var d in draftMap.Values) board.Drafts.Add(d);
            board.Drafts.Sort((a, b) => a.DraftId.CompareTo(b.DraftId));

            if (board.ActiveDraftId > 0 && board.ActivationRev > 0)
            {
                string fence = $"{board.ActiveDraftId}:{board.ActivationRev}";
                board.PreflightCommand = $"+sortie/preflight {fence}";
                board.LaunchAllCommand = $"+sortie/launch {fence}=all";
                board.OperationCommand = $"+sortie/operation {fence}";
                board.DeactivateCommand = $"+sortie/deactivate {fence}";
                board.EndOperationCommand = $"+sortie/end {fence}";
                foreach (var s in slotMap.Values)
                {
                    if (s.ControllerKind == "npc" && string.IsNullOrEmpty(s.SeatCommand))
                        s.SeatCommand = $"+sortie/seat {fence}={s.Slot}";
                    s.LaunchCommand = $"+sortie/launch {fence}={s.Slot}";
                    s.RecoverCommand = $"+sortie/recover {fence}={s.Slot}";
                    s.CancelLaunchCommand = $"+sortie/cancel-launch {fence}={s.Slot}";
                }
            }
            foreach (var s in slotMap.Values) board.Slots.Add(s);
            board.Slots.Sort((a, b) => a.Slot.CompareTo(b.Slot));
            return board;
        }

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
                            WorkedPct = Math.Max(0, Math.Min(100, (int)Math.Round(worked * 100.0 / floor))),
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

    // ── Wave NL: Public Market Depth Order-Book Ladder (`+market/depth`) ────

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
        public string VolumeText = "0.00cr";
        public bool EmptyDepth;
        public int TotalDepthQty;
        public long WeightedAvgMinor;
        public readonly List<ParsedMarketDepthLevel> Levels = new List<ParsedMarketDepthLevel>();
    }

    public static class TacSimMarketDepthParser
    {
        private static readonly Regex RxDepthHead = new Regex(
            @"^([a-z0-9_]+):([a-z0-9_]+)\s+in\s+([a-z0-9_\-]+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxDepthTape = new Regex(
            @"^last\s+trade:\s*(.+?)\s{2,}band:\s*(.+?)\.\.(.+?)\s{2,}volume\s*\((\d+)\s*d\):\s*(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxDepthLine = new Regex(
            @"^depth:\s*(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxDepthBucket = new Regex(
            @"([^\s×x]+)[×x](\d+)",
            RegexOptions.Compiled);

        private static readonly Regex RxMoneyNum = new Regex(
            @"(\d+(?:,\d{3})*(?:\.\d+)?)",
            RegexOptions.Compiled);

        private static long ParsePriceMinor(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0L;
            var m = RxMoneyNum.Match(text);
            if (!m.Success) return 0L;
            string cleaned = m.Groups[1].Value.Replace(",", string.Empty);
            if (decimal.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal major) && major > 0m)
                return (long)Math.Round(major * 100m, MidpointRounding.AwayFromZero);
            return 0L;
        }

        public static ParsedMarketDepthBook ParseMarketDepthLines(IReadOnlyList<string> rawLines)
        {
            var book = new ParsedMarketDepthBook();
            if (rawLines == null || rawLines.Count == 0) return book;

            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    string line = lines[j].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    var hm = RxDepthHead.Match(line);
                    if (hm.Success)
                    {
                        book = new ParsedMarketDepthBook
                        {
                            HasData = true,
                            GoodCode = hm.Groups[2].Value.Trim().ToLowerInvariant(),
                            Venue = hm.Groups[3].Value.Trim().ToLowerInvariant()
                        };
                        continue;
                    }

                    if (!book.HasData) continue;

                    var tm = RxDepthTape.Match(line);
                    if (tm.Success)
                    {
                        book.LastTradeText = tm.Groups[1].Value.Trim();
                        book.BandLoText = tm.Groups[2].Value.Trim();
                        book.BandHiText = tm.Groups[3].Value.Trim();
                        int.TryParse(tm.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int wDays);
                        book.WindowDays = wDays > 0 ? wDays : 7;
                        book.VolumeText = tm.Groups[5].Value.Trim();
                        continue;
                    }

                    var dm = RxDepthLine.Match(line);
                    if (dm.Success)
                    {
                        string rest = dm.Groups[1].Value.Trim();
                        book.Levels.Clear();
                        book.TotalDepthQty = 0;
                        book.WeightedAvgMinor = 0L;
                        if (rest == "—" || rest == "-" || rest.Equals("none", StringComparison.OrdinalIgnoreCase))
                        {
                            book.EmptyDepth = true;
                            continue;
                        }
                        book.EmptyDepth = false;
                        var matches = RxDepthBucket.Matches(rest);
                        int maxQty = 0;
                        int cumQty = 0;
                        long weightedSum = 0L;
                        for (int mIdx = 0; mIdx < matches.Count; mIdx++)
                        {
                            var bm = matches[mIdx];
                            string pTxt = bm.Groups[1].Value.Trim();
                            int qty = int.TryParse(bm.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int qVal) ? qVal : 0;
                            if (qty <= 0) continue;
                            long pMinor = ParsePriceMinor(pTxt);
                            cumQty += qty;
                            if (qty > maxQty) maxQty = qty;
                            if (pMinor > 0L) weightedSum += pMinor * qty;
                            book.Levels.Add(new ParsedMarketDepthLevel
                            {
                                PriceText = pTxt,
                                PriceMinor = pMinor,
                                Quantity = qty,
                                CumulativeQty = cumQty
                            });
                        }
                        book.TotalDepthQty = cumQty;
                        book.WeightedAvgMinor = cumQty > 0 ? weightedSum / cumQty : 0L;
                        for (int li = 0; li < book.Levels.Count; li++)
                        {
                            book.Levels[li].SharePct = maxQty > 0
                                ? Math.Max(8, (int)Math.Round((book.Levels[li].Quantity * 100.0) / maxQty))
                                : 100;
                        }
                        if (book.Levels.Count == 0)
                            book.EmptyDepth = true;
                    }
                }
            }

            return book;
        }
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

        public sealed class ParsedIndustryQuoteBillItem
        {
            public string GoodSlug;
            public int RequiredQty;
            public bool IsPart;
        }

        public sealed class ParsedIndustryQuote
        {
            public string Recipe;
            public int Quantity;
            public bool IsYard;
            public string BillText;
            public List<ParsedIndustryQuoteBillItem> BillItems = new List<ParsedIndustryQuoteBillItem>();
            public string IcDaysText;
            public int WorkUnits;
            public string FeeText;
            public string BookingFeeText;
        }

        public sealed class ParsedCommissionedHull
        {
            public string OrderId;
            public string Mark;
        }

        public sealed class ParsedPrivateAskNotice
        {
            public string OrderId;
            public string Seller;
            public int Quantity;
            public string GoodSlug;
            public string PriceText;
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

        /// <summary>
        /// Wave NV: All 28 works recipes from `crates/tacsim/content/industry/recipes-v2.json`,
        /// pinned directly by `TacSimWaveNVIndustryTests`.
        /// </summary>
        public static readonly IndustryCatalogEntry[] WorksCatalog =
        {
            new IndustryCatalogEntry { Id = "ap_30", Label = "30 mm AP rounds", InputsSummary = "1 structural_alloys + 1 carbon_ore + 1 volatiles", OutputSummary = "500 ammo_ap_30", Category = IndustryCatalogCategory.Munitions, WorkUnits = 122 },
            new IndustryCatalogEntry { Id = "ball_762", Label = "7.62 mm ball, boxed", InputsSummary = "1 structural_alloys + 1 carbon_ore + 1 volatiles", OutputSummary = "240 ammo_ball_762", Category = IndustryCatalogCategory.Munitions, WorkUnits = 122 },
            new IndustryCatalogEntry { Id = "carbon_feedstock", Label = "Carbon feedstock pressing", InputsSummary = "5 carbon_ore", OutputSummary = "4 carbon_feedstock", Category = IndustryCatalogCategory.Refining, WorkUnits = 4 },
            new IndustryCatalogEntry { Id = "fittings", Label = "Fittings batch", InputsSummary = "5 structural_alloys + 1 carbon_ore", OutputSummary = "5 industrial_parts", Category = IndustryCatalogCategory.Refining, WorkUnits = 6 },
            new IndustryCatalogEntry { Id = "he_105", Label = "105 mm HE rounds", InputsSummary = "1 structural_alloys + 1 carbon_ore + 1 volatiles", OutputSummary = "40 ammo_he_105", Category = IndustryCatalogCategory.Munitions, WorkUnits = 122 },
            new IndustryCatalogEntry { Id = "metals", Label = "Metal ore milling", InputsSummary = "10 metal_ore", OutputSummary = "4 metals", Category = IndustryCatalogCategory.Refining, WorkUnits = 2 },
            new IndustryCatalogEntry { Id = "missile", Label = "Anti-armor missiles", InputsSummary = "1 structural_alloys + 1 carbon_ore + 1 volatiles", OutputSummary = "4 ammo_missile", Category = IndustryCatalogCategory.Munitions, WorkUnits = 122 },
            new IndustryCatalogEntry { Id = "module_command", Label = "Command core module", InputsSummary = "4 instrument_boards + 2 strategic_ore", OutputSummary = "1 × Command core module", Category = IndustryCatalogCategory.Modules, WorkUnits = 96 },
            new IndustryCatalogEntry { Id = "module_doctrine", Label = "Doctrine core module", InputsSummary = "1 instrument_boards + 1 strategic_ore", OutputSummary = "1 × Doctrine core module", Category = IndustryCatalogCategory.Modules, WorkUnits = 24 },
            new IndustryCatalogEntry { Id = "module_line", Label = "Line core module", InputsSummary = "2 instrument_boards + 1 strategic_ore", OutputSummary = "1 × Line core module", Category = IndustryCatalogCategory.Modules, WorkUnits = 48 },
            new IndustryCatalogEntry { Id = "mount_105", Label = "Main-gun mount", InputsSummary = "3 structural_alloys + 1 industrial_parts", OutputSummary = "1 × Main-gun mount", Category = IndustryCatalogCategory.Parts, WorkUnits = 120 },
            new IndustryCatalogEntry { Id = "mount_30", Label = "Autocannon mount", InputsSummary = "1 structural_alloys + 1 industrial_parts", OutputSummary = "1 × Autocannon mount", Category = IndustryCatalogCategory.Parts, WorkUnits = 60 },
            new IndustryCatalogEntry { Id = "mount_laser", Label = "Laser mount", InputsSummary = "2 structural_alloys + 2 industrial_parts + 1 instrument_boards", OutputSummary = "1 × Laser mount", Category = IndustryCatalogCategory.Parts, WorkUnits = 160 },
            new IndustryCatalogEntry { Id = "mount_mg", Label = "Coaxial mounts", InputsSummary = "1 industrial_parts", OutputSummary = "10 × Coaxial mounts", Category = IndustryCatalogCategory.Parts, WorkUnits = 24 },
            new IndustryCatalogEntry { Id = "pd_box", Label = "Point-defense rounds, boxed", InputsSummary = "1 structural_alloys + 1 carbon_ore + 1 volatiles", OutputSummary = "24 pd_box", Category = IndustryCatalogCategory.Munitions, WorkUnits = 122 },
            new IndustryCatalogEntry { Id = "plant_hauler", Label = "Hauler plant", InputsSummary = "25 structural_alloys + 8 industrial_parts + 2 carbon_ore", OutputSummary = "1 × Hauler plant", Category = IndustryCatalogCategory.Parts, WorkUnits = 480 },
            new IndustryCatalogEntry { Id = "plant_light", Label = "Light plants", InputsSummary = "1 industrial_parts + 1 carbon_ore", OutputSummary = "5 × Light plants", Category = IndustryCatalogCategory.Parts, WorkUnits = 60 },
            new IndustryCatalogEntry { Id = "plant_vehicle", Label = "Vehicle plant", InputsSummary = "2 structural_alloys + 1 industrial_parts + 1 carbon_ore", OutputSummary = "1 × Vehicle plant", Category = IndustryCatalogCategory.Parts, WorkUnits = 96 },
            new IndustryCatalogEntry { Id = "plant_walker", Label = "Walker plant", InputsSummary = "3 structural_alloys + 1 industrial_parts + 1 carbon_ore", OutputSummary = "1 × Walker plant", Category = IndustryCatalogCategory.Parts, WorkUnits = 120 },
            new IndustryCatalogEntry { Id = "pod_eccm", Label = "ECCM pods", InputsSummary = "3 strategic_ore + 2 instrument_boards + 2 industrial_parts", OutputSummary = "10 × ECCM pods", Category = IndustryCatalogCategory.Parts, WorkUnits = 120 },
            new IndustryCatalogEntry { Id = "pod_ecm", Label = "ECM pods", InputsSummary = "3 strategic_ore + 2 instrument_boards + 2 industrial_parts", OutputSummary = "10 × ECM pods", Category = IndustryCatalogCategory.Parts, WorkUnits = 120 },
            new IndustryCatalogEntry { Id = "rack_lr", Label = "Long-range rack", InputsSummary = "1 structural_alloys + 1 industrial_parts", OutputSummary = "1 × Long-range rack", Category = IndustryCatalogCategory.Parts, WorkUnits = 72 },
            new IndustryCatalogEntry { Id = "sight_thermal", Label = "Thermal sights", InputsSummary = "3 strategic_ore + 2 instrument_boards + 3 industrial_parts", OutputSummary = "10 × Thermal sights", Category = IndustryCatalogCategory.Parts, WorkUnits = 120 },
            new IndustryCatalogEntry { Id = "sight_visual", Label = "Visual sights", InputsSummary = "2 strategic_ore + 1 instrument_boards + 3 industrial_parts", OutputSummary = "10 × Visual sights", Category = IndustryCatalogCategory.Parts, WorkUnits = 60 },
            new IndustryCatalogEntry { Id = "spinal_round", Label = "Spinal gun rounds", InputsSummary = "1 structural_alloys + 1 carbon_ore + 1 volatiles", OutputSummary = "10 spinal_round", Category = IndustryCatalogCategory.Munitions, WorkUnits = 122 },
            new IndustryCatalogEntry { Id = "structural_alloys", Label = "Alloy refining", InputsSummary = "5 metals", OutputSummary = "4 structural_alloys", Category = IndustryCatalogCategory.Refining, WorkUnits = 9 },
            new IndustryCatalogEntry { Id = "torpedo", Label = "Space torpedoes", InputsSummary = "1 structural_alloys + 1 carbon_ore + 1 volatiles", OutputSummary = "2 torpedo", Category = IndustryCatalogCategory.Munitions, WorkUnits = 168 },
            new IndustryCatalogEntry { Id = "volatiles", Label = "Ice ore milling", InputsSummary = "20 ice_ore", OutputSummary = "8 volatiles", Category = IndustryCatalogCategory.Refining, WorkUnits = 2 }
        };

        /// <summary>
        /// Wave NV: All 17 shipyard hull recipes from `crates/tacsim/content/industry/hulls-v2.json`,
        /// pinned directly by `TacSimWaveNVIndustryTests`.
        /// </summary>
        public static readonly IndustryCatalogEntry[] YardCatalog =
        {
            new IndustryCatalogEntry { Id = "dray", Label = "Dray hull", InputsSummary = "163 structural_alloys + 55 industrial_parts", OutputSummary = "Ceres & Stickney Yards", Category = IndustryCatalogCategory.LightYard, WorkUnits = 288, IsYard = true },
            new IndustryCatalogEntry { Id = "dray_p", Label = "Dray-P hull", InputsSummary = "163 structural_alloys + 55 industrial_parts", OutputSummary = "Ceres & Stickney Yards", Category = IndustryCatalogCategory.LightYard, WorkUnits = 288, IsYard = true },
            new IndustryCatalogEntry { Id = "tv_prospector", Label = "Prospector hull", InputsSummary = "5 structural_alloys + 2 industrial_parts", OutputSummary = "Ceres & Stickney Yards", Category = IndustryCatalogCategory.LightYard, WorkUnits = 48, IsYard = true },
            new IndustryCatalogEntry { Id = "tv_escort", Label = "Escort hull", InputsSummary = "3 structural_alloys + 1 industrial_parts", OutputSummary = "Ceres & Stickney Yards", Category = IndustryCatalogCategory.LightYard, WorkUnits = 48, IsYard = true },
            new IndustryCatalogEntry { Id = "tv_tender", Label = "Tender hull", InputsSummary = "6 structural_alloys + 2 industrial_parts", OutputSummary = "Ceres & Stickney Yards", Category = IndustryCatalogCategory.LightYard, WorkUnits = 48, IsYard = true },
            new IndustryCatalogEntry { Id = "tv_wrecker", Label = "Wrecker hull", InputsSummary = "9 structural_alloys + 3 industrial_parts", OutputSummary = "Ceres & Stickney Yards", Category = IndustryCatalogCategory.LightYard, WorkUnits = 48, IsYard = true },
            new IndustryCatalogEntry { Id = "scout_mk1", Label = "Mk1 scout car hull", InputsSummary = "12 structural_alloys + 4 industrial_parts", OutputSummary = "Stickney Heavy Yard", Category = IndustryCatalogCategory.HeavyYard, WorkUnits = 48, HeavyYardOnly = true, IsYard = true },
            new IndustryCatalogEntry { Id = "line_tank", Label = "Line tank hull", InputsSummary = "20 structural_alloys + 7 industrial_parts", OutputSummary = "Stickney Heavy Yard", Category = IndustryCatalogCategory.HeavyYard, WorkUnits = 48, HeavyYardOnly = true, IsYard = true },
            new IndustryCatalogEntry { Id = "line_tank_eccm", Label = "Line tank (ECCM) hull", InputsSummary = "20 structural_alloys + 7 industrial_parts", OutputSummary = "Stickney Heavy Yard", Category = IndustryCatalogCategory.HeavyYard, WorkUnits = 48, HeavyYardOnly = true, IsYard = true },
            new IndustryCatalogEntry { Id = "line_tank_ecm", Label = "Line tank (ECM) hull", InputsSummary = "20 structural_alloys + 7 industrial_parts", OutputSummary = "Stickney Heavy Yard", Category = IndustryCatalogCategory.HeavyYard, WorkUnits = 48, HeavyYardOnly = true, IsYard = true },
            new IndustryCatalogEntry { Id = "line_tank_laser", Label = "Line tank (laser) hull", InputsSummary = "19 structural_alloys + 7 industrial_parts", OutputSummary = "Stickney Heavy Yard", Category = IndustryCatalogCategory.HeavyYard, WorkUnits = 48, HeavyYardOnly = true, IsYard = true },
            new IndustryCatalogEntry { Id = "line_tank_thermal", Label = "Line tank (thermal) hull", InputsSummary = "20 structural_alloys + 7 industrial_parts", OutputSummary = "Stickney Heavy Yard", Category = IndustryCatalogCategory.HeavyYard, WorkUnits = 48, HeavyYardOnly = true, IsYard = true },
            new IndustryCatalogEntry { Id = "heavy_mk1", Label = "Mk1 heavy tank hull", InputsSummary = "34 structural_alloys + 12 industrial_parts", OutputSummary = "Stickney Heavy Yard", Category = IndustryCatalogCategory.HeavyYard, WorkUnits = 72, HeavyYardOnly = true, IsYard = true },
            new IndustryCatalogEntry { Id = "biped_mk1", Label = "Mk1 biped hull", InputsSummary = "34 structural_alloys + 15 industrial_parts", OutputSummary = "Stickney Heavy Yard", Category = IndustryCatalogCategory.HeavyYard, WorkUnits = 72, HeavyYardOnly = true, IsYard = true },
            new IndustryCatalogEntry { Id = "biped_mk2", Label = "Mk2 biped hull", InputsSummary = "37 structural_alloys + 16 industrial_parts", OutputSummary = "Stickney Heavy Yard", Category = IndustryCatalogCategory.HeavyYard, WorkUnits = 72, HeavyYardOnly = true, IsYard = true },
            new IndustryCatalogEntry { Id = "tycho_crawler", Label = "Tycho crawler hull", InputsSummary = "100 structural_alloys + 34 industrial_parts", OutputSummary = "Stickney Heavy Yard", Category = IndustryCatalogCategory.HeavyYard, WorkUnits = 168, HeavyYardOnly = true, IsYard = true },
            new IndustryCatalogEntry { Id = "tycho_lifter", Label = "Tycho lifter hull", InputsSummary = "441 structural_alloys + 147 industrial_parts", OutputSummary = "Stickney Heavy Yard", Category = IndustryCatalogCategory.HeavyYard, WorkUnits = 720, HeavyYardOnly = true, IsYard = true }
        };

        private static readonly HashSet<string> YardRecipeIdSet = BuildYardRecipeIdSet();

        private static HashSet<string> BuildYardRecipeIdSet()
        {
            var s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < YardCatalog.Length; i++) s.Add(YardCatalog[i].Id);
            return s;
        }

        private static readonly Regex RxIndustryQuote = new Regex(
            @"^([A-Za-z0-9_.-]+)\s+x(\d+):\s*bill\s+(.+?);\s*([^;()]+?)\s+IC\s+days?\s*\((\d+)\s+work\s+units?\);\s*fee\s+([^;]+?);\s*booking\s+fee\s+([^;]+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxYardCommission = new Regex(
            @"^Order\s+(\d+):\s*the\s+yard\s+commissions\s+her\s+as\s+([^;]+?)(?:;|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxPrivateAskListed = new Regex(
            @"^(.+?)\s+lists\s+you\s+(\d+)\s+([A-Za-z0-9_.:-]+)\s+at\s+(.+?)\s+each\s+for\s+order\s+(\d+);",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxQuoteBillItem = new Regex(
            @"^\s*(\d+)\s+([A-Za-z0-9_.:-]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static string SanitizeIndustryToken(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder(raw.Length);
            string trimmed = raw.Trim();
            for (int i = 0; i < trimmed.Length; i++)
            {
                char ch = trimmed[i];
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '.' || ch == ':' || ch == '#' || ch == '-')
                    sb.Append(ch);
            }
            return sb.ToString();
        }

        private static string SanitizeOrgBeneficiary(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var sb = new StringBuilder(raw.Length);
            string trimmed = raw.Trim();
            for (int i = 0; i < trimmed.Length && sb.Length < 48; i++)
            {
                char ch = trimmed[i];
                if (ch == '\r' || ch == '\n' || ch == ';' || ch == '=') continue;
                sb.Append(ch);
            }
            return sb.ToString().Trim();
        }

        public static string BuildWorksQuoteCommand(string recipeId, int quantity = 1)
        {
            string safe = SanitizeIndustryToken(recipeId);
            int qty = Math.Max(1, Math.Min(99, quantity));
            return qty > 1 ? $"+works/quote {safe} {qty}" : $"+works/quote {safe}";
        }

        public static string BuildWorksOrderCommand(string recipeId, int quantity = 1, string orgName = null)
        {
            string safe = SanitizeIndustryToken(recipeId);
            int qty = Math.Max(1, Math.Min(99, quantity));
            string org = SanitizeOrgBeneficiary(orgName);
            string core = qty > 1 ? $"+works/order {safe} {qty}" : $"+works/order {safe}";
            return string.IsNullOrEmpty(org) ? core : $"{core}={org}";
        }

        public static string BuildYardOrderCommand(string recipeId, string orgName = null)
        {
            string safe = SanitizeIndustryToken(recipeId);
            string org = SanitizeOrgBeneficiary(orgName);
            return string.IsNullOrEmpty(org) ? $"+yard/order {safe}" : $"+yard/order {safe}={org}";
        }

        public static string BuildYardFundCommand(string recipeId, string orgName)
        {
            string safe = SanitizeIndustryToken(recipeId);
            string org = SanitizeOrgBeneficiary(orgName);
            if (string.IsNullOrEmpty(safe) || string.IsNullOrEmpty(org)) return string.Empty;
            return $"+yard/fund {safe}={org}";
        }

        public static string BuildIndustryBuyShortfallCommand(bool isYard, string orderId, string goodSlug)
        {
            string safeOrd = SanitizeIndustryToken(orderId);
            string safeGood = SanitizeIndustryToken(goodSlug).ToLowerInvariant();
            if (safeGood.StartsWith("tacsim:", StringComparison.Ordinal))
                safeGood = safeGood.Substring("tacsim:".Length);
            if (string.IsNullOrEmpty(safeOrd) || string.IsNullOrEmpty(safeGood)) return string.Empty;
            return $"{(isYard ? "+yard" : "+works")}/buy {safeOrd}={safeGood}";
        }

        public static string BuildBayStowCommand(string hullMark, string carrierHullId = null)
        {
            string safeHull = SanitizeOrgBeneficiary(hullMark);
            if (string.IsNullOrEmpty(safeHull)) return string.Empty;
            string safeCarrier = SanitizeOrgBeneficiary(carrierHullId);
            return string.IsNullOrEmpty(safeCarrier)
                ? $"+bay/stow {safeHull}"
                : $"+bay/stow {safeHull}={safeCarrier}";
        }

        public static ParsedIndustryQuote ParseIndustryQuoteLine(string rawLine)
        {
            if (string.IsNullOrWhiteSpace(rawLine)) return null;
            string plain = TacSimEconomyPanels.StripRichTags(rawLine).Trim();
            var m = RxIndustryQuote.Match(plain);
            if (!m.Success) return null;
            string recipe = m.Groups[1].Value.Trim();
            int qty = int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int qv) && qv > 0 ? qv : 1;
            int wu = int.TryParse(m.Groups[5].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int wv) && wv >= 0 ? wv : 0;
            string billText = m.Groups[3].Value.Trim();
            var q = new ParsedIndustryQuote
            {
                Recipe = recipe,
                Quantity = qty,
                IsYard = YardRecipeIdSet.Contains(recipe),
                BillText = billText,
                IcDaysText = m.Groups[4].Value.Trim(),
                WorkUnits = wu,
                FeeText = m.Groups[6].Value.Trim(),
                BookingFeeText = m.Groups[7].Value.Trim()
            };
            string[] parts = billText.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                var im = RxQuoteBillItem.Match(parts[i]);
                if (!im.Success) continue;
                if (!int.TryParse(im.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rQty) || rQty <= 0)
                    continue;
                string slug = im.Groups[2].Value.Trim().TrimEnd('.').ToLowerInvariant();
                if (slug.StartsWith("tacsim:", StringComparison.Ordinal))
                    slug = slug.Substring("tacsim:".Length);
                if (string.IsNullOrEmpty(slug)) continue;
                q.BillItems.Add(new ParsedIndustryQuoteBillItem
                {
                    GoodSlug = slug,
                    RequiredQty = rQty,
                    IsPart = slug.IndexOf("part.", StringComparison.OrdinalIgnoreCase) >= 0
                });
            }
            return q;
        }

        public static ParsedIndustryQuote ParseLatestIndustryQuote(IReadOnlyList<string> rawLines)
        {
            if (rawLines == null || rawLines.Count == 0) return null;
            ParsedIndustryQuote latest = null;
            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    var parsed = ParseIndustryQuoteLine(lines[j]);
                    if (parsed != null) latest = parsed;
                }
            }
            return latest;
        }

        public static ParsedCommissionedHull ParseLatestCommissionedHull(IReadOnlyList<string> rawLines)
        {
            if (rawLines == null || rawLines.Count == 0) return null;
            ParsedCommissionedHull latest = null;
            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    var m = RxYardCommission.Match(lines[j].Trim());
                    if (m.Success)
                    {
                        latest = new ParsedCommissionedHull
                        {
                            OrderId = m.Groups[1].Value.Trim(),
                            Mark = m.Groups[2].Value.Trim()
                        };
                    }
                }
            }
            return latest;
        }

        public static ParsedPrivateAskNotice ParseLatestPrivateAskNotice(IReadOnlyList<string> rawLines)
        {
            if (rawLines == null || rawLines.Count == 0) return null;
            ParsedPrivateAskNotice latest = null;
            for (int i = 0; i < rawLines.Count; i++)
            {
                string plainBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(plainBlock)) continue;
                string[] lines = plainBlock.Replace("\r\n", "\n").Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    var m = RxPrivateAskListed.Match(lines[j].Trim());
                    if (m.Success)
                    {
                        int qty = int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int qv) && qv > 0 ? qv : 1;
                        string slug = m.Groups[3].Value.Trim().ToLowerInvariant();
                        if (slug.StartsWith("tacsim:", StringComparison.Ordinal))
                            slug = slug.Substring("tacsim:".Length);
                        latest = new ParsedPrivateAskNotice
                        {
                            Seller = m.Groups[1].Value.Trim(),
                            Quantity = qty,
                            GoodSlug = slug,
                            PriceText = m.Groups[4].Value.Trim(),
                            OrderId = m.Groups[5].Value.Trim()
                        };
                    }
                }
            }
            return latest;
        }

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
                            bestPort = !string.IsNullOrEmpty(trade.ActiveVenue) ? trade.ActiveVenue : "Local Port";
                            isLive = true;
                        }
                    }
                }
            }
            if (bestMinor > 0L) return (bestMinor, bestPort, isLive);
            switch (slug)
            {
                case "metal_ore": return (7000L, "Ceres Freeport", false);
                case "metals": return (31000L, "Stickney Yards", false);
                case "structural_alloys": return (46000L, "Stickney Yards", false);
                case "ice_ore": return (3500L, "Ceres Freeport", false);
                case "volatiles": return (12000L, "Ceres Freeport", false);
                case "carbon_ore": return (6000L, "Stickney Yards", false);
                case "carbon_feedstock": return (11000L, "Stickney Yards", false);
                default: return (0L, "Corridor Ref", false);
            }
        }

        public static List<OreRefiningChainSummary> EvaluateOreRefiningChains(TacSimTradeAndShipState trade)
        {
            var defs = new (string oreSlug, string oreLabel, int batchT, string primaryId, (string stageLbl, string recId, string slug, double yieldT)[] steps)[]
            {
                (
                    "metal_ore", "Metal Ore", 10, "metals",
                    new[]
                    {
                        ("Milled Metals", "metals", "metals", 4.0),
                        ("Smelted Alloys", "structural_alloys", "structural_alloys", 3.2)
                    }
                ),
                (
                    "ice_ore", "Ice Ore", 20, "volatiles",
                    new[]
                    {
                        ("Milled Volatiles", "volatiles", "volatiles", 8.0)
                    }
                ),
                (
                    "carbon_ore", "Carbon Ore", 5, "carbon_feedstock",
                    new[]
                    {
                        ("Pressed Carbon", "carbon_feedstock", "carbon_feedstock", 4.0)
                    }
                )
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

        private static readonly Regex RxSalvageNoClaims = new Regex(
            @"^You\s+stand\s+in\s+no\s+salvage\s+claim\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSalvageClaimRow = new Regex(
            @"^#(\d+)\s+the\s+(.+?)\s+[—-]\s+recovered\s+at\s+(.+?),\s+in\s+the\s+(.+?)'s\s+bay;\s*(.+?);\s*([^;]+)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSalvageFiledStage = new Regex(
            @"^filed\s+as\s+contract\s+#(\d+),\s*(.+?),\s*(\d+)\s+contest\(s\)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSalvageForSaleHead = new Regex(
            @"^Hulls\s+for\s+sale\s+by\s+the\s+recovery\s+houses:?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSalvageNoneForSale = new Regex(
            @"^No\s+recovery\s+house\s+has\s+a\s+hull\s+for\s+sale\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSalvageForSaleRow = new Regex(
            @"^#(\d+)\s+(.+?),\s+restored\s+by\s+(.+?)\s+at\s+(.+?):\s*(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSalvageBuyPreview = new Regex(
            @"^(.+?)\s+sells\s+the\s+(.+?),\s+berthed\s+in\s+its\s+workshop\s+at\s+(.+?),\s+for\s+(.+?)\.\s+Her\s+title\s+passes",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSalvageBuyFiled = new Regex(
            @"^The\s+Registry\s+writes\s+the\s+sale\s+of\s+the\s+(.+?):\s*(.+?)\s+is\s+held\s+against\s+it",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSalvageInspected = new Regex(
            @"^You\s+read\s+the\s+(.+?)'s\s+black\s+box:\s*(.+?)\.\s+What\s+you\s+read\s+is\s+your\s+evidence",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSalvageNotice = new Regex(
            @"^(?:You\s+(?:would\s+(?:file|contest|hand|authorize|ask|refuse)|file\s+(?:a\s+salvage|your\s+contest)|hand\s+your\s+evidence|authorize)|The\s+registry\s+(?:has\s+sent|records\s+your\s+refusal|awards|vacates)|Post\s+a\s+retrieval\s+of|Retrieval\s+job\s+\S+\s+posted)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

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

        public static string FormatSalvageClaimCommand(string hullRef, bool confirm)
        {
            string r = NormalizeSalvageHullRef(hullRef);
            if (string.IsNullOrEmpty(r)) return string.Empty;
            return confirm ? $"+salvage/claim {r} go" : $"+salvage/claim {r}";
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

        public static string FormatSalvageBuyCommand(string hullRef, bool confirm)
        {
            string r = NormalizeSalvageHullRef(hullRef);
            if (string.IsNullOrEmpty(r)) return string.Empty;
            return confirm ? $"+salvage/buy {r} go" : $"+salvage/buy {r}";
        }

        public static ParsedSalvageDesk ParseSalvageDeskLines(IReadOnlyList<string> rawLines)
        {
            var desk = new ParsedSalvageDesk();
            if (rawLines == null || rawLines.Count == 0) return desk;
            var claimIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var hullIdx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < rawLines.Count; i++)
            {
                string rawBlock = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(rawBlock)) continue;
                string[] sublines = rawBlock.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int s = 0; s < sublines.Length; s++)
                {
                    string line = sublines[s].Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    if (RxSalvageNoClaims.IsMatch(line))
                    {
                        desk.HasData = true;
                        desk.NoClaims = true;
                        desk.Claims.Clear();
                        claimIdx.Clear();
                        continue;
                    }

                    if (RxSalvageForSaleHead.IsMatch(line))
                    {
                        desk.HasData = true;
                        desk.NoForSale = false;
                        desk.ForSaleHulls.Clear();
                        hullIdx.Clear();
                        continue;
                    }

                    if (RxSalvageNoneForSale.IsMatch(line))
                    {
                        desk.HasData = true;
                        desk.NoForSale = true;
                        desk.ForSaleHulls.Clear();
                        hullIdx.Clear();
                        continue;
                    }

                    var cm = RxSalvageClaimRow.Match(line);
                    if (cm.Success)
                    {
                        desk.HasData = true;
                        desk.NoClaims = false;
                        string hid = cm.Groups[1].Value.Trim();
                        string rawStage = cm.Groups[5].Value.Trim();
                        var fm = RxSalvageFiledStage.Match(rawStage);
                        int contests = 0;
                        if (fm.Success) int.TryParse(fm.Groups[3].Value, out contests);
                        var roles = new List<string>();
                        string[] rParts = cm.Groups[6].Value.Split(',');
                        bool isCust = false, ansTitle = false, isLand = false, holdsEv = false;
                        for (int r = 0; r < rParts.Length; r++)
                        {
                            string tok = rParts[r].Trim();
                            if (string.IsNullOrEmpty(tok)) continue;
                            roles.Add(tok);
                            string low = tok.ToLowerInvariant();
                            if (low == "custodian") isCust = true;
                            if (low.Contains("answers for the title")) ansTitle = true;
                            if (low == "landholder") isLand = true;
                            if (low.Contains("evidence")) holdsEv = true;
                        }
                        var row = new ParsedSalvageClaimRow
                        {
                            HullId = hid,
                            HullRef = $"#{hid}",
                            HullName = cm.Groups[2].Value.Trim(),
                            Site = cm.Groups[3].Value.Trim(),
                            Carrier = cm.Groups[4].Value.Trim(),
                            IsFiled = fm.Success,
                            ContractId = fm.Success ? fm.Groups[1].Value.Trim() : string.Empty,
                            WindowText = fm.Success ? fm.Groups[2].Value.Trim() : rawStage,
                            ContestCount = contests,
                            RolesText = string.Join(", ", roles),
                            IsCustodian = isCust,
                            AnswersForTitle = ansTitle,
                            IsLandholder = isLand,
                            HoldsEvidence = holdsEv
                        };
                        if (claimIdx.TryGetValue(hid, out int cIdx)) desk.Claims[cIdx] = row;
                        else { claimIdx[hid] = desk.Claims.Count; desk.Claims.Add(row); }
                        continue;
                    }

                    var fsm = RxSalvageForSaleRow.Match(line);
                    if (fsm.Success)
                    {
                        desk.HasData = true;
                        desk.NoForSale = false;
                        string hid = fsm.Groups[1].Value.Trim();
                        var listing = new ParsedRestoredHullListing
                        {
                            HullId = hid,
                            HullRef = $"#{hid}",
                            HullName = fsm.Groups[2].Value.Trim(),
                            House = fsm.Groups[3].Value.Trim(),
                            Port = fsm.Groups[4].Value.Trim(),
                            PriceText = fsm.Groups[5].Value.Trim(),
                            PreviewCommand = $"+salvage/buy #{hid}",
                            BuyCommand = $"+salvage/buy #{hid} go"
                        };
                        if (hullIdx.TryGetValue(hid, out int hIdx)) desk.ForSaleHulls[hIdx] = listing;
                        else { hullIdx[hid] = desk.ForSaleHulls.Count; desk.ForSaleHulls.Add(listing); }
                        continue;
                    }

                    var bpm = RxSalvageBuyPreview.Match(line);
                    if (bpm.Success)
                    {
                        desk.HasData = true;
                        desk.BuyPreviewSummary = $"{bpm.Groups[1].Value.Trim()} sells {bpm.Groups[2].Value.Trim()} ({bpm.Groups[3].Value.Trim()}) for {bpm.Groups[4].Value.Trim()}";
                        desk.LatestNotice = line;
                        continue;
                    }

                    if (RxSalvageBuyFiled.IsMatch(line))
                    {
                        desk.HasData = true;
                        desk.BuyPreviewSummary = string.Empty;
                        desk.LatestNotice = line;
                        continue;
                    }

                    var im = RxSalvageInspected.Match(line);
                    if (im.Success)
                    {
                        desk.HasData = true;
                        desk.BlackBoxHullName = im.Groups[1].Value.Trim();
                        desk.BlackBoxLines = im.Groups[2].Value.Trim();
                        desk.LatestNotice = line;
                        continue;
                    }

                    if (RxSalvageNotice.IsMatch(line))
                    {
                        desk.HasData = true;
                        desk.LatestNotice = line;
                    }
                }
            }

            return desk;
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
                string tok = Regex.Replace((targets[i] ?? string.Empty).Trim().ToUpperInvariant(), @"[^A-Z0-9-]", string.Empty);
                if (!string.IsNullOrEmpty(tok) && seen.Add(tok)) clean.Add(tok);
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
            var parts = new List<string>(4) { $"+tv/{n} launch" };
            string m = Regex.Replace((mindRef ?? string.Empty).Trim(), @"\s+", string.Empty);
            if (!string.IsNullOrEmpty(m)) parts.Add($"mind={m}");
            string o = Regex.Replace((orgName ?? string.Empty).Trim(), @"\s+", string.Empty);
            if (!string.IsNullOrEmpty(o)) parts.Add($"org={o}");
            if (confirm) parts.Add("go");
            return string.Join(" ", parts);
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
            @"^(?:No accounts\.|No approval requests await you\.|No holds\.|No obligations\.|No contracts\.|Account #\d+|Approval #\d+|Request #\d+|Hold #\d+|Obligation #\d+|Contract #\d+|Paid\b|Transferred\b|Released\b|Captured\b|\(store \[ECONOMY FROZEN\]\)|\.\.\.\s+and\s+\d+\s+more\.)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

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

        public static string FormatContractActionCommand(string contractId, string action, int conditionIndex = 0)
        {
            string id = NormalizePositiveNumericId(contractId);
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(id)) return string.Empty;
            if (act == "agree_settle") return $"@contract/agree #{id}=settle";
            if (act == "agree_refund") return $"@contract/agree #{id}=refund";
            if (act == "attest")
                return conditionIndex > 0 ? $"@contract/attest #{id}={conditionIndex.ToString(CultureInfo.InvariantCulture)}" : string.Empty;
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

            for (int i = 0; i < rawLines.Count; i++)
            {
                string block = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(block)) continue;
                string[] parts = block.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int p = 0; p < parts.Length; p++)
                {
                    string s = parts[p].Trim();
                    if (string.IsNullOrEmpty(s)) continue;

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

        // ── Wave OG: Industrial Facility Management & Custom Work-Order Workbench ──

        private static readonly Regex RxCanonicalIndustrySlug = new Regex(
            @"^[a-z0-9][a-z0-9._-]{0,63}$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxWorkOrderId = new Regex(
            @"^(?:wo#)?([0-9a-f]{16})$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxIndustryBeneficiary = new Regex(
            @"^(?:obj:[1-9]\d*|org:[1-9]\d*|sys:[A-Za-z0-9_.-]+)$",
            RegexOptions.Compiled);

        private static readonly Regex RxFacilityShow = new Regex(
            @"^Facility\s+#(\d+):\s+(\d+)\s+slots\s+\((\d+)\s+available\),\s+owner\s+([^,]+),\s+capabilities\s+\[([^\]]*)\]$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFacilityList = new Regex(
            @"^Facility\s+#(\d+):\s+(\d+)\s+slots\s+\((\d+)\s+available\)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFacilityTerms = new Regex(
            @"^Facility\s+#(\d+):\s+customers\s+(public|owner)(?:,\s+margin\s+(\d+)\s+per\s+mille)?;\s+policy\s+revision\s+(\d+)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFacilityMore = new Regex(
            @"^\(more:\s+@facility/list\s+=(\d+)\)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxWoShow = new Regex(
            @"^(wo#[0-9a-f]{16}):\s+(.+?)\s+at\s+facility\s+#(\d+),\s+quantity\s+(\d+)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxWoQuote = new Regex(
            @"^(wo#[0-9a-f]{16}):\s+((?:fee|price)\s+.+?\s+work\s+units)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxWoList = new Regex(
            @"^(wo#[0-9a-f]{16}):\s+([A-Za-z][^\r\n]*)$",
            RegexOptions.Compiled);

        private static readonly Regex RxWoMore = new Regex(
            @"^\(more:\s+@wo/list\s+=([^)\s]+)\)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxFacilityWoNotice = new Regex(
            @"^(?:\(no facilities\)|\(no work orders\)|No such facility\.|No such work order\.|Facility #\d+\s+re-assigned)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string NormalizeWorkOrderId(string raw)
        {
            var m = RxWorkOrderId.Match((raw ?? string.Empty).Trim());
            return m.Success ? $"wo#{m.Groups[1].Value.ToLowerInvariant()}" : string.Empty;
        }

        public static string FormatFacilityListCommand(string afterId = null)
        {
            string af = NormalizePositiveNumericId(afterId);
            return string.IsNullOrEmpty(af) ? "@facility/list" : $"@facility/list ={af}";
        }

        public static string FormatFacilityShowCommand(string facilityId)
        {
            string id = NormalizePositiveNumericId(facilityId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@facility/show {id}";
        }

        public static string FormatFacilityTermsCommand(string facilityId, string customers, int? marginPermille = null)
        {
            string id = NormalizePositiveNumericId(facilityId);
            string cust = (customers ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(id) || (cust != "public" && cust != "owner"))
                return string.Empty;
            if (marginPermille.HasValue && marginPermille.Value >= 0)
            {
                int clamped = Math.Max(0, Math.Min(10000, marginPermille.Value));
                return $"@facility/terms {id}={cust} margin={clamped.ToString(CultureInfo.InvariantCulture)}";
            }
            return $"@facility/terms {id}={cust}";
        }

        public static string FormatWorkOrderListCommand(string afterCursor = null)
        {
            string cur = (afterCursor ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(cur)) return "@wo/list";
            string wo = NormalizeWorkOrderId(cur);
            return !string.IsNullOrEmpty(wo) ? $"@wo/list ={wo}" : $"@wo/list ={Regex.Replace(cur, @"\s+", string.Empty)}";
        }

        public static string FormatWorkOrderShowCommand(string orderId)
        {
            string id = NormalizeWorkOrderId(orderId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@wo/show {id}";
        }

        public static string FormatWorkOrderQuoteCommand(string orderId)
        {
            string id = NormalizeWorkOrderId(orderId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@wo/quote {id}";
        }

        public static string FormatWorkOrderDraftCommand(
            string pack,
            string recipe,
            int version,
            string facilityId,
            int quantity,
            string accountId,
            string sourceVaultId,
            string destVaultId,
            string beneficiary = null)
        {
            string p = (pack ?? string.Empty).Trim();
            string r = (recipe ?? string.Empty).Trim();
            string fac = NormalizePositiveNumericId(facilityId);
            string acct = NormalizePositiveNumericId(accountId);
            string dest = NormalizePositiveNumericId(destVaultId);
            if (!RxCanonicalIndustrySlug.IsMatch(p) ||
                !RxCanonicalIndustrySlug.IsMatch(r) ||
                string.IsNullOrEmpty(fac) ||
                string.IsNullOrEmpty(acct) ||
                string.IsNullOrEmpty(dest) ||
                quantity <= 0)
            {
                return string.Empty;
            }
            int ver = version > 0 ? version : 1;
            string srcRaw = (sourceVaultId ?? string.Empty).Trim().TrimStart('#');
            string src = ulong.TryParse(srcRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ? srcRaw : "0";
            string cmd = $"@wo/draft {p}/{r}/{ver.ToString(CultureInfo.InvariantCulture)}={fac} {quantity.ToString(CultureInfo.InvariantCulture)} {acct} {src} {dest}";
            string ben = (beneficiary ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(ben) && RxIndustryBeneficiary.IsMatch(ben))
                cmd += $" {ben}";
            return cmd;
        }

        public static string FormatWorkOrderSubmitCommand(string orderId)
        {
            string id = NormalizeWorkOrderId(orderId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@wo/submit {id}";
        }

        public static string FormatWorkOrderDeliverCommand(string orderId)
        {
            string id = NormalizeWorkOrderId(orderId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@wo/deliver {id}";
        }

        public static string FormatWorkOrderCancelCommand(string orderId)
        {
            string id = NormalizeWorkOrderId(orderId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@wo/cancel {id}";
        }

        public static string FormatWorkOrderRestampCommand(string orderId, string policy)
        {
            string id = NormalizeWorkOrderId(orderId);
            string pol = Regex.Replace(policy ?? string.Empty, @"[\r\n]+", " ").Trim();
            if (pol.Length > 64) pol = pol.Substring(0, 64);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(pol)) return string.Empty;
            return $"@wo/restamp {id}={pol}";
        }

        public static string FormatWorkOrderReclaimCommand(string facilityId)
        {
            string id = NormalizePositiveNumericId(facilityId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@wo/reclaim {id}";
        }

        public static bool IsFacilityWorkOrderLine(string rawLine)
        {
            string s = TacSimEconomyPanels.StripRichTags(rawLine).Trim();
            if (string.IsNullOrEmpty(s)) return false;
            return RxFacilityShow.IsMatch(s) ||
                   RxFacilityList.IsMatch(s) ||
                   RxFacilityTerms.IsMatch(s) ||
                   RxFacilityMore.IsMatch(s) ||
                   RxWoShow.IsMatch(s) ||
                   RxWoQuote.IsMatch(s) ||
                   RxWoList.IsMatch(s) ||
                   RxWoMore.IsMatch(s) ||
                   RxFacilityWoNotice.IsMatch(s);
        }

        private static ParsedWorkOrderRow BuildWorkOrderRow(string id, string state, ParsedWorkOrderRow prev)
        {
            string clean = (state ?? string.Empty).Trim();
            string low = clean.ToLowerInvariant();
            return new ParsedWorkOrderRow
            {
                Id = id,
                State = clean,
                FacilityId = prev != null ? prev.FacilityId : string.Empty,
                Quantity = prev != null ? prev.Quantity : (int?)null,
                QuoteSummary = prev != null ? prev.QuoteSummary : string.Empty,
                IsDraft = low == "draft",
                IsInterrupted = low.StartsWith("interrupted", StringComparison.Ordinal),
                IsReadyOrCompleted = low.StartsWith("completed", StringComparison.Ordinal) || low.StartsWith("ready", StringComparison.Ordinal) || low.StartsWith("running", StringComparison.Ordinal),
                IsTerminal = low.StartsWith("delivered", StringComparison.Ordinal) || low.StartsWith("cancelled", StringComparison.Ordinal) || low.StartsWith("canceled", StringComparison.Ordinal) || low.StartsWith("expired", StringComparison.Ordinal),
                ShowCommand = $"@wo/show {id}",
                QuoteCommand = $"@wo/quote {id}",
                SubmitCommand = $"@wo/submit {id}",
                DeliverCommand = $"@wo/deliver {id}",
                CancelCommand = $"@wo/cancel {id}"
            };
        }

        public static ParsedFacilityWorkOrderDesk ParseFacilityWorkOrderLines(IReadOnlyList<string> rawLines)
        {
            var desk = new ParsedFacilityWorkOrderDesk();
            if (rawLines == null || rawLines.Count == 0) return desk;

            var facMap = new Dictionary<string, ParsedIndustryFacilityRow>(StringComparer.Ordinal);
            var facOrder = new List<string>();
            var woMap = new Dictionary<string, ParsedWorkOrderRow>(StringComparer.Ordinal);
            var woOrder = new List<string>();

            for (int i = 0; i < rawLines.Count; i++)
            {
                string block = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(block)) continue;
                string[] parts = block.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int p = 0; p < parts.Length; p++)
                {
                    string s = parts[p].Trim();
                    if (string.IsNullOrEmpty(s)) continue;

                    if (string.Equals(s, "(no facilities)", StringComparison.OrdinalIgnoreCase))
                    {
                        facMap.Clear();
                        facOrder.Clear();
                        desk.FacilitiesNextAfter = string.Empty;
                        desk.LatestNotice = s;
                        continue;
                    }
                    if (string.Equals(s, "(no work orders)", StringComparison.OrdinalIgnoreCase))
                    {
                        woMap.Clear();
                        woOrder.Clear();
                        desk.WorkOrdersNextAfter = string.Empty;
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mFacMore = RxFacilityMore.Match(s);
                    if (mFacMore.Success)
                    {
                        desk.FacilitiesNextAfter = mFacMore.Groups[1].Value;
                        continue;
                    }

                    var mWoMore = RxWoMore.Match(s);
                    if (mWoMore.Success)
                    {
                        desk.WorkOrdersNextAfter = mWoMore.Groups[1].Value;
                        continue;
                    }

                    var mFacShow = RxFacilityShow.Match(s);
                    if (mFacShow.Success)
                    {
                        string id = mFacShow.Groups[1].Value;
                        facMap.TryGetValue(id, out var prev);
                        if (prev == null) facOrder.Add(id);
                        int.TryParse(mFacShow.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxSlots);
                        int.TryParse(mFacShow.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int availSlots);
                        var row = new ParsedIndustryFacilityRow
                        {
                            Id = id,
                            MaxSlots = maxSlots,
                            AvailableSlots = availSlots,
                            Owner = mFacShow.Groups[4].Value.Trim(),
                            CustomersText = prev != null ? prev.CustomersText : string.Empty,
                            MarginPermille = prev != null ? prev.MarginPermille : (int?)null,
                            ShowCommand = $"@facility/show {id}",
                            ReclaimCommand = $"@wo/reclaim {id}"
                        };
                        string[] capParts = mFacShow.Groups[5].Value.Split(',');
                        for (int c = 0; c < capParts.Length; c++)
                        {
                            string cp = capParts[c].Trim();
                            if (!string.IsNullOrEmpty(cp)) row.Capabilities.Add(cp);
                        }
                        facMap[id] = row;
                        continue;
                    }

                    var mFacList = RxFacilityList.Match(s);
                    if (mFacList.Success)
                    {
                        string id = mFacList.Groups[1].Value;
                        facMap.TryGetValue(id, out var prev);
                        if (prev == null) facOrder.Add(id);
                        int.TryParse(mFacList.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxSlots);
                        int.TryParse(mFacList.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int availSlots);
                        var row = new ParsedIndustryFacilityRow
                        {
                            Id = id,
                            MaxSlots = maxSlots,
                            AvailableSlots = availSlots,
                            Owner = prev != null ? prev.Owner : string.Empty,
                            CustomersText = prev != null ? prev.CustomersText : string.Empty,
                            MarginPermille = prev != null ? prev.MarginPermille : (int?)null,
                            ShowCommand = $"@facility/show {id}",
                            ReclaimCommand = $"@wo/reclaim {id}"
                        };
                        if (prev != null) row.Capabilities.AddRange(prev.Capabilities);
                        facMap[id] = row;
                        continue;
                    }

                    var mFacTerms = RxFacilityTerms.Match(s);
                    if (mFacTerms.Success)
                    {
                        string id = mFacTerms.Groups[1].Value;
                        facMap.TryGetValue(id, out var prev);
                        if (prev == null) facOrder.Add(id);
                        int? margin = prev != null ? prev.MarginPermille : (int?)null;
                        if (mFacTerms.Groups[3].Success && int.TryParse(mFacTerms.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mp))
                            margin = mp;
                        var row = new ParsedIndustryFacilityRow
                        {
                            Id = id,
                            MaxSlots = prev != null ? prev.MaxSlots : 0,
                            AvailableSlots = prev != null ? prev.AvailableSlots : 0,
                            Owner = prev != null ? prev.Owner : string.Empty,
                            CustomersText = mFacTerms.Groups[2].Value.ToLowerInvariant(),
                            MarginPermille = margin,
                            ShowCommand = $"@facility/show {id}",
                            ReclaimCommand = $"@wo/reclaim {id}"
                        };
                        if (prev != null) row.Capabilities.AddRange(prev.Capabilities);
                        facMap[id] = row;
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mWoShow = RxWoShow.Match(s);
                    if (mWoShow.Success)
                    {
                        string id = mWoShow.Groups[1].Value.ToLowerInvariant();
                        woMap.TryGetValue(id, out var prev);
                        if (prev == null) woOrder.Add(id);
                        var row = BuildWorkOrderRow(id, mWoShow.Groups[2].Value, prev);
                        row.FacilityId = mWoShow.Groups[3].Value;
                        if (int.TryParse(mWoShow.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int q))
                            row.Quantity = q;
                        woMap[id] = row;
                        continue;
                    }

                    var mWoQuote = RxWoQuote.Match(s);
                    if (mWoQuote.Success)
                    {
                        string id = mWoQuote.Groups[1].Value.ToLowerInvariant();
                        woMap.TryGetValue(id, out var prev);
                        if (prev == null) woOrder.Add(id);
                        var row = BuildWorkOrderRow(id, prev != null ? prev.State : "Draft", prev);
                        row.QuoteSummary = mWoQuote.Groups[2].Value.Trim();
                        woMap[id] = row;
                        continue;
                    }

                    var mWoList = RxWoList.Match(s);
                    if (mWoList.Success)
                    {
                        string id = mWoList.Groups[1].Value.ToLowerInvariant();
                        woMap.TryGetValue(id, out var prev);
                        if (prev == null) woOrder.Add(id);
                        woMap[id] = BuildWorkOrderRow(id, mWoList.Groups[2].Value, prev);
                        continue;
                    }

                    if (RxFacilityWoNotice.IsMatch(s))
                        desk.LatestNotice = s;
                }
            }

            for (int i = 0; i < facOrder.Count; i++) desk.Facilities.Add(facMap[facOrder[i]]);
            for (int i = 0; i < woOrder.Count; i++) desk.WorkOrders.Add(woMap[woOrder[i]]);
            desk.HasData = desk.Facilities.Count > 0 ||
                           desk.WorkOrders.Count > 0 ||
                           !string.IsNullOrEmpty(desk.LatestNotice);
            return desk;
        }

        // ── Wave OH: Ore Deposits, Surveys, Claim Trading & Collateral Pledging, Extraction & License Desk ──

        private static readonly Regex RxOreDepositId = new Regex(
            @"^(?:deposit#)?([0-9a-f]{16})$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxIndustryClaimId = new Regex(
            @"^(?:claim#)?([0-9a-f]{16})$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxDepositRow = new Regex(
            @"^(deposit#[0-9a-f]{16})\s+-\s+(.+?)\s+at\s+#(\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxDepositSurveyBand = new Regex(
            @"^grade\s+band\s+([^|]+?)\s*\|\s*reserve\s+band\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxDepositSurveyInline = new Regex(
            @"^(deposit#[0-9a-f]{16}):\s+grade\s+band\s+([^|]+?)\s*\|\s*reserve\s+band\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxDepositMore = new Regex(
            @"^\(more:\s+@deposit/list\s+[^=]*=([^)\s]+)\)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxClaimShowRow = new Regex(
            @"^(claim#[0-9a-f]{16})\s+-\s+(.+?)\s*\|\s*issuer\s+([^|]+?)\s*\|\s*holder\s+([^|]+?)\s*\|\s*priority\s+(\d+)\s*\|\s*([a-z]+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxClaimPledged = new Regex(
            @"^(claim#[0-9a-f]{16})\s+is\s+pledged\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxLicenseStatus = new Regex(
            @"^(?:Extraction\s+license\s+in\s+.+|No\s+extraction\s+license\s+stands\s+for\s+that\s+principal\.|This\s+server\s+issues\s+no\s+extraction\s+licenses\.)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxExtractionNotice = new Regex(
            @"^(?:\(nothing here\)|\(you had already surveyed this body\)|No such ore body\.|No such claim\.|That claim is pledged as collateral)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string NormalizeOreDepositId(string raw)
        {
            var m = RxOreDepositId.Match((raw ?? string.Empty).Trim());
            return m.Success ? $"deposit#{m.Groups[1].Value.ToLowerInvariant()}" : string.Empty;
        }

        public static string NormalizeIndustryClaimId(string raw)
        {
            var m = RxIndustryClaimId.Match((raw ?? string.Empty).Trim());
            return m.Success ? $"claim#{m.Groups[1].Value.ToLowerInvariant()}" : string.Empty;
        }

        public static string FormatDepositListCommand(string placeId = null, string afterDepositId = null)
        {
            string place = NormalizePositiveNumericId(placeId);
            string after = NormalizeOreDepositId(afterDepositId);
            if (!string.IsNullOrEmpty(place) && !string.IsNullOrEmpty(after))
                return $"@deposit/list #{place}={after}";
            if (!string.IsNullOrEmpty(place))
                return $"@deposit/list #{place}";
            if (!string.IsNullOrEmpty(after))
                return $"@deposit/list ={after}";
            return "@deposit/list";
        }

        public static string FormatDepositShowCommand(string depositId)
        {
            string id = NormalizeOreDepositId(depositId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@deposit/show {id}";
        }

        public static string FormatDepositSurveyCommand(string depositId)
        {
            string id = NormalizeOreDepositId(depositId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@survey {id}";
        }

        public static string FormatLicenseShowCommand(string principal = null)
        {
            string p = (principal ?? string.Empty).Trim();
            return !string.IsNullOrEmpty(p) && RxIndustryBeneficiary.IsMatch(p) ? $"@license/show {p}" : "@license/show";
        }

        public static string FormatExtractStartCommand(string depositId, string endpointVaultId)
        {
            string id = NormalizeOreDepositId(depositId);
            string ep = NormalizePositiveNumericId(endpointVaultId);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(ep)) return string.Empty;
            return $"@extract/start {id}={ep}";
        }

        public static string FormatExtractCycleCommand(string depositId)
        {
            string id = NormalizeOreDepositId(depositId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@extract/cycle {id}";
        }

        public static string FormatExtractStopCommand(string depositId)
        {
            string id = NormalizeOreDepositId(depositId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@extract/stop {id}";
        }

        public static string FormatIndustryClaimShowCommand(string claimId)
        {
            string id = NormalizeIndustryClaimId(claimId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@claim/show {id}";
        }

        public static string FormatIndustryClaimFileCommand(
            string subjectRaw,
            string issuer,
            string holder,
            string exclusivity,
            int priority,
            long termSecs,
            string transferability)
        {
            string dep = NormalizeOreDepositId(subjectRaw);
            string pl = NormalizePositiveNumericId(subjectRaw);
            string subject = !string.IsNullOrEmpty(dep) ? dep : (!string.IsNullOrEmpty(pl) ? $"#{pl}" : string.Empty);
            string iss = (issuer ?? string.Empty).Trim();
            string hol = (holder ?? string.Empty).Trim();
            string excl = (exclusivity ?? string.Empty).Trim().ToLowerInvariant();
            string trans = (transferability ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(subject) ||
                !RxIndustryBeneficiary.IsMatch(iss) ||
                !RxIndustryBeneficiary.IsMatch(hol) ||
                (excl != "exclusive" && excl != "shared") ||
                (trans != "transferable" && trans != "bound") ||
                priority < 0 ||
                termSecs <= 0L)
            {
                return string.Empty;
            }
            return $"@claim/file {subject}={iss}/{hol}/{excl}/{priority.ToString(CultureInfo.InvariantCulture)}/{termSecs.ToString(CultureInfo.InvariantCulture)}/{trans}";
        }

        public static string FormatIndustryClaimTransferCommand(string claimId, string toPrincipal)
        {
            string id = NormalizeIndustryClaimId(claimId);
            string to = (toPrincipal ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(id) || !RxIndustryBeneficiary.IsMatch(to)) return string.Empty;
            return $"@claim/transfer {id}={to}";
        }

        public static string FormatIndustryClaimPledgeCommand(string claimId, string contractId)
        {
            string id = NormalizeIndustryClaimId(claimId);
            string con = NormalizePositiveNumericId(contractId);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(con)) return string.Empty;
            return $"@claim/pledge {id}={con}";
        }

        public static string FormatIndustryClaimEnforceCommand(string claimId, string action, string contractId = null)
        {
            string id = NormalizeIndustryClaimId(claimId);
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(id) || (act != "contest" && act != "release" && act != "suspend" && act != "seize"))
                return string.Empty;
            string con = NormalizePositiveNumericId(contractId);
            return string.IsNullOrEmpty(con) ? $"@claim/{act} {id}" : $"@claim/{act} {id}={con}";
        }

        public static bool IsExtractionDeskLine(string rawLine)
        {
            string s = TacSimEconomyPanels.StripRichTags(rawLine).Trim();
            if (string.IsNullOrEmpty(s)) return false;
            return RxDepositRow.IsMatch(s) ||
                   RxDepositSurveyBand.IsMatch(s) ||
                   RxDepositSurveyInline.IsMatch(s) ||
                   RxDepositMore.IsMatch(s) ||
                   RxClaimShowRow.IsMatch(s) ||
                   RxClaimPledged.IsMatch(s) ||
                   RxLicenseStatus.IsMatch(s) ||
                   RxExtractionNotice.IsMatch(s);
        }

        public static ParsedExtractionDesk ParseExtractionDeskLines(IReadOnlyList<string> rawLines)
        {
            var desk = new ParsedExtractionDesk();
            if (rawLines == null || rawLines.Count == 0) return desk;

            var depMap = new Dictionary<string, ParsedOreDepositRow>(StringComparer.Ordinal);
            var depOrder = new List<string>();
            var claimMap = new Dictionary<string, ParsedIndustryClaimRow>(StringComparer.Ordinal);
            var claimOrder = new List<string>();
            string activeDepositId = string.Empty;

            for (int i = 0; i < rawLines.Count; i++)
            {
                string block = TacSimEconomyPanels.StripRichTags(rawLines[i]);
                if (string.IsNullOrWhiteSpace(block)) continue;
                string[] parts = block.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int p = 0; p < parts.Length; p++)
                {
                    string s = parts[p].Trim();
                    if (string.IsNullOrEmpty(s)) continue;

                    if (string.Equals(s, "(nothing here)", StringComparison.OrdinalIgnoreCase))
                    {
                        depMap.Clear();
                        depOrder.Clear();
                        activeDepositId = string.Empty;
                        desk.DepositsNextAfter = string.Empty;
                        desk.LatestNotice = s;
                        continue;
                    }

                    if (RxLicenseStatus.IsMatch(s))
                    {
                        desk.LicenseStatus = s;
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mMore = RxDepositMore.Match(s);
                    if (mMore.Success)
                    {
                        desk.DepositsNextAfter = mMore.Groups[1].Value;
                        continue;
                    }

                    var mDep = RxDepositRow.Match(s);
                    if (mDep.Success)
                    {
                        string id = mDep.Groups[1].Value.ToLowerInvariant();
                        depMap.TryGetValue(id, out var prev);
                        if (prev == null) depOrder.Add(id);
                        depMap[id] = new ParsedOreDepositRow
                        {
                            Id = id,
                            Commodity = mDep.Groups[2].Value.Trim(),
                            PlaceId = mDep.Groups[3].Value,
                            GradeBand = prev != null ? prev.GradeBand : string.Empty,
                            ReserveBand = prev != null ? prev.ReserveBand : string.Empty,
                            ShowCommand = $"@deposit/show {id}",
                            SurveyCommand = $"@survey {id}",
                            CycleCommand = $"@extract/cycle {id}",
                            StopCommand = $"@extract/stop {id}"
                        };
                        activeDepositId = id;
                        continue;
                    }

                    var mInline = RxDepositSurveyInline.Match(s);
                    if (mInline.Success)
                    {
                        string id = mInline.Groups[1].Value.ToLowerInvariant();
                        depMap.TryGetValue(id, out var prev);
                        if (prev == null) depOrder.Add(id);
                        depMap[id] = new ParsedOreDepositRow
                        {
                            Id = id,
                            Commodity = prev != null && !string.IsNullOrEmpty(prev.Commodity) ? prev.Commodity : "ore body",
                            PlaceId = prev != null ? prev.PlaceId : string.Empty,
                            GradeBand = mInline.Groups[2].Value.Trim(),
                            ReserveBand = mInline.Groups[3].Value.Trim(),
                            ShowCommand = $"@deposit/show {id}",
                            SurveyCommand = $"@survey {id}",
                            CycleCommand = $"@extract/cycle {id}",
                            StopCommand = $"@extract/stop {id}"
                        };
                        activeDepositId = id;
                        continue;
                    }

                    var mBand = RxDepositSurveyBand.Match(s);
                    if (mBand.Success && !string.IsNullOrEmpty(activeDepositId) && depMap.TryGetValue(activeDepositId, out var target))
                    {
                        target.GradeBand = mBand.Groups[1].Value.Trim();
                        target.ReserveBand = mBand.Groups[2].Value.Trim();
                        continue;
                    }

                    var mClaim = RxClaimShowRow.Match(s);
                    if (mClaim.Success)
                    {
                        string id = mClaim.Groups[1].Value.ToLowerInvariant();
                        claimMap.TryGetValue(id, out var prev);
                        if (prev == null) claimOrder.Add(id);
                        int.TryParse(mClaim.Groups[5].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int prio);
                        claimMap[id] = new ParsedIndustryClaimRow
                        {
                            Id = id,
                            Subject = mClaim.Groups[2].Value.Trim(),
                            Issuer = mClaim.Groups[3].Value.Trim(),
                            Holder = mClaim.Groups[4].Value.Trim(),
                            Priority = prio,
                            ContestState = mClaim.Groups[6].Value.Trim().ToLowerInvariant(),
                            IsPledged = prev != null && prev.IsPledged,
                            ShowCommand = $"@claim/show {id}"
                        };
                        continue;
                    }

                    var mPledge = RxClaimPledged.Match(s);
                    if (mPledge.Success)
                    {
                        string id = mPledge.Groups[1].Value.ToLowerInvariant();
                        if (claimMap.TryGetValue(id, out var prev))
                        {
                            prev.IsPledged = true;
                        }
                        else
                        {
                            claimOrder.Add(id);
                            claimMap[id] = new ParsedIndustryClaimRow
                            {
                                Id = id,
                                Subject = "an ore body",
                                Issuer = "—",
                                Holder = "—",
                                Priority = 0,
                                ContestState = "uncontested",
                                IsPledged = true,
                                ShowCommand = $"@claim/show {id}"
                            };
                        }
                        desk.LatestNotice = s;
                        continue;
                    }

                    if (RxExtractionNotice.IsMatch(s))
                        desk.LatestNotice = s;
                }
            }

            for (int i = 0; i < depOrder.Count; i++) desk.Deposits.Add(depMap[depOrder[i]]);
            for (int i = 0; i < claimOrder.Count; i++) desk.Claims.Add(claimMap[claimOrder[i]]);
            desk.HasData = desk.Deposits.Count > 0 ||
                           desk.Claims.Count > 0 ||
                           !string.IsNullOrEmpty(desk.LicenseStatus) ||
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

        public static string FormatStationFocusCommand(string unitId, string station)
        {
            string id = (unitId ?? string.Empty).Trim().TrimStart('#');
            string st = (station ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(id) || !Regex.IsMatch(id, @"^\d+$") || !RxSafeStationName.IsMatch(st))
                return string.Empty;
            return $"+focus #{id}/{st}";
        }

        public static string FormatStationHandoffCommand(string unitId, string station)
        {
            string id = (unitId ?? string.Empty).Trim().TrimStart('#');
            string st = (station ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(id) || !Regex.IsMatch(id, @"^\d+$") || !RxSafeStationName.IsMatch(st))
                return string.Empty;
            return $"@station/handoff #{id}/{st}";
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

        // ── Wave OK: Corridor Hazard Atlas, Direct Physical Asset Vendor Custody Sale & World Clock / Pack Inspector ──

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

        private static readonly Regex RxCustodyObjectOrVendor = new Regex(
            @"^[A-Za-z0-9#][A-Za-z0-9_ .:#-]{0,47}$",
            RegexOptions.Compiled);

        private static readonly Regex RxCorridorShowHead = new Regex(
            @"^Corridor\s+([A-Za-z0-9_.:@-]+):\s+#(\d+)\s+->\s+#(\d+),\s+(\d+)\s+legs,\s+drive class\s+([^,]+),\s+propellant\s+(\d+)\.\s+Held by\s+(.+?)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCorridorChord = new Regex(
            @"^direct chord at the epoch:\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCorridorShowLeg = new Regex(
            @"^leg\s+(\d+):\s+->\s+#(\d+)\s+\((\d+)s\s+unladen\)(?:;\s+(.+?)\.?)?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCorridorRulesHead = new Regex(
            @"^Corridor\s+([A-Za-z0-9_.:@-]+):\s+(interdicted|no leg is interdicted)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCorridorRulesLeg = new Regex(
            @"^leg\s+(\d+):\s+hazard\s+(\d+),\s+interdiction\s+(\d+)(\s+[—-]\s+crossing this boundary raises an interception)?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCorridorDomainHead = new Regex(
            @"^Corridor\s+([A-Za-z0-9_.:@-]+):\s+(\d+)\s+legs\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCorridorDomainLeg = new Regex(
            @"^leg\s+(\d+):\s+#(\d+)\s+(is a domain host; an interception here can promote|is a domain host, but this leg is not interdicted; nothing promotes here|hosts no domain; an interception here raises nothing)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxVendorCustodyOffer = new Regex(
            @"^Offered\.\s+Contract\s+#(\d+)\s+already holds the vendor's payment\b.*@contract/accept\s+#(\d+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxWorldTimeHead = new Regex(
            @"^World time:\s+generation\s+(\d+),\s+(\d+)\s+IC seconds per real second\s+\(anchored at IC\s+(-?\d+)\)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxWorldTimeFrozen = new Regex(
            @"^status:\s+(frozen at IC\s+.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxWorldTimePolicy = new Regex(
            @"^(journeys|production|fronts|domains):\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxPackListRow = new Regex(
            @"^([A-Za-z0-9_.:-]+@\d+)\s+\[([^\]]+)\]\s+(\d+)\s+entries,\s+digest\s+([0-9a-f]+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxPackShowHead = new Regex(
            @"^([A-Za-z0-9_.:-]+@\d+)\s+\[([^\]]+)\]$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxPackShowEntry = new Regex(
            @"^([A-Za-z0-9_.:-]+)\s+\(([^)]+)\)\s+(.+)$",
            RegexOptions.Compiled);

        private static readonly Regex RxPackShowMore = new Regex(
            @"^\((\d+)\s+more entries;\s+(@tacsim/pack show\s+[^)]+)\)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxCorridorClockNotice = new Regex(
            @"^(?:No such corridor\.|No packs are loaded\.|No such pack\.|This world has no time generation\.|No such asset\.|No such vendor\.|TacSim is not enabled on this server\.|Offered\.\s+Contract\s+#\d+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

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

        public static string FormatVendorCustodySellCommand(string objectRef, string vendorRef)
        {
            string obj = (objectRef ?? string.Empty).Trim();
            string vendor = (vendorRef ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(obj) || string.IsNullOrEmpty(vendor) ||
                obj.IndexOfAny(new[] { '\r', '\n', '=' }) >= 0 ||
                vendor.IndexOfAny(new[] { '\r', '\n', '=' }) >= 0)
                return string.Empty;
            if (!RxCustodyObjectOrVendor.IsMatch(obj) || !RxCustodyObjectOrVendor.IsMatch(vendor))
                return string.Empty;
            string objToken = Regex.IsMatch(obj, @"^\d+$") ? $"#{obj}" : obj;
            return $"+market/sell {objToken}={vendor}";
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

        public static ParsedCorridorAtlasAndClockDesk ParseCorridorAtlasAndClockLines(IEnumerable<string> lines)
        {
            var desk = new ParsedCorridorAtlasAndClockDesk();
            if (lines == null) return desk;

            var legMap = new Dictionary<int, ParsedCorridorLegInfo>();
            var policyMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var packMap = new Dictionary<string, ParsedRulesPackSummary>(StringComparer.Ordinal);
            var packOrder = new List<string>();

            ParsedCorridorLegInfo EnsureLeg(int n)
            {
                if (!legMap.TryGetValue(n, out var leg))
                {
                    leg = new ParsedCorridorLegInfo { LegNumber = n };
                    legMap[n] = leg;
                }
                return leg;
            }

            foreach (string rawLine in lines)
            {
                if (string.IsNullOrWhiteSpace(rawLine)) continue;
                string[] parts = rawLine.Replace("\r", string.Empty).Split('\n');
                for (int p = 0; p < parts.Length; p++)
                {
                    string s = TacSimEconomyPanels.StripRichTags(parts[p]).Trim();
                    if (string.IsNullOrEmpty(s)) continue;

                    var mShowHead = RxCorridorShowHead.Match(s);
                    if (mShowHead.Success)
                    {
                        string nextCid = mShowHead.Groups[1].Value;
                        if (!string.IsNullOrEmpty(desk.CorridorId) &&
                            !string.Equals(desk.CorridorId, nextCid, StringComparison.OrdinalIgnoreCase))
                        {
                            legMap.Clear();
                            desk.DirectChordText = string.Empty;
                            desk.InterdictedVerdict = string.Empty;
                        }
                        desk.CorridorId = nextCid;
                        desk.FromPlaceId = mShowHead.Groups[2].Value;
                        desk.ToPlaceId = mShowHead.Groups[3].Value;
                        int.TryParse(mShowHead.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out desk.LegCount);
                        desk.DriveClass = mShowHead.Groups[5].Value.Trim();
                        int.TryParse(mShowHead.Groups[6].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out desk.Propellant);
                        desk.Controller = mShowHead.Groups[7].Value.Trim();
                        continue;
                    }

                    var mChord = RxCorridorChord.Match(s);
                    if (mChord.Success)
                    {
                        desk.DirectChordText = mChord.Groups[1].Value.Trim();
                        continue;
                    }

                    var mShowLeg = RxCorridorShowLeg.Match(s);
                    if (mShowLeg.Success && int.TryParse(mShowLeg.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int slNum))
                    {
                        var leg = EnsureLeg(slNum);
                        leg.ToPlaceId = mShowLeg.Groups[2].Value;
                        if (int.TryParse(mShowLeg.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int secs))
                            leg.UnladenSeconds = secs;
                        if (mShowLeg.Groups[4].Success) leg.BodySpanText = mShowLeg.Groups[4].Value.Trim();
                        continue;
                    }

                    var mRulesHead = RxCorridorRulesHead.Match(s);
                    if (mRulesHead.Success)
                    {
                        string nextCid = mRulesHead.Groups[1].Value;
                        if (!string.IsNullOrEmpty(desk.CorridorId) &&
                            !string.Equals(desk.CorridorId, nextCid, StringComparison.OrdinalIgnoreCase))
                        {
                            legMap.Clear();
                            desk.DirectChordText = string.Empty;
                        }
                        desk.CorridorId = nextCid;
                        desk.InterdictedVerdict = string.Equals(mRulesHead.Groups[2].Value, "interdicted", StringComparison.OrdinalIgnoreCase)
                            ? "interdicted"
                            : "clear";
                        continue;
                    }

                    var mRulesLeg = RxCorridorRulesLeg.Match(s);
                    if (mRulesLeg.Success && int.TryParse(mRulesLeg.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rlNum))
                    {
                        var leg = EnsureLeg(rlNum);
                        if (int.TryParse(mRulesLeg.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int h))
                            leg.Hazard = h;
                        if (int.TryParse(mRulesLeg.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int inter))
                            leg.Interdiction = inter;
                        leg.RaisesInterception = mRulesLeg.Groups[4].Success && !string.IsNullOrEmpty(mRulesLeg.Groups[4].Value);
                        continue;
                    }

                    var mDomHead = RxCorridorDomainHead.Match(s);
                    if (mDomHead.Success)
                    {
                        string nextCid = mDomHead.Groups[1].Value;
                        if (!string.IsNullOrEmpty(desk.CorridorId) &&
                            !string.Equals(desk.CorridorId, nextCid, StringComparison.OrdinalIgnoreCase))
                        {
                            legMap.Clear();
                            desk.DirectChordText = string.Empty;
                            desk.InterdictedVerdict = string.Empty;
                        }
                        desk.CorridorId = nextCid;
                        int.TryParse(mDomHead.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out desk.LegCount);
                        continue;
                    }

                    var mDomLeg = RxCorridorDomainLeg.Match(s);
                    if (mDomLeg.Success && int.TryParse(mDomLeg.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int dlNum))
                    {
                        var leg = EnsureLeg(dlNum);
                        leg.ToPlaceId = mDomLeg.Groups[2].Value;
                        string note = mDomLeg.Groups[3].Value;
                        leg.DomainNote = note;
                        if (note.IndexOf("can promote", StringComparison.OrdinalIgnoreCase) >= 0) leg.DomainStatus = "promotes";
                        else if (note.IndexOf("not interdicted", StringComparison.OrdinalIgnoreCase) >= 0) leg.DomainStatus = "host_uninterdicted";
                        else leg.DomainStatus = "no_domain";
                        continue;
                    }

                    var mCustody = RxVendorCustodyOffer.Match(s);
                    if (mCustody.Success)
                    {
                        string cid = mCustody.Groups[1].Value;
                        desk.VendorCustodyOffer = new ParsedVendorCustodyOffer
                        {
                            ContractId = cid,
                            AcceptCommand = $"@contract/accept #{cid}",
                            ShowCommand = $"@contract/show #{cid}",
                            SummaryText = s
                        };
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mTime = RxWorldTimeHead.Match(s);
                    if (mTime.Success)
                    {
                        int.TryParse(mTime.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out desk.WorldTimeGeneration);
                        int.TryParse(mTime.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out desk.WorldTimeRate);
                        desk.WorldTimeAnchor = mTime.Groups[3].Value;
                        desk.WorldTimeFrozenText = string.Empty;
                        desk.HasWorldTime = true;
                        desk.WorldTimeSummaryText = $"Gen {desk.WorldTimeGeneration} · {desk.WorldTimeRate}x IC rate";
                        continue;
                    }

                    var mFrozen = RxWorldTimeFrozen.Match(s);
                    if (mFrozen.Success)
                    {
                        desk.WorldTimeFrozenText = mFrozen.Groups[1].Value.Trim();
                        continue;
                    }

                    var mPol = RxWorldTimePolicy.Match(s);
                    if (mPol.Success)
                    {
                        policyMap[mPol.Groups[1].Value.ToLowerInvariant()] = mPol.Groups[2].Value.Trim();
                        continue;
                    }

                    var mPackRow = RxPackListRow.Match(s);
                    if (mPackRow.Success)
                    {
                        string pref = mPackRow.Groups[1].Value;
                        int.TryParse(mPackRow.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ec);
                        if (!packMap.ContainsKey(pref)) packOrder.Add(pref);
                        packMap[pref] = new ParsedRulesPackSummary
                        {
                            PackRef = pref,
                            Kind = mPackRow.Groups[2].Value.Trim(),
                            EntryCount = ec,
                            DigestShort = mPackRow.Groups[4].Value,
                            ShowCommand = $"@tacsim/pack show {pref}"
                        };
                        continue;
                    }

                    var mPackShowHead = RxPackShowHead.Match(s);
                    if (mPackShowHead.Success)
                    {
                        desk.PackShowHeader = $"{mPackShowHead.Groups[1].Value} [{mPackShowHead.Groups[2].Value}]";
                        desk.PackEntries.Clear();
                        desk.PackNextShowCommand = string.Empty;
                        continue;
                    }

                    var mPackMore = RxPackShowMore.Match(s);
                    if (mPackMore.Success)
                    {
                        desk.PackNextShowCommand = mPackMore.Groups[2].Value.Trim();
                        continue;
                    }

                    if (!string.IsNullOrEmpty(desk.PackShowHeader) && RxPackShowEntry.IsMatch(s))
                    {
                        if (desk.PackEntries.Count < 32) desk.PackEntries.Add(s);
                        continue;
                    }

                    if (RxCorridorClockNotice.IsMatch(s))
                        desk.LatestNotice = s;
                }
            }

            var legsSorted = new List<ParsedCorridorLegInfo>(legMap.Values);
            legsSorted.Sort((a, b) => a.LegNumber.CompareTo(b.LegNumber));
            desk.Legs.AddRange(legsSorted);
            if (desk.LegCount == 0) desk.LegCount = desk.Legs.Count;

            foreach (var kv in policyMap)
                desk.WorldTimePolicies.Add($"{kv.Key}: {kv.Value}");

            for (int i = 0; i < packOrder.Count; i++)
                desk.Packs.Add(packMap[packOrder[i]]);

            desk.HasData = !string.IsNullOrEmpty(desk.CorridorId) ||
                           desk.Legs.Count > 0 ||
                           desk.VendorCustodyOffer != null ||
                           desk.HasWorldTime ||
                           desk.Packs.Count > 0 ||
                           !string.IsNullOrEmpty(desk.PackShowHeader) ||
                           !string.IsNullOrEmpty(desk.LatestNotice);
            return desk;
        }

        // ── Wave OL: Mind License Marketplace, Renewals, Peer Resale, Charter Trading & Counter Publishing ──

        private static readonly Regex RxMindListingCode = new Regex(
            @"^[A-Za-z0-9]{8}$",
            RegexOptions.Compiled);

        private static readonly Regex RxMindPlayerName = new Regex(
            @"^[A-Za-z0-9#*][A-Za-z0-9_ .:#*-]{0,47}$",
            RegexOptions.Compiled);

        private static readonly Regex RxMindDraftName = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9_ .-]{0,47}$",
            RegexOptions.Compiled);

        private static readonly Regex RxMindTradePrice = new Regex(
            @"^\d+(?:\.\d{1,2})?$",
            RegexOptions.Compiled);

        private static readonly Regex RxMindRow = new Regex(
            @"^([A-Za-z0-9]{8})\s{2,}(.+?)\s{2,}(sealed|open-resale|open)\s+class\s+([A-Za-z0-9]+)\s+(\S+)\s+(\d+)\+(\d+)\s+days(?:\s+(.*))?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindMore = new Regex(
            @"^More:\s+\+minds/next\s+([A-Za-z0-9]{8})$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindDetail = new Regex(
            @"^Listing\s+([A-Za-z0-9]{8}):\s+(.+?),\s+([^,]+),\s+class\s+([A-Za-z0-9]+)\s+and above\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindTermsLine = new Regex(
            @"^One seat for\s+(\d+)\s+IC days plus\s+(\d+)\s+days of Grace;\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindSplit = new Regex(
            @"^Price\s+([^:]+):\s+Registry\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindYourQuote = new Regex(
            @"^Your quote:\s+([^,]+),\s+good for\s+(\d+)\s+more seconds\.\s+Pay it with\s+\+minds/buy/pay\s+([A-Za-z0-9]{8})\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindQuoteExpired = new Regex(
            @"^Your quote has expired\.\s+Ask for a new one with\s+\+minds/buy\s+([A-Za-z0-9]{8})\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindYourEscrow = new Regex(
            @"^Your payment is held in escrow\.\s+Take the licen[cs]e with\s+\+minds/buy/complete\s+([A-Za-z0-9]{8})\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindHoldOwner = new Regex(
            @"^filed\s+(\d+)\s+(\S+)\s+(.+?)\s{2,}(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindHoldPaid = new Regex(
            @"^licen[cs]e\s+(\d+)\s+(\S+)\s+(.+?)\s{2,}(sealed|open-resale|open)\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindHoldMore = new Regex(
            @"^More:\s+(\+minds/holdings\s+(?:owner|paid)\s+\S+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindHoldWait = new Regex(
            @"^listing\s+([A-Za-z0-9]{8})\s+paid into escrow:",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindRenewOffer = new Regex(
            @"^Licen[cs]e\s+(\d+)\s+renews for\s+([^\s(]+)\s+\((\d+)\+(\d+)\s+IC days\);\s+the offer is open\s+(\d+)\s+more IC hours\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindResaleOffer = new Regex(
            @"^Licen[cs]e\s+(\d+)\s+is offered to you for\s+([^;]+);\s+the offer is open\s+(\d+)\s+more minutes\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindResaleAcceptHow = new Regex(
            @"^Accept it with\s+(\+minds/resell/accept\s+(\d+)\s+price=([0-9.]+))\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindCharterOffer = new Regex(
            @"^Filed mind\s+(\d+)\s+and its charter are offered to you for\s+([^;]+);\s+the offer is open\s+(\d+)\s+more minutes\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindCharterAcceptHow = new Regex(
            @"^Accept it with\s+(\+minds/charter/accept\s+(\d+)\s+price=([0-9.]+))\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxMindMarketNotice = new Regex(
            @"^(?:The mind market is not open here\.|Listing and buying minds happen at a market counter\.|No minds are for sale at this counter\.|You hold no mind licen[cs]es\.|Asking for a quote on listing|Paying your quote on listing|Taking the licen[cs]e from listing|Asking for your payment on listing|Listing filed mind |Offering licen[cs]e |Offering filed mind |Once that is confirmed|Accepting the offer for licen[cs]e|Paying .+ for filed mind |Licen[cs]e \d+ is not due for renewal|Your renewal payment for licen[cs]e|Paying .+ for the renewal of licen[cs]e|Turning down the renewal offer on licen[cs]e|Renewing your owner's licen[cs]e|Forking licen[cs]e |You hold no licen[cs]e |You own no filed mind |You have no offer for |None of your offers for |No listing here has the code|Your last market request is still being recorded)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static string NormalizeMindPositiveId(string raw)
        {
            string digits = (raw ?? string.Empty).Trim().TrimStart('#');
            if (string.IsNullOrEmpty(digits) || !ulong.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong val) || val == 0UL)
                return string.Empty;
            return digits;
        }

        public static string NormalizeMindTradePriceCredits(string raw)
        {
            string s = (raw ?? string.Empty).Trim();
            if (s.EndsWith("cr", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(0, s.Length - 2).Trim();
            if (!RxMindTradePrice.IsMatch(s)) return string.Empty;
            if (!decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal val)) return string.Empty;
            if (val < 0.01m || val > 1_000_000m) return string.Empty;
            return s;
        }

        private static string AppendOptionalMindOrg(string cmd, string orgName)
        {
            string org = (orgName ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(org)) return cmd;
            if (!RxSafeOrgSlug.IsMatch(org)) return string.Empty;
            return $"{cmd} org={org}";
        }

        public static string FormatMindsListCommand(string listingCode = null)
        {
            string code = (listingCode ?? string.Empty).Trim();
            return RxMindListingCode.IsMatch(code) ? $"+minds {code}" : "+minds";
        }

        public static string FormatMindsNextCommand(string cursorCode)
        {
            string code = (cursorCode ?? string.Empty).Trim();
            return RxMindListingCode.IsMatch(code) ? $"+minds/next {code}" : string.Empty;
        }

        public static string FormatMindsHoldingsCommand(string orgName = null)
            => AppendOptionalMindOrg("+minds/holdings", orgName);

        public static string FormatMindsBuyStepCommand(string listingCode, string step, string orgName = null)
        {
            string code = (listingCode ?? string.Empty).Trim();
            if (!RxMindListingCode.IsMatch(code)) return string.Empty;
            string verb = (step ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "quote" => $"+minds/buy {code}",
                "pay" => $"+minds/buy/pay {code}",
                "complete" => $"+minds/buy/complete {code}",
                "refund" => $"+minds/buy/refund {code}",
                _ => string.Empty
            };
            return string.IsNullOrEmpty(verb) ? string.Empty : AppendOptionalMindOrg(verb, orgName);
        }

        public static string FormatMindsRenewCommand(string licenseId, string step = "check", string orgName = null)
        {
            string id = NormalizeMindPositiveId(licenseId);
            if (string.IsNullOrEmpty(id)) return string.Empty;
            string verb = (step ?? "check").Trim().ToLowerInvariant() switch
            {
                "check" => $"+minds/renew {id}",
                "pay" => $"+minds/renew/pay {id}",
                "decline" => $"+minds/renew/decline {id}",
                _ => string.Empty
            };
            return string.IsNullOrEmpty(verb) ? string.Empty : AppendOptionalMindOrg(verb, orgName);
        }

        public static string FormatMindsResellOfferCommand(string licenseId, string playerName, string priceCredits)
        {
            string id = NormalizeMindPositiveId(licenseId);
            string player = (playerName ?? string.Empty).Trim();
            string price = NormalizeMindTradePriceCredits(priceCredits);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(price) || string.IsNullOrEmpty(player) ||
                player.IndexOf('=') >= 0 || !RxMindPlayerName.IsMatch(player))
                return string.Empty;
            return $"+minds/resell {id}={player} price={price}";
        }

        public static string FormatMindsResellAcceptCommand(string licenseId, string priceCredits = null)
        {
            string id = NormalizeMindPositiveId(licenseId);
            if (string.IsNullOrEmpty(id)) return string.Empty;
            string rawPrice = (priceCredits ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(rawPrice)) return $"+minds/resell/accept {id}";
            string price = NormalizeMindTradePriceCredits(rawPrice);
            return string.IsNullOrEmpty(price) ? string.Empty : $"+minds/resell/accept {id} price={price}";
        }

        public static string FormatMindsCharterOfferCommand(string filedId, string playerName, string priceCredits)
        {
            string id = NormalizeMindPositiveId(filedId);
            string player = (playerName ?? string.Empty).Trim();
            string price = NormalizeMindTradePriceCredits(priceCredits);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(price) || string.IsNullOrEmpty(player) ||
                player.IndexOf('=') >= 0 || !RxMindPlayerName.IsMatch(player))
                return string.Empty;
            return $"+minds/charter {id}={player} price={price}";
        }

        public static string FormatMindsCharterAcceptCommand(string filedId, string priceCredits = null)
        {
            string id = NormalizeMindPositiveId(filedId);
            if (string.IsNullOrEmpty(id)) return string.Empty;
            string rawPrice = (priceCredits ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(rawPrice)) return $"+minds/charter/accept {id}";
            string price = NormalizeMindTradePriceCredits(rawPrice);
            return string.IsNullOrEmpty(price) ? string.Empty : $"+minds/charter/accept {id} price={price}";
        }

        public static string FormatMindPublishCommand(string filedId, string form, int royaltyPermille = 0, bool transferable = true)
        {
            string id = NormalizeMindPositiveId(filedId);
            string f = (form ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(id) || (f != "sealed" && f != "open" && f != "open-resale"))
                return string.Empty;
            if (royaltyPermille < 0 || royaltyPermille > 300) return string.Empty;
            if (f == "sealed" && royaltyPermille != 0) return string.Empty;
            string cmd = $"@mind/publish {id} form={f}";
            if (f != "sealed" && royaltyPermille > 0) cmd += $" royalty={royaltyPermille}";
            if (!transferable) cmd += " transfer=no";
            return cmd;
        }

        public static string FormatMindAttestCommand(string filedId, string orgName = null)
        {
            string id = NormalizeMindPositiveId(filedId);
            return string.IsNullOrEmpty(id) ? string.Empty : AppendOptionalMindOrg($"@mind/attest {id}", orgName);
        }

        public static string FormatMindForkCommand(string licenseId, string draftName)
        {
            string id = NormalizeMindPositiveId(licenseId);
            string name = (draftName ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name) || name.IndexOf('=') >= 0 || !RxMindDraftName.IsMatch(name))
                return string.Empty;
            return $"@mind/fork {id}={name}";
        }

        public static ParsedMindMarketDesk ParseMindMarketLines(IEnumerable<string> lines)
        {
            var desk = new ParsedMindMarketDesk();
            if (lines == null) return desk;

            var listingMap = new Dictionary<string, ParsedMindMarketListingRow>(StringComparer.Ordinal);
            var listingOrder = new List<string>();
            var holdingMap = new Dictionary<string, ParsedMindHoldingRow>(StringComparer.Ordinal);
            var holdingOrder = new List<string>();
            var waitingMap = new Dictionary<string, ParsedMindWaitingPurchase>(StringComparer.Ordinal);
            var tradeOfferMap = new Dictionary<string, ParsedMindPrivateTradeOffer>(StringComparer.Ordinal);
            var tradeOrder = new List<string>();

            foreach (string rawLine in lines)
            {
                if (string.IsNullOrWhiteSpace(rawLine)) continue;
                string[] parts = rawLine.Replace("\r", string.Empty).Split('\n');
                for (int p = 0; p < parts.Length; p++)
                {
                    string s = TacSimEconomyPanels.StripRichTags(parts[p]).Trim();
                    if (string.IsNullOrEmpty(s)) continue;

                    if (string.Equals(s, "No minds are for sale at this counter.", StringComparison.OrdinalIgnoreCase))
                    {
                        listingMap.Clear();
                        listingOrder.Clear();
                        desk.ListingsEmpty = true;
                        desk.ListingsNextCode = string.Empty;
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mRow = RxMindRow.Match(s);
                    if (mRow.Success)
                    {
                        desk.ListingsEmpty = false;
                        string code = mRow.Groups[1].Value;
                        int.TryParse(mRow.Groups[6].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int termD);
                        int.TryParse(mRow.Groups[7].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int graceD);
                        if (!listingMap.ContainsKey(code)) listingOrder.Add(code);
                        listingMap[code] = new ParsedMindMarketListingRow
                        {
                            Code = code,
                            Name = mRow.Groups[2].Value.Trim(),
                            Form = mRow.Groups[3].Value.ToLowerInvariant(),
                            CoreClass = mRow.Groups[4].Value.ToUpperInvariant(),
                            PriceText = mRow.Groups[5].Value.Trim(),
                            TermDays = termD,
                            GraceDays = graceD,
                            Flags = mRow.Groups[8].Success ? mRow.Groups[8].Value.Trim() : string.Empty,
                            DetailCommand = $"+minds {code}",
                            QuoteCommand = $"+minds/buy {code}"
                        };
                        continue;
                    }

                    var mMore = RxMindMore.Match(s);
                    if (mMore.Success)
                    {
                        desk.ListingsNextCode = mMore.Groups[1].Value;
                        continue;
                    }

                    var mDetail = RxMindDetail.Match(s);
                    if (mDetail.Success)
                    {
                        desk.Detail = new ParsedMindListingDetail
                        {
                            Code = mDetail.Groups[1].Value,
                            Name = mDetail.Groups[2].Value.Trim(),
                            Form = mDetail.Groups[3].Value.Trim(),
                            CoreClass = mDetail.Groups[4].Value.ToUpperInvariant(),
                            QuoteState = "none"
                        };
                        continue;
                    }

                    if (desk.Detail != null && RxMindTermsLine.IsMatch(s))
                    {
                        desk.Detail.TermsText = s;
                        continue;
                    }
                    if (desk.Detail != null && RxMindSplit.IsMatch(s))
                    {
                        desk.Detail.SplitText = s;
                        continue;
                    }

                    var mYourQuote = RxMindYourQuote.Match(s);
                    if (mYourQuote.Success)
                    {
                        string code = mYourQuote.Groups[3].Value;
                        if (desk.Detail == null || !string.Equals(desk.Detail.Code, code, StringComparison.Ordinal))
                        {
                            desk.Detail = new ParsedMindListingDetail
                            {
                                Code = code,
                                Name = listingMap.TryGetValue(code, out var lr) ? lr.Name : code,
                                Form = listingMap.TryGetValue(code, out var lr2) ? lr2.Form : string.Empty,
                                CoreClass = listingMap.TryGetValue(code, out var lr3) ? lr3.CoreClass : string.Empty
                            };
                        }
                        desk.Detail.QuoteState = "live";
                        desk.Detail.QuoteStatusText = s;
                        continue;
                    }

                    var mExpired = RxMindQuoteExpired.Match(s);
                    if (mExpired.Success)
                    {
                        string code = mExpired.Groups[1].Value;
                        if (desk.Detail != null && string.Equals(desk.Detail.Code, code, StringComparison.Ordinal))
                        {
                            desk.Detail.QuoteState = "expired";
                            desk.Detail.QuoteStatusText = s;
                        }
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mEscrow = RxMindYourEscrow.Match(s);
                    if (mEscrow.Success)
                    {
                        string code = mEscrow.Groups[1].Value;
                        if (desk.Detail == null || !string.Equals(desk.Detail.Code, code, StringComparison.Ordinal))
                        {
                            desk.Detail = new ParsedMindListingDetail { Code = code, Name = code };
                        }
                        desk.Detail.QuoteState = "escrow";
                        desk.Detail.QuoteStatusText = s;
                        waitingMap[code] = new ParsedMindWaitingPurchase
                        {
                            Code = code,
                            CompleteCommand = $"+minds/buy/complete {code}",
                            RefundCommand = $"+minds/buy/refund {code}"
                        };
                        continue;
                    }

                    if (Regex.IsMatch(s, @"^You hold no mind licen[cs]es\.$", RegexOptions.IgnoreCase))
                    {
                        holdingMap.Clear();
                        holdingOrder.Clear();
                        desk.HoldingsEmpty = true;
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mHoldPaid = RxMindHoldPaid.Match(s);
                    if (mHoldPaid.Success)
                    {
                        desk.HoldingsEmpty = false;
                        string id = mHoldPaid.Groups[1].Value;
                        string key = $"paid:{id}";
                        if (!holdingMap.ContainsKey(key)) holdingOrder.Add(key);
                        holdingMap[key] = new ParsedMindHoldingRow
                        {
                            Kind = "paid",
                            Id = id,
                            LineKind = mHoldPaid.Groups[2].Value,
                            Name = mHoldPaid.Groups[3].Value.Trim(),
                            Form = mHoldPaid.Groups[4].Value.ToLowerInvariant(),
                            PhaseAndFlags = mHoldPaid.Groups[5].Value.Trim()
                        };
                        continue;
                    }

                    var mHoldOwner = RxMindHoldOwner.Match(s);
                    if (mHoldOwner.Success)
                    {
                        desk.HoldingsEmpty = false;
                        string id = mHoldOwner.Groups[1].Value;
                        string key = $"owner:{id}";
                        if (!holdingMap.ContainsKey(key)) holdingOrder.Add(key);
                        holdingMap[key] = new ParsedMindHoldingRow
                        {
                            Kind = "owner",
                            Id = id,
                            LineKind = mHoldOwner.Groups[2].Value,
                            Name = mHoldOwner.Groups[3].Value.Trim(),
                            PhaseAndFlags = mHoldOwner.Groups[4].Value.Trim()
                        };
                        continue;
                    }

                    var mHoldMore = RxMindHoldMore.Match(s);
                    if (mHoldMore.Success)
                    {
                        desk.HoldingsMoreCommand = mHoldMore.Groups[1].Value.Trim();
                        continue;
                    }

                    var mWait = RxMindHoldWait.Match(s);
                    if (mWait.Success)
                    {
                        string code = mWait.Groups[1].Value;
                        waitingMap[code] = new ParsedMindWaitingPurchase
                        {
                            Code = code,
                            CompleteCommand = $"+minds/buy/complete {code}",
                            RefundCommand = $"+minds/buy/refund {code}"
                        };
                        continue;
                    }

                    var mRenew = RxMindRenewOffer.Match(s);
                    if (mRenew.Success)
                    {
                        string lid = mRenew.Groups[1].Value;
                        int.TryParse(mRenew.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int td);
                        int.TryParse(mRenew.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int gd);
                        int.TryParse(mRenew.Groups[5].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hl);
                        desk.RenewalOffer = new ParsedMindRenewalOffer
                        {
                            LicenseId = lid,
                            PriceText = mRenew.Groups[2].Value,
                            TermDays = td,
                            GraceDays = gd,
                            HoursLeft = hl,
                            PayCommand = $"+minds/renew/pay {lid}",
                            DeclineCommand = $"+minds/renew/decline {lid}"
                        };
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mResale = RxMindResaleOffer.Match(s);
                    if (mResale.Success)
                    {
                        string lid = mResale.Groups[1].Value;
                        string key = $"resale:{lid}";
                        int.TryParse(mResale.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mins);
                        if (!tradeOfferMap.ContainsKey(key)) tradeOrder.Add(key);
                        tradeOfferMap[key] = new ParsedMindPrivateTradeOffer
                        {
                            Kind = "resale",
                            SubjectId = lid,
                            PriceText = mResale.Groups[2].Value.Trim(),
                            MinutesLeft = mins
                        };
                        continue;
                    }

                    var mResaleHow = RxMindResaleAcceptHow.Match(s);
                    if (mResaleHow.Success)
                    {
                        string lid = mResaleHow.Groups[2].Value;
                        string key = $"resale:{lid}";
                        if (!tradeOfferMap.TryGetValue(key, out var cur))
                        {
                            tradeOrder.Add(key);
                            cur = new ParsedMindPrivateTradeOffer { Kind = "resale", SubjectId = lid, PriceText = $"{mResaleHow.Groups[3].Value}cr" };
                            tradeOfferMap[key] = cur;
                        }
                        cur.AcceptCommand = mResaleHow.Groups[1].Value.Trim();
                        cur.PriceAmountToken = mResaleHow.Groups[3].Value;
                        continue;
                    }

                    var mCharter = RxMindCharterOffer.Match(s);
                    if (mCharter.Success)
                    {
                        string fid = mCharter.Groups[1].Value;
                        string key = $"charter:{fid}";
                        int.TryParse(mCharter.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mins);
                        if (!tradeOfferMap.ContainsKey(key)) tradeOrder.Add(key);
                        tradeOfferMap[key] = new ParsedMindPrivateTradeOffer
                        {
                            Kind = "charter",
                            SubjectId = fid,
                            PriceText = mCharter.Groups[2].Value.Trim(),
                            MinutesLeft = mins
                        };
                        continue;
                    }

                    var mCharterHow = RxMindCharterAcceptHow.Match(s);
                    if (mCharterHow.Success)
                    {
                        string fid = mCharterHow.Groups[2].Value;
                        string key = $"charter:{fid}";
                        if (!tradeOfferMap.TryGetValue(key, out var cur))
                        {
                            tradeOrder.Add(key);
                            cur = new ParsedMindPrivateTradeOffer { Kind = "charter", SubjectId = fid, PriceText = $"{mCharterHow.Groups[3].Value}cr" };
                            tradeOfferMap[key] = cur;
                        }
                        cur.AcceptCommand = mCharterHow.Groups[1].Value.Trim();
                        cur.PriceAmountToken = mCharterHow.Groups[3].Value;
                        continue;
                    }

                    if (RxMindMarketNotice.IsMatch(s))
                        desk.LatestNotice = s;
                }
            }

            for (int i = 0; i < listingOrder.Count; i++) desk.Listings.Add(listingMap[listingOrder[i]]);
            for (int i = 0; i < holdingOrder.Count; i++) desk.Holdings.Add(holdingMap[holdingOrder[i]]);
            foreach (var kv in waitingMap) desk.WaitingPurchases.Add(kv.Value);
            for (int i = 0; i < tradeOrder.Count; i++) desk.PrivateTradeOffers.Add(tradeOfferMap[tradeOrder[i]]);

            desk.HasData = desk.Listings.Count > 0 ||
                           desk.ListingsEmpty ||
                           desk.Detail != null ||
                           desk.Holdings.Count > 0 ||
                           desk.HoldingsEmpty ||
                           desk.WaitingPurchases.Count > 0 ||
                           desk.RenewalOffer != null ||
                           desk.PrivateTradeOffers.Count > 0 ||
                           !string.IsNullOrEmpty(desk.LatestNotice);
            return desk;
        }

        // ── Wave OM: Sortie Planning, Presets, Consent Fences, Workpoints, Operations & Station Control ──

        private static readonly Regex RxSortieDraftRef = new Regex(
            @"^#?(\d+)(?::(\d+))?$",
            RegexOptions.Compiled);

        private static readonly Regex RxSortieRevRef = new Regex(
            @"^(\d+):(\d+)$",
            RegexOptions.Compiled);

        private static readonly Regex RxSortieOpRef = new Regex(
            @"^(?:#?(\d+):)?(\d+):(\d+)$",
            RegexOptions.Compiled);

        private static readonly Regex RxSortiePresetName = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9_ .-]{0,47}$",
            RegexOptions.Compiled);

        private static readonly Regex RxSortiePresetRow = new Regex(
            @"^Preset\s+(\d+):\s+(.+?)\s+\(revision\s+(\d+)\)\s+[—-]\s+\+sortie/load\s+(\d+:\d+);\s+\+sortie/copy\s+\d+:\d+=<new name>;\s+\+sortie/drop-preset\s+(\d+:\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieDraftRow = new Regex(
            @"^Draft\s+(\d+),\s+revision\s+(\d+),\s+organizer\s+#(\d+)\s+[—-]\s+\+sortie/plan\s+(\d+:\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieWorkpoint = new Regex(
            @"^Work point:\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieDiscardHint = new Regex(
            @"^Discard:\s+\+sortie/discard\s+(\d+:\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieFenceCmd = new Regex(
            @"^\+sortie/(accept|ready|decline)\s+(\d+:\d+:\d+:[A-Za-z0-9_-]+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieActiveHead = new Regex(
            @"^(Prepared|Closed)\s+detachment for draft\s+(\d+),\s+activation revision\s+(\d+)\s+\(source draft revision\s+(\d+),\s+duty\s+([^)]+)\)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieActiveSlot = new Regex(
            @"^Slot\s+(\d+):\s+unit\s+#(\d+)\s+[—-]\s+(.+?)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieSeatHint = new Regex(
            @"^Arrange NPC station:\s+(\+sortie/seat\s+\d+:\d+=\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortiePreflightHint = new Regex(
            @"^Inspect launch:\s+(\+sortie/preflight\s+\d+:\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieDeactivateHint = new Regex(
            @"^Release:\s+(\+sortie/deactivate\s+\d+:\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieChatHint = new Regex(
            @"^Detachment IC chat:\s+(\+sortie/chat\s+\d+:\d+:\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxStationBilletRow = new Regex(
            @"^(.+?)\s+[—-]\s+`([^`]+)`\s+\(([^)]+)\)(\s+\[FOCUSED\])?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxStationDriving = new Regex(
            @"^You are (?:directing .+? at|driving)\s+`([^`]+)`\s+on\s+(.+?)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RxSortieStationNotice = new Regex(
            @"^(?:No saved plans\.|No current sortie invitations\.|No accepted roster for that draft\.|You hold no billets\.|You are driving no station\.|That plan or selection is unavailable\.|Detachment selection unavailable\.|Only the operation organizer|Return unavailable\.|Accept the assignment, then mark ready)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string FormatSortiePlansCommand() => "+sortie/plans";
        public static string FormatSortieInvitationsCommand() => "+sortie/invitations";
        public static string FormatSortieHistoryCommand() => "+sortie/history";

        public static string FormatSortiePlanInspectCommand(string draftRef)
        {
            var m = RxSortieDraftRef.Match((draftRef ?? string.Empty).Trim());
            if (!m.Success) return string.Empty;
            return m.Groups[2].Success ? $"+sortie/plan {m.Groups[1].Value}:{m.Groups[2].Value}" : $"+sortie/plan {m.Groups[1].Value}";
        }

        public static string FormatSortieActiveCommand(string draftRef)
        {
            var m = RxSortieDraftRef.Match((draftRef ?? string.Empty).Trim());
            if (!m.Success) return string.Empty;
            return m.Groups[2].Success ? $"+sortie/active {m.Groups[1].Value}:{m.Groups[2].Value}" : $"+sortie/active {m.Groups[1].Value}";
        }

        public static string FormatSortieWorkpointCommand(string draftRevRef, int x, int y, bool clear = false)
        {
            var m = RxSortieRevRef.Match((draftRevRef ?? string.Empty).Trim());
            if (!m.Success) return string.Empty;
            if (clear) return $"+sortie/workpoint {m.Groups[1].Value}:{m.Groups[2].Value}=none";
            if (x < 0 || x > 511 || y < 0 || y > 511) return string.Empty;
            return $"+sortie/workpoint {m.Groups[1].Value}:{m.Groups[2].Value}={x},{y}";
        }

        public static string FormatSortieSavePresetCommand(string draftRevRef, string presetName)
        {
            var m = RxSortieRevRef.Match((draftRevRef ?? string.Empty).Trim());
            string name = (presetName ?? string.Empty).Trim();
            if (!m.Success || string.IsNullOrEmpty(name) || name.IndexOf('=') >= 0 || !RxSortiePresetName.IsMatch(name))
                return string.Empty;
            return $"+sortie/save {m.Groups[1].Value}:{m.Groups[2].Value}={name}";
        }

        public static string FormatSortieDiscardDraftCommand(string draftRevRef)
        {
            var m = RxSortieRevRef.Match((draftRevRef ?? string.Empty).Trim());
            return m.Success ? $"+sortie/discard {m.Groups[1].Value}:{m.Groups[2].Value}" : string.Empty;
        }

        public static string FormatSortieActivateCommand(string draftRevRef, string duty)
        {
            var m = RxSortieRevRef.Match((draftRevRef ?? string.Empty).Trim());
            string d = (duty ?? string.Empty).Trim().ToLowerInvariant();
            if (!m.Success || (d != "mining" && d != "combat" && d != "recovery")) return string.Empty;
            return $"+sortie/activate {m.Groups[1].Value}:{m.Groups[2].Value}={d}";
        }

        public static string FormatSortieDeactivateCommand(string draftActRevRef)
        {
            var m = RxSortieRevRef.Match((draftActRevRef ?? string.Empty).Trim());
            return m.Success ? $"+sortie/deactivate {m.Groups[1].Value}:{m.Groups[2].Value}" : string.Empty;
        }

        public static string FormatSortiePreflightCommand(string draftActRevRef)
        {
            var m = RxSortieRevRef.Match((draftActRevRef ?? string.Empty).Trim());
            return m.Success ? $"+sortie/preflight {m.Groups[1].Value}:{m.Groups[2].Value}" : string.Empty;
        }

        public static string FormatSortieOperationCommand(string opRef, string action = "operation")
        {
            var m = RxSortieOpRef.Match((opRef ?? string.Empty).Trim());
            string act = (action ?? "operation").Trim().ToLowerInvariant();
            if (!m.Success || (act != "operation" && act != "command-grants" && act != "end" && act != "refresh"))
                return string.Empty;
            string clean = m.Groups[1].Success
                ? $"{m.Groups[1].Value}:{m.Groups[2].Value}:{m.Groups[3].Value}"
                : $"{m.Groups[2].Value}:{m.Groups[3].Value}";
            return $"+sortie/{act} {clean}";
        }

        public static string FormatSortieSlotActionCommand(string opRef, string action, int slot, bool all = false)
        {
            var m = RxSortieOpRef.Match((opRef ?? string.Empty).Trim());
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (!m.Success || (act != "launch" && act != "recover" && act != "cancel-launch" && act != "seat"))
                return string.Empty;
            string clean = m.Groups[1].Success
                ? $"{m.Groups[1].Value}:{m.Groups[2].Value}:{m.Groups[3].Value}"
                : $"{m.Groups[2].Value}:{m.Groups[3].Value}";
            if (all) return act == "launch" ? $"+sortie/launch {clean}=all" : string.Empty;
            if (slot < 1 || slot > 6) return string.Empty;
            return $"+sortie/{act} {clean}={slot}";
        }

        public static string FormatStationsListCommand() => "+stations";
        public static string FormatStationShowCommand() => "@station/show";

        public static string FormatStationReleaseCommand(string unitId, string station)
        {
            string id = (unitId ?? string.Empty).Trim().TrimStart('#');
            string st = (station ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(id) || !Regex.IsMatch(id, @"^\d+$") || !RxSafeStationName.IsMatch(st))
                return string.Empty;
            return $"@station/release #{id}/{st}";
        }

        public static string FormatStationCancelCommand(string unitId, string station)
        {
            string id = (unitId ?? string.Empty).Trim().TrimStart('#');
            string st = (station ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(id) || !Regex.IsMatch(id, @"^\d+$") || !RxSafeStationName.IsMatch(st))
                return string.Empty;
            return $"@station/cancel #{id}/{st}";
        }

        public static ParsedSortiePlanningAndStationDesk ParseSortiePlanningAndStationLines(IEnumerable<string> lines)
        {
            var desk = new ParsedSortiePlanningAndStationDesk();
            if (lines == null) return desk;

            var presetMap = new Dictionary<string, ParsedSortiePresetRow>(StringComparer.Ordinal);
            var presetOrder = new List<string>();
            var draftMap = new Dictionary<string, ParsedSortieDraftRow>(StringComparer.Ordinal);
            var draftOrder = new List<string>();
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

                    if (s.StartsWith("No saved plans.", StringComparison.OrdinalIgnoreCase))
                    {
                        presetMap.Clear();
                        presetOrder.Clear();
                        draftMap.Clear();
                        draftOrder.Clear();
                        desk.PlansEmpty = true;
                        desk.LatestNotice = s;
                        continue;
                    }
                    if (string.Equals(s, "No current sortie invitations.", StringComparison.OrdinalIgnoreCase))
                    {
                        desk.InvitationsEmpty = true;
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mPreset = RxSortiePresetRow.Match(s);
                    if (mPreset.Success)
                    {
                        desk.PlansEmpty = false;
                        string pid = mPreset.Groups[1].Value;
                        if (!presetMap.ContainsKey(pid)) presetOrder.Add(pid);
                        presetMap[pid] = new ParsedSortiePresetRow
                        {
                            Id = pid,
                            Name = mPreset.Groups[2].Value.Trim(),
                            Revision = mPreset.Groups[3].Value,
                            LoadCommand = $"+sortie/load {mPreset.Groups[4].Value}",
                            DropCommand = $"+sortie/drop-preset {mPreset.Groups[5].Value}"
                        };
                        continue;
                    }

                    var mDraft = RxSortieDraftRow.Match(s);
                    if (mDraft.Success)
                    {
                        desk.PlansEmpty = false;
                        desk.InvitationsEmpty = false;
                        string key = $"{mDraft.Groups[3].Value}:{mDraft.Groups[1].Value}";
                        if (!draftMap.ContainsKey(key)) draftOrder.Add(key);
                        draftMap[key] = new ParsedSortieDraftRow
                        {
                            Id = mDraft.Groups[1].Value,
                            Revision = mDraft.Groups[2].Value,
                            OrganizerId = mDraft.Groups[3].Value,
                            PlanCommand = $"+sortie/plan {mDraft.Groups[4].Value}",
                            ActiveCommand = $"+sortie/active {mDraft.Groups[4].Value}"
                        };
                        continue;
                    }

                    var mWp = RxSortieWorkpoint.Match(s);
                    if (mWp.Success && !s.StartsWith("Work point: +sortie/", StringComparison.OrdinalIgnoreCase))
                    {
                        desk.WorkPointText = mWp.Groups[1].Value.Trim();
                        continue;
                    }

                    var mDiscard = RxSortieDiscardHint.Match(s);
                    if (mDiscard.Success)
                    {
                        desk.EditableDraftRev = mDiscard.Groups[1].Value;
                        continue;
                    }

                    var mFence = RxSortieFenceCmd.Match(s);
                    if (mFence.Success)
                    {
                        string verb = mFence.Groups[1].Value.ToLowerInvariant();
                        if (verb == "accept") desk.AcceptFenceCommand = $"+sortie/accept {mFence.Groups[2].Value}";
                        else if (verb == "ready") desk.ReadyFenceCommand = $"+sortie/ready {mFence.Groups[2].Value}";
                        else if (verb == "decline") desk.DeclineFenceCommand = $"+sortie/decline {mFence.Groups[2].Value}";
                        continue;
                    }

                    var mActHead = RxSortieActiveHead.Match(s);
                    if (mActHead.Success)
                    {
                        desk.ActiveRoster = new ParsedSortieActiveRoster
                        {
                            Status = string.Equals(mActHead.Groups[1].Value, "Prepared", StringComparison.OrdinalIgnoreCase) ? "Prepared" : "Closed",
                            DraftId = mActHead.Groups[2].Value,
                            ActivationRev = mActHead.Groups[3].Value,
                            SourceRev = mActHead.Groups[4].Value,
                            Duty = mActHead.Groups[5].Value.Trim()
                        };
                        continue;
                    }

                    var mActSlot = RxSortieActiveSlot.Match(s);
                    if (mActSlot.Success && desk.ActiveRoster != null && int.TryParse(mActSlot.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int slotNum))
                    {
                        desk.ActiveRoster.Slots.Add(new ParsedSortieActiveSlot
                        {
                            Slot = slotNum,
                            UnitId = mActSlot.Groups[2].Value,
                            ControllerLabel = mActSlot.Groups[3].Value.Trim()
                        });
                        continue;
                    }

                    var mSeat = RxSortieSeatHint.Match(s);
                    if (mSeat.Success && desk.ActiveRoster != null && desk.ActiveRoster.Slots.Count > 0)
                    {
                        desk.ActiveRoster.Slots[desk.ActiveRoster.Slots.Count - 1].SeatCommand = mSeat.Groups[1].Value.Trim();
                        continue;
                    }

                    var mPre = RxSortiePreflightHint.Match(s);
                    if (mPre.Success && desk.ActiveRoster != null)
                    {
                        desk.ActiveRoster.PreflightCommand = mPre.Groups[1].Value.Trim();
                        continue;
                    }

                    var mDeact = RxSortieDeactivateHint.Match(s);
                    if (mDeact.Success && desk.ActiveRoster != null)
                    {
                        desk.ActiveRoster.DeactivateCommand = mDeact.Groups[1].Value.Trim();
                        continue;
                    }

                    var mChat = RxSortieChatHint.Match(s);
                    if (mChat.Success && desk.ActiveRoster != null)
                    {
                        desk.ActiveRoster.ChatCommand = mChat.Groups[1].Value.Trim();
                        continue;
                    }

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
                        desk.DrivingUnitId = string.Empty;
                        desk.DrivingStation = string.Empty;
                        continue;
                    }

                    var mDrv = RxStationDriving.Match(s);
                    if (mDrv.Success)
                    {
                        desk.DrivingStatusText = s;
                        desk.DrivingStation = mDrv.Groups[1].Value.Trim();
                        var mUid = Regex.Match(mDrv.Groups[2].Value, @"#(\d+)");
                        desk.DrivingUnitId = mUid.Success ? mUid.Groups[1].Value : string.Empty;
                        continue;
                    }

                    var mBil = RxStationBilletRow.Match(s);
                    if (mBil.Success)
                    {
                        desk.BilletsEmpty = false;
                        string uLbl = mBil.Groups[1].Value.Trim();
                        string st = mBil.Groups[2].Value.Trim();
                        var mUid = Regex.Match(uLbl, @"#(\d+)");
                        string uid = mUid.Success ? mUid.Groups[1].Value : string.Empty;
                        string key = $"{uLbl}:{st}";
                        if (!billetMap.ContainsKey(key)) billetOrder.Add(key);
                        billetMap[key] = new ParsedStationBilletRow
                        {
                            UnitLabel = uLbl,
                            UnitId = uid,
                            Station = st,
                            Role = mBil.Groups[3].Value.Trim(),
                            Focused = mBil.Groups[4].Success && !string.IsNullOrEmpty(mBil.Groups[4].Value),
                            FocusCommand = !string.IsNullOrEmpty(uid) ? FormatStationFocusCommand(uid, st) : string.Empty,
                            ReleaseCommand = !string.IsNullOrEmpty(uid) ? FormatStationReleaseCommand(uid, st) : string.Empty,
                            CancelCommand = !string.IsNullOrEmpty(uid) ? FormatStationCancelCommand(uid, st) : string.Empty
                        };
                        continue;
                    }

                    if (RxSortieStationNotice.IsMatch(s))
                        desk.LatestNotice = s;
                }
            }

            for (int i = 0; i < presetOrder.Count; i++) desk.Presets.Add(presetMap[presetOrder[i]]);
            for (int i = 0; i < draftOrder.Count; i++) desk.Drafts.Add(draftMap[draftOrder[i]]);
            for (int i = 0; i < billetOrder.Count; i++) desk.Billets.Add(billetMap[billetOrder[i]]);

            desk.HasData = desk.Presets.Count > 0 ||
                           desk.Drafts.Count > 0 ||
                           desk.PlansEmpty ||
                           desk.InvitationsEmpty ||
                           !string.IsNullOrEmpty(desk.WorkPointText) ||
                           !string.IsNullOrEmpty(desk.AcceptFenceCommand) ||
                           desk.ActiveRoster != null ||
                           desk.Billets.Count > 0 ||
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

        public static readonly string[] MindLaunchRecipes = new[]
        {
            "meridiani", "coprates", "safe_conduct"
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

        public static string FormatJourneyPlanCommand(string carrier, string routeId, string legsSpec)
        {
            string c = CleanSingleLineToken(carrier, 64);
            string r = CleanSingleLineToken(routeId, 64);
            string l = CleanSingleLineToken(legsSpec, 160);
            if (string.IsNullOrEmpty(c) || string.IsNullOrEmpty(r) || string.IsNullOrEmpty(l)) return string.Empty;
            if (c.IndexOf('=') >= 0 || Regex.IsMatch(r, @"\s")) return string.Empty;
            return $"@journey/plan {c}={r} {l}";
        }

        public static string FormatJourneyDepartCommand(string carrier, string routeId, string legsSpec)
        {
            string c = CleanSingleLineToken(carrier, 64);
            string r = CleanSingleLineToken(routeId, 64);
            string l = CleanSingleLineToken(legsSpec, 160);
            if (string.IsNullOrEmpty(c) || string.IsNullOrEmpty(r) || string.IsNullOrEmpty(l)) return string.Empty;
            if (c.IndexOf('=') >= 0 || Regex.IsMatch(r, @"\s")) return string.Empty;
            return $"@journey/depart {c}={r} {l}";
        }

        public static string FormatMindListCommand() => "@mind/list";

        public static string FormatMindInfoCommand(string name)
        {
            string n = CleanSingleLineToken(name, 64);
            if (string.IsNullOrEmpty(n) || n.IndexOfAny(new[] { '=', '@', '/' }) >= 0) return string.Empty;
            return $"@mind/info {n}";
        }

        public static string FormatMindNewCommand(string name, string fromRef = "")
        {
            string n = CleanSingleLineToken(name, 64);
            if (string.IsNullOrEmpty(n) || n.IndexOfAny(new[] { '=', '@', '/' }) >= 0) return string.Empty;
            string f = CleanSingleLineToken(fromRef, 80);
            if (string.IsNullOrEmpty(f) || f.IndexOf('=') >= 0) return $"@mind/new {n}";
            return $"@mind/new {n} FROM {f}";
        }

        public static string FormatMindLocalcopyCommand(string fromRef, string newName)
        {
            string src = CleanSingleLineToken(fromRef, 80);
            string dst = CleanSingleLineToken(newName, 64);
            if (string.IsNullOrEmpty(src) || string.IsNullOrEmpty(dst)) return string.Empty;
            if (src.IndexOf('=') >= 0 || dst.IndexOfAny(new[] { '=', '@', '/' }) >= 0) return string.Empty;
            return $"@mind/localcopy {src}={dst}";
        }

        public static string FormatMindRenameCommand(string name, string newName)
        {
            string src = CleanSingleLineToken(name, 64);
            string dst = CleanSingleLineToken(newName, 64);
            if (string.IsNullOrEmpty(src) || string.IsNullOrEmpty(dst)) return string.Empty;
            if (src.IndexOfAny(new[] { '=', '@', '/' }) >= 0 || dst.IndexOfAny(new[] { '=', '@', '/' }) >= 0) return string.Empty;
            return $"@mind/rename {src}={dst}";
        }

        public static string FormatMindRemoveCommand(string name)
        {
            string n = CleanSingleLineToken(name, 64);
            if (string.IsNullOrEmpty(n) || n.IndexOfAny(new[] { '=', '@', '/' }) >= 0) return string.Empty;
            return $"@mind/remove {n}";
        }

        public static string FormatMindCheckCommand(string name)
        {
            string n = CleanSingleLineToken(name, 64);
            if (string.IsNullOrEmpty(n) || n.IndexOfAny(new[] { '=', '@', '/' }) >= 0) return string.Empty;
            return $"@mind/check {n}";
        }

        public static string FormatMindSaveCommand(string name, string note)
        {
            string n = CleanSingleLineToken(name, 64);
            string msg = CleanSingleLineToken(note, 120);
            if (string.IsNullOrEmpty(n) || string.IsNullOrEmpty(msg) || n.IndexOf('=') >= 0) return string.Empty;
            return $"@mind/save {n}={msg}";
        }

        public static string FormatMindPruneCommand(int? limit = null)
        {
            if (!limit.HasValue) return "@mind/prune";
            int clamped = Math.Max(1, Math.Min(128, limit.Value));
            return $"@mind/prune {clamped}";
        }

        public static string FormatMindLaunchCommand(string recipe, string name)
        {
            string rec = CleanSingleLineToken(recipe, 24).ToLowerInvariant();
            string matched = null;
            for (int i = 0; i < MindLaunchRecipes.Length; i++)
            {
                if (MindLaunchRecipes[i] == rec) { matched = MindLaunchRecipes[i]; break; }
            }
            string n = CleanSingleLineToken(name, 64);
            if (matched == null || string.IsNullOrEmpty(n) || n.IndexOfAny(new[] { '=', '@', '/' }) >= 0) return string.Empty;
            return $"@mind/launch {matched}={n}";
        }

        public static string FormatMindRateCommand(string name, string rev)
        {
            string n = CleanSingleLineToken(name, 64);
            string r = CleanSingleLineToken(rev, 32);
            if (string.IsNullOrEmpty(n) || string.IsNullOrEmpty(r)) return string.Empty;
            if (n.IndexOfAny(new[] { '=', '@', '/' }) >= 0 || Regex.IsMatch(r, @"[\s=@/]")) return string.Empty;
            return $"@mind/rate {n}@{r}";
        }

        public static string FormatMindFileCommand(string name, string rev, string charterName = "")
        {
            string n = CleanSingleLineToken(name, 64);
            string r = CleanSingleLineToken(rev, 32);
            if (string.IsNullOrEmpty(n) || string.IsNullOrEmpty(r)) return string.Empty;
            if (n.IndexOfAny(new[] { '=', '@', '/' }) >= 0 || Regex.IsMatch(r, @"[\s=@/]")) return string.Empty;
            string ch = CleanSingleLineToken(charterName, 80);
            return string.IsNullOrEmpty(ch) ? $"@mind/file {n}@{r}" : $"@mind/file {n}@{r}={ch}";
        }

        public static string FormatMindUpdateCommand(string filedId, string name, string rev)
        {
            string f = CleanPositiveIntStr(filedId);
            string n = CleanSingleLineToken(name, 64);
            string r = CleanSingleLineToken(rev, 32);
            if (string.IsNullOrEmpty(f) || string.IsNullOrEmpty(n) || string.IsNullOrEmpty(r)) return string.Empty;
            if (n.IndexOfAny(new[] { '=', '@', '/' }) >= 0 || Regex.IsMatch(r, @"[\s=@/]")) return string.Empty;
            return $"@mind/update {f} {n}@{r}";
        }

        public static string FormatMindWithdrawCommand(string filedId)
        {
            string f = CleanPositiveIntStr(filedId);
            return string.IsNullOrEmpty(f) ? string.Empty : $"@mind/withdraw {f}";
        }

        public static string FormatMindClaimCommand(string hullsRaw, string testimony)
        {
            if (string.IsNullOrWhiteSpace(hullsRaw)) return string.Empty;
            string[] parts = Regex.Split(hullsRaw.Trim(), @"[\s,]+");
            var ids = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string tok = parts[i].Trim();
                if (string.IsNullOrEmpty(tok)) continue;
                string id = CleanPositiveIntStr(tok);
                if (string.IsNullOrEmpty(id)) return string.Empty;
                if (!ids.Contains(id)) ids.Add(id);
            }
            string said = CleanSingleLineToken(testimony, 240);
            if (ids.Count == 0 || ids.Count > 8 || string.IsNullOrEmpty(said)) return string.Empty;
            var hullRefs = new string[ids.Count];
            for (int i = 0; i < ids.Count; i++) hullRefs[i] = "#" + ids[i];
            return $"@mind/claim {string.Join(" ", hullRefs)} {said}";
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

        public static string FormatMindProvesCommand() => "@mind/proves";

        public static string FormatMindProvingCommand(string runId)
        {
            string id = CleanPositiveIntStr(runId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"@mind/proving {id}";
        }

        public static string FormatMindReportCommand(string runId, int? page = null)
        {
            string id = CleanPositiveIntStr(runId);
            if (string.IsNullOrEmpty(id)) return string.Empty;
            if (page.HasValue) return $"@mind/report {id} {Math.Max(1, page.Value)}";
            return $"@mind/report {id}";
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
        private static readonly Regex RxMindInfo = new Regex(
            @"^([^:\r\n]+?):\s+(\d+)\s+bytes;\s+class\s+([^;]+);\s+edit\s+(\d+);\s+revision\s+([^;]+);\s+(\d+)\s+named versions\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxMindCheckReport = new Regex(
            @"^(\S+)\s+(armed|unarmed):\s+ops\s+(\d+);\s+fees\s+(\d+);\s+(\d+)\s+intents;\s+fault\s+(.+?)\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxMindReserveFile = new Regex(
            @"^Reserving a charter for this filing first\. Once that is confirmed, type\s+(@mind/file\s+.+?)\s+again\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxMindProveRun = new Regex(
            @"^Run\s+(\d+):\s+([A-Za-z0-9_-]+);\s+(\d+)\s+(paired\s+)?games;\s+([0-9.]+)\s+unit-minutes(?:\s+charged)?\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxMindReportHead = new Regex(
            @"^Run\s+(\d+)\s+report,\s+page\s+(\d+)/(\d+)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxMindDoctrinePageHead = new Regex(
            @"^Stickney teaching library:\s+Standard Doctrine\s+/\s+(Line|Sentry|Sniper|Skirmisher|Hunter|Rearguard)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxMindDoctrineLesson = new Regex(
            @"^(Line|Sentry|Sniper|Skirmisher|Hunter|Rearguard):\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxMindListLine = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9_-]{0,47}(?:\s+[A-Za-z0-9_-]{1,32})?(?:,\s*[A-Za-z0-9][A-Za-z0-9_-]{0,47}(?:\s+[A-Za-z0-9_-]{1,32})?)*$",
            RegexOptions.Compiled);
        private static readonly Regex RxJourneyMindNotice = new Regex(
            @"^(?:No carrier journeys\.|No journey\.|Carrier journeys:|No authored minds\.|Mind draft created\.|Owned draft copied\.|Working library entry removed\.|Draft removal requested\.|Library lifecycle change saved\.|Pruned \d+ unreferenced owned revisions|Launch draft imported\.|Authoring job \d+ queued\.|Reserving a charter for this filing first\.|Filing .+? as .+\.|Filing .+? on the line of filed mind \d+\.|Withdrawing filed revision \d+\.|Your claim is filed\.|The Registry is already working|The owned Registry computation is unavailable\.|You have no saved revision |.+? has no finished Registry rating\.|You own no filed mind \d+\.|No retained proving runs\.|Proving preparation queued\.|Cancellation recorded;|Proving run forgotten\.|Stickney teaching library: Standard Doctrine|Six free public pages\.|Each page reads this server's configured card\.|Current configured card, armed example:|\[inert\] fields are stored|To select in the lobby:|This page only reads teaching content|Use @mind/doctrine )",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static ParsedJourneyAndMindWorkshopDesk ParseJourneyAndMindWorkshopLines(IEnumerable<string> lines)
        {
            var desk = new ParsedJourneyAndMindWorkshopDesk();
            if (lines == null) return desk;

            var journeyMap = new Dictionary<string, ParsedCarrierJourneyRow>(StringComparer.Ordinal);
            var journeyOrder = new List<string>();
            var runMap = new Dictionary<string, ParsedMindProvingRun>(StringComparer.Ordinal);
            var runOrder = new List<string>();
            var doctrineMap = new Dictionary<string, ParsedMindDoctrineLesson>(StringComparer.OrdinalIgnoreCase);
            var doctrineOrder = new List<string>();
            int activeReportLinesRemaining = 0;
            bool inDoctrinePage = false;
            bool inDoctrineCard = false;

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
                        activeReportLinesRemaining = 0;
                        inDoctrinePage = false;
                        continue;
                    }
                    if (string.Equals(s, "No journey.", StringComparison.OrdinalIgnoreCase))
                    {
                        desk.JourneyDetail = null;
                        desk.LatestNotice = s;
                        activeReportLinesRemaining = 0;
                        inDoctrinePage = false;
                        continue;
                    }
                    if (string.Equals(s, "Carrier journeys:", StringComparison.OrdinalIgnoreCase))
                    {
                        journeyMap.Clear();
                        journeyOrder.Clear();
                        desk.JourneysEmpty = false;
                        activeReportLinesRemaining = 0;
                        inDoctrinePage = false;
                        continue;
                    }

                    var mJRow = RxJourneyListRow.Match(s);
                    if (mJRow.Success)
                    {
                        desk.JourneysEmpty = false;
                        activeReportLinesRemaining = 0;
                        inDoctrinePage = false;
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
                        activeReportLinesRemaining = 0;
                        inDoctrinePage = false;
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

                    if (string.Equals(s, "No authored minds.", StringComparison.OrdinalIgnoreCase))
                    {
                        desk.DraftNames.Clear();
                        desk.DraftsEmpty = true;
                        desk.LatestNotice = s;
                        activeReportLinesRemaining = 0;
                        inDoctrinePage = false;
                        continue;
                    }

                    var mInfo = RxMindInfo.Match(s);
                    if (mInfo.Success)
                    {
                        activeReportLinesRemaining = 0;
                        inDoctrinePage = false;
                        desk.DraftsEmpty = false;
                        string name = mInfo.Groups[1].Value.Trim();
                        int.TryParse(mInfo.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bytes);
                        int.TryParse(mInfo.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int edit);
                        int.TryParse(mInfo.Groups[6].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int named);
                        desk.DraftInfo = new ParsedMindDraftInfo
                        {
                            Name = name,
                            Bytes = bytes,
                            DeclaredClass = mInfo.Groups[3].Value.Trim(),
                            Edit = edit,
                            Revision = mInfo.Groups[5].Value.Trim(),
                            NamedVersions = named
                        };
                        if (!desk.DraftNames.Contains(name)) desk.DraftNames.Add(name);
                        continue;
                    }

                    var mCheck = RxMindCheckReport.Match(s);
                    if (mCheck.Success)
                    {
                        activeReportLinesRemaining = 0;
                        inDoctrinePage = false;
                        int.TryParse(mCheck.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ops);
                        int.TryParse(mCheck.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fees);
                        int.TryParse(mCheck.Groups[5].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int intents);
                        desk.CheckReports.Add(new ParsedMindCheckReport
                        {
                            Picture = mCheck.Groups[1].Value,
                            Armed = string.Equals(mCheck.Groups[2].Value, "armed", StringComparison.OrdinalIgnoreCase),
                            Ops = ops,
                            Fees = fees,
                            Intents = intents,
                            Fault = mCheck.Groups[6].Value.Trim()
                        });
                        continue;
                    }

                    var mResFile = RxMindReserveFile.Match(s);
                    if (mResFile.Success)
                    {
                        desk.PendingReserveFileCommand = mResFile.Groups[1].Value.Trim();
                        desk.LatestNotice = s;
                        continue;
                    }

                    if (Regex.IsMatch(s, @"^Filing .+? as .+\.$", RegexOptions.IgnoreCase))
                    {
                        desk.PendingReserveFileCommand = string.Empty;
                        desk.LatestNotice = s;
                        continue;
                    }

                    if (string.Equals(s, "No retained proving runs.", StringComparison.OrdinalIgnoreCase))
                    {
                        runMap.Clear();
                        runOrder.Clear();
                        desk.ProvingRunsEmpty = true;
                        desk.LatestNotice = s;
                        activeReportLinesRemaining = 0;
                        inDoctrinePage = false;
                        continue;
                    }

                    var mRun = RxMindProveRun.Match(s);
                    if (mRun.Success)
                    {
                        desk.ProvingRunsEmpty = false;
                        activeReportLinesRemaining = 0;
                        inDoctrinePage = false;
                        string id = mRun.Groups[1].Value;
                        string status = mRun.Groups[2].Value;
                        int.TryParse(mRun.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int games);
                        bool isComplete = string.Equals(status, "Complete", StringComparison.OrdinalIgnoreCase);
                        bool isTerminal = isComplete ||
                                          string.Equals(status, "Failed", StringComparison.OrdinalIgnoreCase) ||
                                          string.Equals(status, "Canceled", StringComparison.OrdinalIgnoreCase) ||
                                          string.Equals(status, "Cancelled", StringComparison.OrdinalIgnoreCase);
                        if (!runMap.ContainsKey(id)) runOrder.Add(id);
                        runMap[id] = new ParsedMindProvingRun
                        {
                            Id = id,
                            Status = status,
                            Games = games,
                            UnitMinutes = mRun.Groups[5].Value,
                            IsDetailed = mRun.Groups[4].Success && !string.IsNullOrEmpty(mRun.Groups[4].Value),
                            ProvingCommand = $"@mind/proving {id}",
                            ReportCommand = isComplete ? $"@mind/report {id}" : string.Empty,
                            CancelCommand = isTerminal ? string.Empty : $"@mind/cancel {id}",
                            ForgetCommand = $"@mind/forget {id}"
                        };
                        continue;
                    }

                    var mRepHead = RxMindReportHead.Match(s);
                    if (mRepHead.Success)
                    {
                        inDoctrinePage = false;
                        string runId = mRepHead.Groups[1].Value;
                        int.TryParse(mRepHead.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int page);
                        int.TryParse(mRepHead.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int total);
                        if (page < 1) page = 1;
                        if (total < 1) total = 1;
                        desk.ProvingReport = new ParsedMindProvingReport
                        {
                            RunId = runId,
                            Page = page,
                            TotalPages = total,
                            PrevCommand = page > 1 ? $"@mind/report {runId} {page - 1}" : string.Empty,
                            NextCommand = page < total ? $"@mind/report {runId} {page + 1}" : string.Empty
                        };
                        activeReportLinesRemaining = 15;
                        continue;
                    }

                    var mDocPage = RxMindDoctrinePageHead.Match(s);
                    if (mDocPage.Success)
                    {
                        activeReportLinesRemaining = 0;
                        inDoctrinePage = true;
                        inDoctrineCard = false;
                        desk.DoctrinePage = new ParsedMindDoctrinePage { Preset = mDocPage.Groups[1].Value };
                        continue;
                    }

                    if (string.Equals(s, "Stickney teaching library: Standard Doctrine", StringComparison.OrdinalIgnoreCase))
                    {
                        activeReportLinesRemaining = 0;
                        inDoctrinePage = false;
                        inDoctrineCard = false;
                        continue;
                    }

                    if (inDoctrinePage && desk.DoctrinePage != null)
                    {
                        if (s.StartsWith("This page only reads teaching content", StringComparison.OrdinalIgnoreCase))
                        {
                            inDoctrinePage = false;
                            inDoctrineCard = false;
                            continue;
                        }
                        if (s.StartsWith("Current configured card, armed example:", StringComparison.OrdinalIgnoreCase))
                        {
                            inDoctrineCard = true;
                            continue;
                        }
                        if (!inDoctrineCard && string.IsNullOrEmpty(desk.DoctrinePage.Summary))
                        {
                            desk.DoctrinePage.Summary = s;
                            continue;
                        }
                        if (!s.StartsWith("[inert] fields are stored", StringComparison.OrdinalIgnoreCase) &&
                            !s.StartsWith("To select in the lobby:", StringComparison.OrdinalIgnoreCase))
                        {
                            desk.DoctrinePage.CardLines.Add(s);
                        }
                        continue;
                    }

                    var mDocLesson = RxMindDoctrineLesson.Match(s);
                    if (mDocLesson.Success)
                    {
                        activeReportLinesRemaining = 0;
                        string preset = mDocLesson.Groups[1].Value;
                        if (!doctrineMap.ContainsKey(preset)) doctrineOrder.Add(preset);
                        doctrineMap[preset] = new ParsedMindDoctrineLesson
                        {
                            Preset = preset,
                            Summary = mDocLesson.Groups[2].Value.Trim(),
                            ReadCommand = $"@mind/doctrine {preset}"
                        };
                        continue;
                    }

                    if (activeReportLinesRemaining > 0 && desk.ProvingReport != null && !RxJourneyMindNotice.IsMatch(s))
                    {
                        desk.ProvingReport.Lines.Add(s);
                        activeReportLinesRemaining--;
                        continue;
                    }

                    if (RxJourneyMindNotice.IsMatch(s))
                    {
                        activeReportLinesRemaining = 0;
                        desk.LatestNotice = s;
                        continue;
                    }

                    if (RxMindListLine.IsMatch(s) && !Regex.IsMatch(s, @"^(?:Queued|Done|OK|Yes|No|None)$", RegexOptions.IgnoreCase))
                    {
                        string[] parts = s.Split(',');
                        var parsed = new List<string>();
                        for (int pi = 0; pi < parts.Length; pi++)
                        {
                            string item = parts[pi].Trim();
                            if (!string.IsNullOrEmpty(item)) parsed.Add(item);
                        }
                        if (parsed.Count > 0)
                        {
                            desk.DraftNames.Clear();
                            desk.DraftNames.AddRange(parsed);
                            desk.DraftsEmpty = false;
                        }
                    }
                }
            }

            for (int i = 0; i < journeyOrder.Count; i++) desk.Journeys.Add(journeyMap[journeyOrder[i]]);
            for (int i = 0; i < runOrder.Count; i++) desk.ProvingRuns.Add(runMap[runOrder[i]]);
            for (int i = 0; i < doctrineOrder.Count; i++) desk.DoctrineLessons.Add(doctrineMap[doctrineOrder[i]]);

            desk.HasData = desk.Journeys.Count > 0 ||
                           desk.JourneysEmpty ||
                           desk.JourneyDetail != null ||
                           desk.DraftNames.Count > 0 ||
                           desk.DraftsEmpty ||
                           desk.DraftInfo != null ||
                           desk.CheckReports.Count > 0 ||
                           !string.IsNullOrEmpty(desk.PendingReserveFileCommand) ||
                           desk.ProvingRuns.Count > 0 ||
                           desk.ProvingRunsEmpty ||
                           desk.ProvingReport != null ||
                           desk.DoctrineLessons.Count > 0 ||
                           desk.DoctrinePage != null ||
                           !string.IsNullOrEmpty(desk.LatestNotice);
            return desk;
        }

        // -------------------------------------------------------------------
        // Wave OO: Loss Recovery Loaner Program (@recovery/*) & Sensor Contacts / Traffic (+contacts, +contact, +order/report, @prop/envelopes)
        // -------------------------------------------------------------------

        public static string FormatRecoveryStatusCommand() => "@recovery/status";

        public static string FormatRecoveryApplyCommand(string tier = "")
        {
            string t = CleanSingleLineToken(tier, 48);
            if (string.IsNullOrEmpty(t) || Regex.IsMatch(t, @"[\s=]")) return "@recovery/apply";
            return $"@recovery/apply {t}";
        }

        public static string FormatRecoveryReturnCommand() => "@recovery/return";

        public static string FormatContactsListCommand() => "+contacts";

        public static string FormatContactInspectCommand(string contactIdPrefix)
        {
            string clean = (contactIdPrefix ?? string.Empty).Trim().ToLowerInvariant();
            return Regex.IsMatch(clean, @"^[0-9a-f]{4,32}$") ? $"+contact {clean}" : string.Empty;
        }

        public static string FormatOrderReportCommand(string recipient, string contactIdPrefix)
        {
            string rcpt = CleanSingleLineToken(recipient, 64);
            string cid = (contactIdPrefix ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(rcpt) || rcpt.IndexOf('=') >= 0 || !Regex.IsMatch(cid, @"^[0-9a-f]{4,32}$"))
                return string.Empty;
            return $"+order/report {rcpt}={cid}";
        }

        public static string FormatPropEnvelopesCommand(string subject = "me")
        {
            string subj = CleanSingleLineToken(string.IsNullOrWhiteSpace(subject) ? "me" : subject, 64);
            if (string.IsNullOrEmpty(subj) || subj.IndexOf('=') >= 0) return string.Empty;
            return $"@prop/envelopes {subj}";
        }

        private static readonly Regex RxRecoverySummary = new Regex(
            @"^Recovery:\s+(\d+)\s+waiting,\s+(\d+)\s+loaners out,\s+tiers\s+\[(.*?)\]\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxRecoveryAppQueued = new Regex(
            @"^You applied for\s+`([^`]+)`\s+and are\s+#(\d+)\s+in the queue\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxRecoveryAppState = new Regex(
            @"^Your application for\s+`([^`]+)`\s+is\s+(.+?)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxRecoveryActiveLoaner = new Regex(
            @"^You hold loaner\s+#(\d+)\s+on tier\s+`([^`]+)`,\s+leased under contract\s+#(\d+)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxRecoveryReturnedLast = new Regex(
            @"^Your last loaner\s+\(#(\d+)\)\s+was returned\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxRecoveryEligible = new Regex(
            @"^You are eligible\s+\((\d+)\s+accessible operational assets\)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxRecoveryCooldown = new Regex(
            @"^Your cooldown runs to IC second\s+(-?\d+)\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxRecoveryAppliedReceipt = new Regex(
            @"^Applied for a\s+`([^`]+)`\s+loaner;\s+you are\s+#(\d+)\s+in the queue\.",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxRecoveryReturnedReceipt = new Regex(
            @"^Loaner\s+#(\d+)\s+returned;\s+the lease is ended and its upkeep with it\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxSensorContactRow = new Regex(
            @"^([0-9a-f]{8,16})\s+gen\s+(\d+)\s+rev\s+(\d+)\s+(held|lost)\s+(\d+s|stale)\s+(\S+)\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxPropEnvelopeRow = new Regex(
            @"^#(\d+)\s+rev\s+(\d+)\s+([A-Za-z]+)(?:\s+hops\s+(\d+/\d+))?\s+age\s+(\d+s|stale)\s+from\s+(.+?)(?:\s{2,}""(.*)"")?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxPropOlderHidden = new Regex(
            @"^(\d+)\s+older record\(s\)\s+not shown\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxRecoveryContactsNotice = new Regex(
            @"^(?:Recovery is not enabled on this server\.|You have no application\.|That loss was recorded as an approved-operation loss|Tycho cover voided:|You already hold a recovery application|The recovery queue is full|You hold no loaner\.|Your outfitting stipend has not yet been covered|That lease could not be unwound yet|That loaner could not be returned\.|No such tier\.|This server declares no recovery tiers|You hold no contacts\.|\d+\s+contact\(s\):|No such contact\.|No such traffic\.|Propagation is not available on this server\.|Queued revision \d+ to .+ as envelope #\d+\.|Acknowledgement queued as envelope #\d+\.|You cannot send yourself an order\.|You still hold|You are still on cooldown|You already hold an active loaner|No covered loss)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static ParsedRecoveryAndContactsDesk ParseRecoveryAndContactsLines(IEnumerable<string> lines)
        {
            var desk = new ParsedRecoveryAndContactsDesk();
            if (lines == null) return desk;

            var contactMap = new Dictionary<string, ParsedSensorContactRow>(StringComparer.OrdinalIgnoreCase);
            var contactOrder = new List<string>();
            var envMap = new Dictionary<string, ParsedPropEnvelopeRow>(StringComparer.Ordinal);
            var envOrder = new List<string>();

            foreach (string rawLine in lines)
            {
                if (string.IsNullOrWhiteSpace(rawLine)) continue;
                string stripped = TacSimEconomyPanels.StripRichTags(rawLine);
                string[] sublines = stripped.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int si = 0; si < sublines.Length; si++)
                {
                    string s = sublines[si].Trim();
                    if (string.IsNullOrEmpty(s)) continue;

                    var mSum = RxRecoverySummary.Match(s);
                    if (mSum.Success)
                    {
                        int.TryParse(mSum.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int w);
                        int.TryParse(mSum.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int l);
                        desk.WaitingCount = w;
                        desk.LoanersOut = l;
                        desk.Tiers.Clear();
                        string[] parts = mSum.Groups[3].Value.Split(',');
                        for (int pi = 0; pi < parts.Length; pi++)
                        {
                            string t = parts[pi].Trim();
                            if (!string.IsNullOrEmpty(t)) desk.Tiers.Add(t);
                        }
                        desk.LossCovered = false;
                        desk.CoverVoided = false;
                        desk.CooldownUntilIc = string.Empty;
                        continue;
                    }

                    var mAppQ = RxRecoveryAppQueued.Match(s);
                    if (mAppQ.Success)
                    {
                        desk.ApplicationTier = mAppQ.Groups[1].Value.Trim();
                        int.TryParse(mAppQ.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pos);
                        desk.QueuePosition = pos;
                        desk.ApplicationState = "queued";
                        continue;
                    }

                    var mAppS = RxRecoveryAppState.Match(s);
                    if (mAppS.Success)
                    {
                        desk.ApplicationTier = mAppS.Groups[1].Value.Trim();
                        desk.ApplicationState = mAppS.Groups[2].Value.Trim();
                        desk.QueuePosition = null;
                        continue;
                    }

                    if (string.Equals(s, "You have no application.", StringComparison.OrdinalIgnoreCase))
                    {
                        desk.ApplicationTier = string.Empty;
                        desk.ApplicationState = "none";
                        desk.QueuePosition = null;
                        continue;
                    }

                    var mLoan = RxRecoveryActiveLoaner.Match(s);
                    if (mLoan.Success)
                    {
                        string lid = mLoan.Groups[1].Value;
                        string cid = mLoan.Groups[3].Value;
                        desk.ActiveLoaner = new ParsedRecoveryLoaner
                        {
                            LoanerId = lid,
                            Tier = mLoan.Groups[2].Value.Trim(),
                            ContractId = cid,
                            ReturnCommand = "@recovery/return",
                            ContractShowCommand = $"@contract/show {cid}"
                        };
                        continue;
                    }

                    var mLast = RxRecoveryReturnedLast.Match(s);
                    if (mLast.Success)
                    {
                        desk.LastReturnedLoanerId = mLast.Groups[1].Value;
                        desk.ActiveLoaner = null;
                        continue;
                    }

                    if (s.StartsWith("That loss was recorded as an approved-operation loss", StringComparison.OrdinalIgnoreCase))
                    {
                        desk.LossCovered = true;
                        continue;
                    }

                    if (s.StartsWith("Tycho cover voided:", StringComparison.OrdinalIgnoreCase))
                    {
                        desk.CoverVoided = true;
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mElig = RxRecoveryEligible.Match(s);
                    if (mElig.Success)
                    {
                        desk.Eligible = true;
                        int.TryParse(mElig.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int assets);
                        desk.AccessibleAssets = assets;
                        desk.EligibilityText = s;
                        continue;
                    }

                    var mCd = RxRecoveryCooldown.Match(s);
                    if (mCd.Success)
                    {
                        desk.CooldownUntilIc = mCd.Groups[1].Value;
                        continue;
                    }

                    var mAppRec = RxRecoveryAppliedReceipt.Match(s);
                    if (mAppRec.Success)
                    {
                        desk.ApplicationTier = mAppRec.Groups[1].Value.Trim();
                        int.TryParse(mAppRec.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pos);
                        desk.QueuePosition = pos;
                        desk.ApplicationState = "queued";
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mRetRec = RxRecoveryReturnedReceipt.Match(s);
                    if (mRetRec.Success)
                    {
                        desk.LastReturnedLoanerId = mRetRec.Groups[1].Value;
                        desk.ActiveLoaner = null;
                        desk.LatestNotice = s;
                        continue;
                    }

                    if (string.Equals(s, "You hold no contacts.", StringComparison.OrdinalIgnoreCase))
                    {
                        contactMap.Clear();
                        contactOrder.Clear();
                        desk.ContactsEmpty = true;
                        desk.LatestNotice = s;
                        continue;
                    }

                    if (Regex.IsMatch(s, @"^\d+\s+contact\(s\):$", RegexOptions.IgnoreCase))
                    {
                        contactMap.Clear();
                        contactOrder.Clear();
                        desk.ContactsEmpty = false;
                        continue;
                    }

                    var mCt = RxSensorContactRow.Match(s);
                    if (mCt.Success)
                    {
                        desk.ContactsEmpty = false;
                        string id = mCt.Groups[1].Value.ToLowerInvariant();
                        int.TryParse(mCt.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int gen);
                        int.TryParse(mCt.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rev);
                        if (!contactMap.ContainsKey(id)) contactOrder.Add(id);
                        contactMap[id] = new ParsedSensorContactRow
                        {
                            Id = id,
                            Generation = gen,
                            Revision = rev,
                            State = string.Equals(mCt.Groups[4].Value, "held", StringComparison.OrdinalIgnoreCase) ? "held" : "lost",
                            Age = mCt.Groups[5].Value,
                            Band = mCt.Groups[6].Value,
                            Source = mCt.Groups[7].Value.Trim(),
                            InspectCommand = $"+contact {id}"
                        };
                        continue;
                    }

                    if (string.Equals(s, "No such traffic.", StringComparison.OrdinalIgnoreCase))
                    {
                        envMap.Clear();
                        envOrder.Clear();
                        desk.EnvelopesEmpty = true;
                        desk.OlderEnvelopesHidden = 0;
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mEnv = RxPropEnvelopeRow.Match(s);
                    if (mEnv.Success)
                    {
                        desk.EnvelopesEmpty = false;
                        string id = mEnv.Groups[1].Value;
                        string state = mEnv.Groups[3].Value;
                        int.TryParse(mEnv.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rev);
                        if (!envMap.ContainsKey(id)) envOrder.Add(id);
                        envMap[id] = new ParsedPropEnvelopeRow
                        {
                            Id = id,
                            Revision = rev,
                            State = state,
                            HopsText = mEnv.Groups[4].Success ? mEnv.Groups[4].Value : string.Empty,
                            Age = mEnv.Groups[5].Value,
                            From = mEnv.Groups[6].Value.Trim(),
                            Payload = mEnv.Groups[7].Success ? mEnv.Groups[7].Value : string.Empty,
                            AckCommand = string.Equals(state, "Delivered", StringComparison.OrdinalIgnoreCase) ? $"+orders/ack {id}" : string.Empty
                        };
                        continue;
                    }

                    var mOld = RxPropOlderHidden.Match(s);
                    if (mOld.Success)
                    {
                        int.TryParse(mOld.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hidden);
                        desk.OlderEnvelopesHidden = hidden;
                        continue;
                    }

                    if (RxRecoveryContactsNotice.IsMatch(s))
                    {
                        if (Regex.IsMatch(s, @"^(?:You still hold|You are still on cooldown|You already hold an active loaner|No covered loss)", RegexOptions.IgnoreCase))
                        {
                            desk.Eligible = false;
                            desk.EligibilityText = s;
                        }
                        desk.LatestNotice = s;
                    }
                }
            }

            for (int i = 0; i < contactOrder.Count; i++) desk.Contacts.Add(contactMap[contactOrder[i]]);
            for (int i = 0; i < envOrder.Count; i++) desk.Envelopes.Add(envMap[envOrder[i]]);

            desk.HasData = desk.WaitingCount.HasValue ||
                           !string.IsNullOrEmpty(desk.ApplicationState) ||
                           desk.ActiveLoaner != null ||
                           !string.IsNullOrEmpty(desk.LastReturnedLoanerId) ||
                           !string.IsNullOrEmpty(desk.EligibilityText) ||
                           !string.IsNullOrEmpty(desk.CooldownUntilIc) ||
                           desk.Contacts.Count > 0 ||
                           desk.ContactsEmpty ||
                           desk.Envelopes.Count > 0 ||
                           desk.EnvelopesEmpty ||
                           !string.IsNullOrEmpty(desk.LatestNotice);
            return desk;
        }

        // -------------------------------------------------------------------
        // Wave OP: Fleet Order of Battle (@formation/*, @force/*) & Declared Operations (@op/*)
        // -------------------------------------------------------------------

        public static readonly string[] OperationTermFields = new[]
        {
            "objective", "objective.kind", "target", "targets",
            "stake.front", "stake.outcome", "stakes",
            "bond", "bond.forfeit", "side", "sides",
            "defender", "defenders", "visibility", "notice", "window"
        };

        private static string NormalizeFormationId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim().ToLowerInvariant();
            if (s.StartsWith("fm", StringComparison.Ordinal)) s = s.Substring(2);
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            return Regex.IsMatch(s, @"^[1-9]\d*$") ? $"fm{s}" : string.Empty;
        }

        private static string NormalizeOperationId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim().ToLowerInvariant();
            if (s.StartsWith("op", StringComparison.Ordinal)) s = s.Substring(2);
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            return Regex.IsMatch(s, @"^[1-9]\d*$") ? $"op{s}" : string.Empty;
        }

        public static string FormatFormationListCommand() => "@formation/list";

        public static string FormatFormationShowCommand(string formationId)
        {
            string fm = NormalizeFormationId(formationId);
            return string.IsNullOrEmpty(fm) ? string.Empty : $"@formation/show {fm}";
        }

        public static string FormatForceCreateCommand(string kind, string scopeId)
        {
            string k = CleanSingleLineToken(kind, 48);
            string sc = CleanPositiveIntStr(scopeId);
            if (string.IsNullOrEmpty(k) || string.IsNullOrEmpty(sc) || Regex.IsMatch(k, @"[\s=]")) return string.Empty;
            return $"@force/create {k}={sc}";
        }

        public static string FormatForceAttachCommand(string childFormationId, string parentFormationId)
        {
            string child = NormalizeFormationId(childFormationId);
            string parent = NormalizeFormationId(parentFormationId);
            if (string.IsNullOrEmpty(child) || string.IsNullOrEmpty(parent) || string.Equals(child, parent, StringComparison.Ordinal))
                return string.Empty;
            return $"@force/attach {child}={parent}";
        }

        public static string FormatForceDetachCommand(string formationId)
        {
            string fm = NormalizeFormationId(formationId);
            return string.IsNullOrEmpty(fm) ? string.Empty : $"@force/detach {fm}";
        }

        public static string FormatForceAssignCommand(string formationId, string unitId, bool remove = false)
        {
            string fm = NormalizeFormationId(formationId);
            string u = CleanPositiveIntStr(unitId);
            if (string.IsNullOrEmpty(fm) || string.IsNullOrEmpty(u)) return string.Empty;
            return remove ? $"@force/assign {fm}=-#{u}" : $"@force/assign {fm}=#{u}";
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

        public static string FormatOpJoinCommand(string opId, string unitOrFormation)
        {
            string op = NormalizeOperationId(opId);
            string raw = (unitOrFormation ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(op) || string.IsNullOrEmpty(raw)) return string.Empty;
            if (Regex.IsMatch(raw, @"^fm[1-9]\d*$", RegexOptions.IgnoreCase))
                return $"@op/join {op}={raw.ToLowerInvariant()}";
            string u = CleanPositiveIntStr(raw);
            return string.IsNullOrEmpty(u) ? string.Empty : $"@op/join {op}=#{u}";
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

        private static readonly Regex RxFormationShowRow = new Regex(
            @"^Formation\s+(fm\d+):\s+([^\s,]+)\s+in scope\s+(\d+),\s+(\d+)\s+member\(s\)(?:,\s+parent\s+(fm\d+|none))?\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxFormationQualRow = new Regex(
            @"^(creation|doctrine|operation):\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxFormationCreated = new Regex(
            @"^Formation\s+(fm\d+)\s+created as a\s+([^\s.(]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxFormationMutation = new Regex(
            @"^Formation\s+(fm\d+)(?:\s+(?:attached|detached)|:\s+#\d+\s+(?:assigned|released))\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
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
            @"^(?:No formations exist\.|No such formation\.|No such formation kind is authored here\.|No operations are declared\.|No such operation\.|Operation op\d+:\s+.+\.|Operation op\d+ activated;|Operation op\d+ is resolving as |Notice runs from now:|Those terms froze when the operation was activated|That operation is already activated\.|That operation is already resolved\.|That operation has not been activated yet|That operation is no longer taking units\.|That account cannot fund the bond|That unit is not committed to it\.|#\d+ is already committed|Cannot assign an operational hull while its owner holds a live recovery loaner|A wrecked or quarantined unit cannot be assigned|A formation can only attach to a parent|A formation cannot be its own parent\.|That attachment would make a cycle\.|That tree is already \d+ deep\.|Permission denied\.)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static ParsedCampaignForcesAndOpsDesk ParseCampaignForcesAndOpsLines(IEnumerable<string> lines)
        {
            var desk = new ParsedCampaignForcesAndOpsDesk();
            if (lines == null) return desk;

            var fmMap = new Dictionary<string, ParsedFormationRow>(StringComparer.OrdinalIgnoreCase);
            var fmOrder = new List<string>();
            ParsedFormationRow activeFm = null;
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

                    if (string.Equals(s, "No formations exist.", StringComparison.OrdinalIgnoreCase))
                    {
                        fmMap.Clear();
                        fmOrder.Clear();
                        desk.FormationsEmpty = true;
                        activeFm = null;
                        desk.LatestNotice = s;
                        continue;
                    }
                    if (string.Equals(s, "No operations are declared.", StringComparison.OrdinalIgnoreCase))
                    {
                        opMap.Clear();
                        opOrder.Clear();
                        desk.OperationsEmpty = true;
                        activeOp = null;
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mFm = RxFormationShowRow.Match(s);
                    if (mFm.Success)
                    {
                        desk.FormationsEmpty = false;
                        activeOp = null;
                        string id = mFm.Groups[1].Value.ToLowerInvariant();
                        int.TryParse(mFm.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int members);
                        bool hasParentField = mFm.Groups[5].Success && !string.IsNullOrEmpty(mFm.Groups[5].Value);
                        string parentId = hasParentField && !string.Equals(mFm.Groups[5].Value, "none", StringComparison.OrdinalIgnoreCase)
                            ? mFm.Groups[5].Value.ToLowerInvariant()
                            : string.Empty;
                        fmMap.TryGetValue(id, out var existing);
                        if (existing == null) fmOrder.Add(id);
                        string resolvedParent = hasParentField ? parentId : (existing != null ? existing.ParentId : string.Empty);
                        var row = new ParsedFormationRow
                        {
                            Id = id,
                            Kind = mFm.Groups[2].Value,
                            ScopeId = mFm.Groups[3].Value,
                            MemberCount = members,
                            ParentId = resolvedParent,
                            ShowCommand = $"@formation/show {id}",
                            DetachCommand = !string.IsNullOrEmpty(resolvedParent) ? $"@force/detach {id}" : string.Empty
                        };
                        if (!hasParentField && existing != null)
                            row.Qualifications.AddRange(existing.Qualifications);
                        fmMap[id] = row;
                        activeFm = row;
                        continue;
                    }

                    var mQual = RxFormationQualRow.Match(s);
                    if (mQual.Success && activeFm != null)
                    {
                        activeFm.Qualifications.Add(new ParsedFormationQualification
                        {
                            Scope = mQual.Groups[1].Value.ToLowerInvariant(),
                            Status = mQual.Groups[2].Value.Trim()
                        });
                        continue;
                    }

                    var mFmCr = RxFormationCreated.Match(s);
                    if (mFmCr.Success)
                    {
                        desk.LatestCreatedFormationId = mFmCr.Groups[1].Value.ToLowerInvariant();
                        desk.LatestNotice = s;
                        continue;
                    }

                    if (RxFormationMutation.IsMatch(s))
                    {
                        desk.LatestNotice = s;
                        continue;
                    }

                    var mOpHead = RxOpHeadRow.Match(s);
                    if (mOpHead.Success)
                    {
                        desk.OperationsEmpty = false;
                        activeFm = null;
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

            for (int i = 0; i < fmOrder.Count; i++) desk.Formations.Add(fmMap[fmOrder[i]]);
            for (int i = 0; i < opOrder.Count; i++) desk.Operations.Add(opMap[opOrder[i]]);

            desk.HasData = desk.Formations.Count > 0 ||
                           desk.FormationsEmpty ||
                           desk.Operations.Count > 0 ||
                           desk.OperationsEmpty ||
                           !string.IsNullOrEmpty(desk.LatestCreatedFormationId) ||
                           !string.IsNullOrEmpty(desk.LatestDeclaredOpId) ||
                           !string.IsNullOrEmpty(desk.LatestNotice);
            return desk;
        }

        // -------------------------------------------------------------------
        // Wave OQ: Live Refining Profit Analyzer ("Smelt vs Sell Raw"),
        //          Corridor Hazard-Adjusted Trade Advisor, & Bay Triage Presets
        // -------------------------------------------------------------------

        public static readonly RefiningChainDef[] RefiningChains = new[]
        {
            new RefiningChainDef("metals", "Metal ore milling", new[] { ("metal_ore", 10) }, "metals", 4, 2),
            new RefiningChainDef("volatiles", "Ice ore milling", new[] { ("ice_ore", 20) }, "volatiles", 8, 2),
            new RefiningChainDef("carbon_feedstock", "Carbon feedstock pressing", new[] { ("carbon_ore", 5) }, "carbon_feedstock", 4, 4),
            new RefiningChainDef("structural_alloys", "Alloy refining", new[] { ("metals", 5) }, "structural_alloys", 4, 9),
            new RefiningChainDef("fittings", "Fittings batch", new[] { ("structural_alloys", 5), ("carbon_ore", 1) }, "industrial_parts", 5, 6)
        };

        private static readonly HashSet<string> CorridorVenueWordSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ceres", "stickney", "luna", "deimos", "titan",
            "commons", "kerwan", "ahuna", "juling", "occator",
            "rheasilvia", "urvara", "isidis"
        };

        private static readonly Dictionary<string, string> ShippedCorridorHazardHints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ceres_stickney", "hazard 4 / interdict 3" },
            { "ceres_stickney_direct", "direct" },
            { "stickney_ceres", "2 legs" },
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

        private static Dictionary<string, int> CollectStowedQuantities(TacSimTradeAndShipState trade)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade == null) return map;
            void AddLots(IReadOnlyList<HoldCargoLot> lots)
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
            AddLots(trade.CargoLots);
            AddLots(trade.SupplyLots);
            if (trade.PortLockerOpen) AddLots(trade.PortLockerItems);
            return map;
        }

        private static bool TryBestBidQuoteForGood(TacSimTradeAndShipState trade, string goodSlug, out long unitMinor, out string portName)
        {
            unitMinor = 0L;
            portName = !string.IsNullOrEmpty(trade?.ShipDockedPort) ? trade.ShipDockedPort : (!string.IsNullOrEmpty(trade?.ActiveVenue) ? trade.ActiveVenue : "Local");
            if (trade == null) return false;
            string target = NormalizeGoodSlug(goodSlug);
            if (trade.Listings != null)
            {
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var row = trade.Listings[i];
                    if (row == null || !row.IsWantedBid || !row.IsFunded) continue;
                    if (NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName) != target) continue;
                    if (row.UnitPriceMinor > unitMinor)
                    {
                        unitMinor = row.UnitPriceMinor;
                        portName = !string.IsNullOrEmpty(trade.ShipDockedPort) ? trade.ShipDockedPort : "Local";
                    }
                }
            }
            if (trade.BulletinByGood != null)
            {
                foreach (var kv in trade.BulletinByGood)
                {
                    if (NormalizeGoodSlug(kv.Key) != target || kv.Value == null) continue;
                    for (int i = 0; i < kv.Value.Count; i++)
                    {
                        var q = kv.Value[i];
                        if (q != null && q.BestBidMinor.HasValue && q.BestBidMinor.Value > unitMinor)
                        {
                            unitMinor = q.BestBidMinor.Value;
                            portName = !string.IsNullOrEmpty(q.PortName) ? q.PortName : (!string.IsNullOrEmpty(q.PortId) ? q.PortId : q.Venue);
                        }
                    }
                }
            }
            return unitMinor > 0L;
        }

        private static long? LowestLocalAskForGood(TacSimTradeAndShipState trade, string goodSlug)
        {
            if (trade == null) return null;
            string target = NormalizeGoodSlug(goodSlug);
            long lowest = long.MaxValue;
            if (trade.Listings != null)
            {
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var row = trade.Listings[i];
                    if (row == null || row.IsWantedBid || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                    if (NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName) != target) continue;
                    if (row.UnitPriceMinor < lowest) lowest = row.UnitPriceMinor;
                }
            }
            if (trade.BulletinByGood != null)
            {
                foreach (var kv in trade.BulletinByGood)
                {
                    if (NormalizeGoodSlug(kv.Key) != target || kv.Value == null) continue;
                    for (int i = 0; i < kv.Value.Count; i++)
                    {
                        var q = kv.Value[i];
                        if (q != null && q.IsCurrentPort && q.BestAskMinor.HasValue && q.BestAskMinor.Value > 0L && q.BestAskMinor.Value < lowest)
                            lowest = q.BestAskMinor.Value;
                    }
                }
            }
            return lowest < long.MaxValue ? (long?)lowest : null;
        }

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

                    if (TryBestBidQuoteForGood(trade, g, out long rawBidUnit, out _))
                        sellRawTotal += rawBidUnit * req;
                    else
                        hasAllRawBids = false;

                    long? askUnit = LowestLocalAskForGood(trade, g);
                    if (askUnit.HasValue)
                        buyInputTotal += askUnit.Value * req;
                    else
                        hasAllAsks = false;
                }
                if (stowedBatches == int.MaxValue) stowedBatches = 0;

                long? outputValue = null;
                string bestOutPort = string.Empty;
                if (TryBestBidQuoteForGood(trade, chain.OutputGood, out long outBidUnit, out string outPort))
                {
                    outputValue = outBidUnit * chain.OutputQty;
                    bestOutPort = outPort;
                }

                long? sellRaw = hasAllRawBids ? (long?)sellRawTotal : null;
                long? buyInput = hasAllAsks ? (long?)buyInputTotal : null;
                long? smeltDelta = (outputValue.HasValue && sellRaw.HasValue) ? (long?)(outputValue.Value - sellRaw.Value) : null;
                long? buyDelta = (outputValue.HasValue && buyInput.HasValue) ? (long?)(outputValue.Value - buyInput.Value) : null;
                long? perWu = smeltDelta.HasValue ? (long?)Math.Round((double)smeltDelta.Value / Math.Max(1, chain.WorkUnits)) : null;

                string verdict = "no_quote";
                if (smeltDelta.HasValue) verdict = smeltDelta.Value > 0L ? "smelt" : "sell_raw";
                else if (buyDelta.HasValue) verdict = buyDelta.Value > 0L ? "smelt" : "sell_raw";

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
                    QuoteCommand = $"+works/quote {chain.Id} {recBatches}",
                    OrderCommand = $"+works/order {chain.Id} {recBatches}"
                });
            }

            rows.Sort((a, b) =>
            {
                int aReady = (a.StowedBatches > 0 && a.Verdict == "smelt") ? 1 : 0;
                int bReady = (b.StowedBatches > 0 && b.Verdict == "smelt") ? 1 : 0;
                if (aReady != bReady) return bReady.CompareTo(aReady);
                long aDelta = a.SmeltVsRawDeltaMinor ?? a.BuyAndSmeltDeltaMinor ?? long.MinValue;
                long bDelta = b.SmeltVsRawDeltaMinor ?? b.BuyAndSmeltDeltaMinor ?? long.MinValue;
                return bDelta.CompareTo(aDelta);
            });
            return rows;
        }

        private static readonly Regex RxBayFlightCritical = new Regex(
            @"\b(?:hull|chassis|frame|drive|thruster|engine|plant|reactor|power|fuel|propellant|cockpit|bridge|helm|leg|track|wheel|rotor|life|armor|structure)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxBayCombatReady = new Regex(
            @"\b(?:gun|cannon|autocannon|laser|beam|missile|rack|torp|pdc|mount|turret|weapon|ammo|mag|round|sensor|radar|sight|thermal|visual|ecm|eccm|core)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static long ParseBayQuoteCreditsMinor(string costText)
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

        public static int ParseBayQuoteMinutes(string hoursText)
        {
            if (string.IsNullOrWhiteSpace(hoursText)) return 0;
            string s = hoursText.Trim().ToLowerInvariant();
            var m = Regex.Match(s, @"(\d+)\s*h\s*(\d{1,2})");
            if (m.Success &&
                int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) &&
                int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mm))
                return h * 60 + mm;
            var hOnly = Regex.Match(s, @"(\d+)\s*h");
            if (hOnly.Success && int.TryParse(hOnly.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int h2))
                return h2 * 60;
            return 0;
        }

        private static string FormatBayMinutes(int mins)
        {
            int m = Math.Max(0, mins);
            return $"{m / 60}h{(m % 60):00}";
        }

        private static BayTriageBucketSummary SummarizeBayBucket(
            string kind,
            string label,
            List<ParsedBayQuotedJob> jobs,
            string hullRef,
            long creditsMinor)
        {
            var summary = new BayTriageBucketSummary { Kind = kind, Label = label, JobCount = jobs.Count };
            long costMinor = 0L;
            int mins = 0;
            int missing = 0;
            for (int i = 0; i < jobs.Count; i++)
            {
                var job = jobs[i];
                if (!summary.Tokens.Exists(t => string.Equals(t, job.OrderToken, StringComparison.OrdinalIgnoreCase)))
                    summary.Tokens.Add(job.OrderToken);
                costMinor += ParseBayQuoteCreditsMinor(job.CostText);
                if (!string.IsNullOrEmpty(job.StorePartCostText))
                    costMinor += ParseBayQuoteCreditsMinor(job.StorePartCostText);
                if (!string.IsNullOrEmpty(job.StorePartUnavailable))
                    missing++;
                mins += ParseBayQuoteMinutes(job.HoursText);
            }
            long safeCredits = Math.Max(0L, creditsMinor);
            long shortfall = Math.Max(0L, costMinor - safeCredits);
            summary.EstimatedCostMinor = costMinor;
            summary.EstimatedCostText = FormatMinorCreditsCompact(costMinor);
            summary.EstimatedMinutes = mins;
            summary.EstimatedTimeText = FormatBayMinutes(mins);
            summary.MissingStorePartsCount = missing;
            summary.Affordable = shortfall == 0L;
            summary.ShortfallMinor = shortfall;
            summary.OrderCommand = (!string.IsNullOrEmpty(hullRef) && summary.Tokens.Count > 0)
                ? BuildBaySelectiveOrderCommand(hullRef, summary.Tokens)
                : string.Empty;
            return summary;
        }

        public static BayTriagePlan BuildBayTriagePlan(
            ParsedBayReport bay,
            long creditsMinor,
            IReadOnlyList<string> selectedTokens = null,
            string fallbackHullRef = "")
        {
            string hullRef = (bay != null && !string.IsNullOrEmpty(bay.HullRef)) ? bay.HullRef : (fallbackHullRef ?? string.Empty);
            var jobs = (bay != null && bay.QuotedJobs != null) ? bay.QuotedJobs : new List<ParsedBayQuotedJob>();
            var flightJobs = new List<ParsedBayQuotedJob>();
            var combatJobs = new List<ParsedBayQuotedJob>();
            var selSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (selectedTokens != null)
            {
                for (int i = 0; i < selectedTokens.Count; i++)
                    if (!string.IsNullOrWhiteSpace(selectedTokens[i])) selSet.Add(selectedTokens[i].Trim());
            }
            var selectedJobs = new List<ParsedBayQuotedJob>();

            for (int i = 0; i < jobs.Count; i++)
            {
                var j = jobs[i];
                string k = (j.Kind ?? string.Empty).ToLowerInvariant();
                string hay = $"{j.Target} {j.Description}";
                if (k == "rebuild" || k == "armor" || RxBayFlightCritical.IsMatch(hay))
                    flightJobs.Add(j);
                if (k == "unjam" || k == "rearm" || k == "recharge" || RxBayCombatReady.IsMatch(hay))
                    combatJobs.Add(j);
                if (selSet.Contains(j.OrderToken))
                    selectedJobs.Add(j);
            }

            return new BayTriagePlan
            {
                HullRef = hullRef,
                FlightReady = SummarizeBayBucket("flight_ready", "Flight-Ready", flightJobs, hullRef, creditsMinor),
                CombatReady = SummarizeBayBucket("combat_ready", "Combat-Ready", combatJobs, hullRef, creditsMinor),
                FullOverhaul = SummarizeBayBucket("full_overhaul", "All Work", jobs, hullRef, creditsMinor),
                Selected = SummarizeBayBucket("selected", "Selected", selectedJobs, hullRef, creditsMinor)
            };
        }

        private static string NormalizeCorridorHubId(string raw)
        {
            string s = (raw ?? string.Empty).Trim().ToLowerInvariant();
            if (s.Contains("ceres") || s.Contains("freeport")) return "ceres";
            if (s.Contains("stickney") || s.Contains("phobos")) return "stickney";
            if (s.Contains("luna") || s.Contains("aitken")) return "luna";
            if (s.Contains("deimos") || s.Contains("voltaire")) return "deimos";
            if (s.Contains("titan") || s.Contains("ligeia")) return "titan";
            if (s.Contains("kirkwood")) return "kirkwood";
            if (s.Contains("isidis")) return "isidis";
            return Regex.Replace(s, @"[^a-z0-9_]", string.Empty);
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
            string originPort = !string.IsNullOrEmpty(trade.ShipDockedPort) ? trade.ShipDockedPort : (!string.IsNullOrEmpty(trade.ActiveVenue) ? trade.ActiveVenue : "Current Port");
            long creditsMinor = Math.Max(0L, trade.CreditsMinor);
            int freeTonnes = Math.Max(1, Math.Max(0, trade.HoldMassLimitTonnes - trade.HoldMassTonnes));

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
                    int affordableQty = creditsMinor > 0L ? (int)Math.Min(int.MaxValue, creditsMinor / ask.AskMinor) : ask.Qty;
                    int remoteCap = q.BidQuantity > 0 ? q.BidQuantity : ask.Qty;
                    int recQty = Math.Max(1, Math.Min(Math.Min(ask.Qty, remoteCap), Math.Min(freeTonnes, Math.Max(1, affordableQty))));
                    long tripProfit = unitMargin * recQty;
                    int roiPct = (int)Math.Round((unitMargin * 100.0) / Math.Max(1L, ask.AskMinor));
                    var risk = ResolveCorridorRisk(originHub, destHub);
                    bool validVenue = CorridorVenueWordSet.Contains(destHub);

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
                        PlotRouteCommand = validVenue ? $"+ship/plan {destHub}" : string.Empty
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

        public static readonly IReadOnlyDictionary<string, int> GoodPackedVolumeLitersPerTonne =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                { "metal_ore", 500 },
                { "ice_ore", 1000 },
                { "carbon_ore", 1200 },
                { "strategic_ore", 600 },
                { "metals", 400 },
                { "volatiles", 1400 },
                { "structural_alloys", 300 },
                { "industrial_parts", 2300 },
                { "carbon_feedstock", 600 },
                { "instrument_boards", 2550 },
                { "propellant", 1000 }
            };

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

        private static readonly OrePipelineSpec[] OrePipelineSpecs =
        {
            new OrePipelineSpec(
                "metal_ore_chain",
                "Metal Ore -> Concentrate -> Structural Alloys",
                "metal_ore",
                50,
                new OrePipelineStageSpec("metals", "Metal ore milling", 10, "metals", 4, 2),
                new OrePipelineStageSpec("structural_alloys", "Alloy refining", 5, "structural_alloys", 4, 9)),
            new OrePipelineSpec(
                "ice_ore_chain",
                "Ice Ore -> Volatiles",
                "ice_ore",
                20,
                new OrePipelineStageSpec("volatiles", "Ice ore milling", 20, "volatiles", 8, 2)),
            new OrePipelineSpec(
                "carbon_ore_chain",
                "Carbon Ore -> Pressed Carbon Feedstock",
                "carbon_ore",
                10,
                new OrePipelineStageSpec("carbon_feedstock", "Carbon feedstock pressing", 5, "carbon_feedstock", 4, 4)),
            new OrePipelineSpec(
                "metals_fittings_chain",
                "Refined Metals -> Structural Alloys -> Yard Fittings",
                "metals",
                25,
                new OrePipelineStageSpec("structural_alloys", "Alloy refining", 5, "structural_alloys", 4, 9),
                new OrePipelineStageSpec("fittings", "Fittings batch", 5, "industrial_parts", 5, 6, "carbon_ore", 1))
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

                bool hasRawBid = TryBestBidQuoteForGood(trade, spec.SourceGood, out long rawBidUnit, out _);
                bool hasS1Bid = TryBestBidQuoteForGood(trade, spec.Stage1.OutGood, out long s1OutBidUnit, out _);

                long? sellRaw = hasRawBid ? (long?)(rawBidUnit * evaluatedQty) : null;
                long? s1Value = (hasS1Bid && (s1Remainder == 0 || hasRawBid))
                    ? (long?)(s1OutBidUnit * s1OutQty + (hasRawBid ? rawBidUnit * s1Remainder : 0L))
                    : null;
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
                            long? auxAsk = LowestLocalAskForGood(trade, spec.Stage2.AuxGood);
                            if (auxAsk.HasValue)
                                auxCost = auxAsk.Value * auxNeeded;
                            else if (TryBestBidQuoteForGood(trade, spec.Stage2.AuxGood, out long auxBid, out _))
                                auxCost = auxBid * auxNeeded;
                            else
                                auxPriceKnown = false;
                        }

                        bool hasS2Bid = TryBestBidQuoteForGood(trade, spec.Stage2.OutGood, out long s2OutBidUnit, out _);
                        if (hasS2Bid && auxPriceKnown && (s2LeftoverS1 == 0 || hasS1Bid) && (s1Remainder == 0 || hasRawBid))
                        {
                            s2Value = s2OutBidUnit * s2OutQty
                                      + (hasS1Bid ? s1OutBidUnit * s2LeftoverS1 : 0L)
                                      + (hasRawBid ? rawBidUnit * s1Remainder : 0L)
                                      - auxCost;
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
                    ? "Stage 2 Chain"
                    : bestStage == "stage1"
                        ? "Stage 1 Smelt"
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
                    Stage1OrderCommand = $"+works/order {spec.Stage1.RecipeId} {s1Batches}",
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
                    : (safeBatches > 1 ? $"+works/quote {recipe.Id} {safeBatches}" : $"+works/quote {recipe.Id}"),
                OrderRecipeCommand = recipe.IsYard
                    ? $"+yard/order {recipe.Id}"
                    : (safeBatches > 1 ? $"+works/order {recipe.Id} {safeBatches}" : $"+works/order {recipe.Id}")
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
                long? fallbackUnit = bestAsk != null ? (long?)bestAsk.UnitPriceMinor : LowestLocalAskForGood(trade, ing.GoodId);
                bool fullySupplied = shortfallQty == 0 || localAvail >= shortfallQty;
                if (!fullySupplied) allLocal = false;

                long? estBuyCost = 0L;
                if (shortfallQty > 0)
                {
                    if (matchingAsks.Count > 0)
                    {
                        int rem = shortfallQty;
                        long sum = 0L;
                        for (int ai = 0; ai < matchingAsks.Count && rem > 0; ai++)
                        {
                            int take = Math.Min(rem, matchingAsks[ai].Quantity);
                            sum += take * matchingAsks[ai].UnitPriceMinor;
                            rem -= take;
                        }
                        if (rem > 0 && bestAsk != null) sum += rem * bestAsk.UnitPriceMinor;
                        estBuyCost = sum;
                    }
                    else if (fallbackUnit.HasValue)
                    {
                        estBuyCost = fallbackUnit.Value * shortfallQty;
                    }
                    else
                    {
                        estBuyCost = null;
                    }
                }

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
                    BestAskUnitMinor = fallbackUnit,
                    LocalAvailableQty = localAvail,
                    FullySuppliedLocally = fullySupplied,
                    EstimatedBuyCostMinor = estBuyCost,
                    QuoteShortfallQty = quoteShortQty,
                    MarketQuoteCommand = mktQuoteCmd
                });
            }

            plan.TotalRequiredUnits = totalReq;
            plan.TotalCoveredUnits = totalCov;
            plan.ReadinessPct = totalReq > 0 ? Math.Min(100, (int)Math.Round(totalCov * 100.0 / totalReq)) : 100;
            plan.AllStowed = allStowed;
            plan.AllLocallyBuyable = allLocal;
            plan.EstimatedShortfallCostMinor = costKnown ? (long?)costSum : null;
            plan.CreditShortfallMinor = plan.EstimatedShortfallCostMinor.HasValue
                ? Math.Max(0L, plan.EstimatedShortfallCostMinor.Value - creditsMinor)
                : 0L;
            plan.Affordable = plan.EstimatedShortfallCostMinor.HasValue && plan.CreditShortfallMinor == 0L;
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

        private const long DefaultPropellantUnitMinor = 4000L;
        private const long DefaultProvisionsUnitMinor = 1000L;

        private static readonly (string A, string B, int RoundTripDays, int PropTonnes)[] CircuitProfileTable =
        {
            ("ceres", "stickney", 24, 24),
            ("ceres", "luna", 32, 30),
            ("ceres", "deimos", 26, 26),
            ("ceres", "titan", 70, 56),
            ("ceres", "rheasilvia", 16, 18),
            ("ceres", "commons", 2, 4),
            ("ceres", "occator", 2, 4),
            ("stickney", "luna", 24, 22),
            ("stickney", "deimos", 4, 6),
            ("stickney", "isidis", 2, 4),
            ("luna", "deimos", 22, 22),
            ("luna", "titan", 64, 52)
        };

        private static (int RoundTripDays, int PropTonnes) EstimateRoundTripFlightProfile(string originHub, string destHub)
        {
            for (int i = 0; i < CircuitProfileTable.Length; i++)
            {
                var row = CircuitProfileTable[i];
                if ((row.A == originHub && row.B == destHub) || (row.A == destHub && row.B == originHub))
                    return (row.RoundTripDays, row.PropTonnes);
            }
            if (originHub == "titan" || destHub == "titan") return (68, 54);
            return (20, 20);
        }

        private static (int Qty, string Reason, int VolL) ClampCircuitLegQuantity(
            string goodSlug,
            long buyUnitMinor,
            int bookCapQty,
            int freeMassTonnes,
            long freeVolumeLiters,
            long creditsMinor)
        {
            int volL = UnitVolumeLiters(goodSlug);
            int byMass = Math.Max(1, freeMassTonnes);
            int byVol = Math.Max(1, (int)(Math.Max((long)volL, freeVolumeLiters) / Math.Max(1, volL)));
            int byBook = Math.Max(1, bookCapQty);
            int byCredits = (creditsMinor > 0L && buyUnitMinor > 0L)
                ? Math.Max(1, (int)Math.Min(int.MaxValue, creditsMinor / buyUnitMinor))
                : byBook;

            int qty = byBook;
            string reason = "book";
            if (byMass < qty) { qty = byMass; reason = "mass"; }
            if (byVol < qty) { qty = byVol; reason = "volume"; }
            if (byCredits < qty) { qty = byCredits; reason = "credits"; }
            return (Math.Max(1, qty), reason, volL);
        }

        public static List<RoundTripCircuitRow> BuildRoundTripCircuitPlan(
            TacSimTradeAndShipState trade,
            ParsedCoopStatement coop = null,
            int crewCount = 1,
            int maxRows = 5)
        {
            var circuits = new List<RoundTripCircuitRow>();
            if (trade?.Listings == null || trade.Listings.Count == 0 || trade.BulletinByGood == null || trade.BulletinByGood.Count == 0)
                return circuits;

            string originHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(trade.ActiveVenue) ? trade.ActiveVenue : trade.ShipDockedPort);
            string originPortName = !string.IsNullOrEmpty(trade.ShipDockedPort)
                ? trade.ShipDockedPort
                : (!string.IsNullOrEmpty(trade.ActiveVenue) ? trade.ActiveVenue : "Current Port");
            long creditsMinor = Math.Max(0L, trade.CreditsMinor);
            int safeCrew = Math.Max(1, Math.Min(16, crewCount));

            long maxKg = trade.HoldMassLimitKg > 0L ? trade.HoldMassLimitKg : (trade.HoldMassLimitTonnes > 0 ? trade.HoldMassLimitTonnes * 1000L : 100000L);
            long usedKg = trade.HoldMassKg > 0L ? trade.HoldMassKg : trade.HoldMassTonnes * 1000L;
            int freeMassTonnes = Math.Max(1, (int)(Math.Max(1000L, maxKg - usedKg) / 1000L));
            int fullMassTonnes = Math.Max(1, (int)(maxKg / 1000L));

            long maxVolL = trade.HoldVolumeLimitL > 0L
                ? trade.HoldVolumeLimitL
                : (trade.HoldVolumeLimitM3 > 0f ? (long)Math.Round(trade.HoldVolumeLimitM3 * 1000f) : 120000L);
            long usedVolL = trade.HoldVolumeL > 0L
                ? trade.HoldVolumeL
                : (long)Math.Round(trade.HoldVolumeM3 * 1000f);
            long freeVolL = Math.Max(1000L, maxVolL - usedVolL);

            long propAskUnit = LowestLocalAskForGood(trade, "propellant") ?? DefaultPropellantUnitMinor;
            long provAskUnit = LowestLocalAskForGood(trade, "provisions") ?? DefaultProvisionsUnitMinor;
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
                    int bQty = row.Quantity > 0 ? row.Quantity : 50;
                    if (!originBidByGood.TryGetValue(slug, out var prev) || row.UnitPriceMinor > prev.BidMinor)
                        originBidByGood[slug] = (row.UnitPriceMinor, bQty, label);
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
                    int bQty = q.BidQuantity > 0 ? q.BidQuantity : 50;
                    if (!originBidByGood.TryGetValue(slug, out var prev) || q.BestBidMinor.Value > prev.BidMinor)
                        originBidByGood[slug] = (q.BestBidMinor.Value, bQty, slug.Replace('_', ' '));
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
                    int bookCap = Math.Min(ask.Qty, q.BidQuantity > 0 ? q.BidQuantity : ask.Qty);
                    var clamped = ClampCircuitLegQuantity(slug, ask.AskMinor, bookCap, freeMassTonnes, freeVolL, creditsMinor);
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
                long destCashMinor = creditsMinor > 0L ? creditsMinor + outLeg.LegGrossProfitMinor : 0L;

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
                        int askCap = q.AskQuantity > 0 ? q.AskQuantity : 50;
                        int bookCap = Math.Min(askCap, originBid.Qty);
                        var clamped = ClampCircuitLegQuantity(slug, q.BestAskMinor.Value, bookCap, fullMassTonnes, maxVolL, destCashMinor);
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

                var flight = EstimateRoundTripFlightProfile(originHub, destHub);
                int estProvDays = flight.RoundTripDays * safeCrew;
                long propCost = flight.PropTonnes * propAskUnit;
                long provCost = estProvDays * provAskUnit;
                long opCost = propCost + provCost;

                long grossLoop = outLeg.LegGrossProfitMinor + (bestBackhaul != null ? bestBackhaul.LegGrossProfitMinor : 0L);
                long coopDed = (activeSharePermille > 0 && grossLoop > 0L) ? (grossLoop * activeSharePermille) / 1000L : 0L;
                long netTakeHome = grossLoop - opCost - coopDed;
                long netPerDay = (long)Math.Round((double)netTakeHome / Math.Max(1, flight.RoundTripDays));
                var risk = ResolveCorridorRisk(originHub, destHub);
                bool validVenue = CorridorVenueWordSet.Contains(destHub);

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
                    RoundTripIcDays = flight.RoundTripDays,
                    EstPropellantTonnes = flight.PropTonnes,
                    EstProvisionsCrewDays = estProvDays,
                    PropellantCostMinor = propCost,
                    ProvisionsCostMinor = provCost,
                    OperatingCostMinor = opCost,
                    Outbound = outLeg,
                    Backhaul = bestBackhaul,
                    GrossLoopProfitMinor = grossLoop,
                    CoopSharePermille = activeSharePermille,
                    CoopShareDeductionMinor = coopDed,
                    NetTakeHomeMinor = netTakeHome,
                    NetMinorPerIcDay = netPerDay,
                    PlotRouteCommand = validVenue ? $"+ship/plan {destHub}" : string.Empty,
                    InspectCorridorCommand = !string.IsNullOrEmpty(risk.CorridorId) ? $"@corridor/rules {risk.CorridorId}" : string.Empty
                });
            }

            circuits.Sort((a, b) =>
            {
                int cmp = b.NetTakeHomeMinor.CompareTo(a.NetTakeHomeMinor);
                return cmp != 0 ? cmp : b.NetMinorPerIcDay.CompareTo(a.NetMinorPerIcDay);
            });
            int limit = Math.Max(1, maxRows);
            if (circuits.Count > limit) circuits.RemoveRange(limit, circuits.Count - limit);
            return circuits;
        }

        public static CoopBuyoutForecast BuildCoopBuyoutForecast(
            ParsedCoopStatement coop,
            TacSimTradeAndShipState trade,
            IReadOnlyList<RoundTripCircuitRow> circuits = null)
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
                ? (status == "bought_out" ? 100 : Math.Min(100, (int)Math.Round(Math.Min(availCash, buyoutMinor) * 100.0 / buyoutMinor)))
                : 0;
            bool ready = hasCharter && status == "in_force" && buyoutMinor > 0L && shortfall == 0L;

            RoundTripCircuitRow top = (circuits != null && circuits.Count > 0 && circuits[0].NetTakeHomeMinor > 0L) ? circuits[0] : null;
            int? trips = null;
            int? estDays = null;
            if (hasCharter && status == "in_force" && buyoutMinor > 0L)
            {
                if (shortfall == 0L)
                {
                    trips = 0;
                    estDays = 0;
                }
                else if (top != null && top.NetTakeHomeMinor > 0L)
                {
                    trips = (int)((shortfall + top.NetTakeHomeMinor - 1L) / top.NetTakeHomeMinor);
                    estDays = trips.Value * top.RoundTripIcDays;
                }
            }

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
                BestCircuitLabel = top != null ? $"{top.OriginPortName} <-> {top.DestPortName}" : string.Empty,
                BestCircuitNetMinor = top != null ? (long?)top.NetTakeHomeMinor : null,
                BestCircuitIcDays = top != null ? (int?)top.RoundTripIcDays : null,
                TripsToBuyout = trips,
                EstIcDaysToBuyout = estDays,
                StatementCommand = "+coop/statement",
                BuyoutCommand = ready ? "+coop/buyout" : string.Empty
            };
        }

        // ── Wave OT: Bay Refit Parts Sourcing Matrix & Salvage Strip-vs-Repair Advisor ──

        public static readonly ShippedRefitPartDef[] ShippedRefitParts =
        {
            new ShippedRefitPartDef("tacsim.part.weapon.cannon_105", "cannon_105", "105 mm cannon mount", "weapon", "mount_105", 2400, 2400, 2800000L, new[] { "105", "cannon", "main_gun", "main-gun" }),
            new ShippedRefitPartDef("tacsim.part.weapon.autocannon_30", "autocannon_30", "30 mm autocannon mount", "weapon", "mount_30", 500, 500, 1200000L, new[] { "30mm", "autocannon", "30" }),
            new ShippedRefitPartDef("tacsim.part.weapon.laser_mk1", "laser_mk1", "Laser mount, mark 1", "weapon", "mount_laser", 1200, 1200, 3600000L, new[] { "laser", "beam" }),
            new ShippedRefitPartDef("tacsim.part.weapon.missile_lr", "missile_lr", "Long-range missile rack", "weapon", "rack_lr", 800, 800, 1800000L, new[] { "missile", "rack", "launcher" }),
            new ShippedRefitPartDef("tacsim.part.weapon.mg_coax", "mg_coax", "Coaxial machine gun", "weapon", "mount_mg", 40, 40, 250000L, new[] { "coax", "mg", "machine" }),
            new ShippedRefitPartDef("tacsim.part.sensor.visual_mk1", "visual_mk1", "Visual sight, mark 1", "sensor", "sight_visual", 90, 180, 900000L, new[] { "visual", "optics", "sight" }),
            new ShippedRefitPartDef("tacsim.part.sensor.thermal_mk1", "thermal_mk1", "Thermal sight, mark 1", "sensor", "sight_thermal", 130, 260, 1800000L, new[] { "thermal", "flir", "ir" }),
            new ShippedRefitPartDef("tacsim.part.sensor.ecm_mk1", "ecm_mk1", "Jamming pod, mark 1", "sensor", "pod_ecm", 160, 320, 2400000L, new[] { "ecm", "jammer", "jamming" }),
            new ShippedRefitPartDef("tacsim.part.sensor.eccm_mk1", "eccm_mk1", "Counter-jamming pod, mark 1", "sensor", "pod_eccm", 120, 240, 2000000L, new[] { "eccm", "counter" }),
            new ShippedRefitPartDef("tacsim.part.plant.light_mk1", "light_mk1", "Light power plant", "plant", "plant_light", 300, 300, 500000L, new[] { "light_plant", "light_mk1", "prospector_plant" }),
            new ShippedRefitPartDef("tacsim.part.plant.vehicle_mk1", "vehicle_mk1", "Vehicle power plant", "plant", "plant_vehicle", 1800, 1800, 2200000L, new[] { "vehicle_plant", "reactor", "plant", "engine" }),
            new ShippedRefitPartDef("tacsim.part.plant.walker_mk1", "walker_mk1", "Walker power plant", "plant", "plant_walker", 2500, 2500, 2600000L, new[] { "walker_plant", "walker", "biped" }),
            new ShippedRefitPartDef("tacsim.part.plant.hauler_mk1", "hauler_mk1", "Hauler power plant", "plant", "plant_hauler", 30000, 30000, 3000000L, new[] { "hauler_plant", "hauler", "dray" }),
            new ShippedRefitPartDef("tacsim.part.core.doctrine", "core_doctrine", "Doctrine core module", "core", "module_doctrine", 150, 300, 300000L, new[] { "doctrine", "class_i" }),
            new ShippedRefitPartDef("tacsim.part.core.line", "core_line", "Line core module", "core", "module_line", 250, 500, 800000L, new[] { "line_core", "class_ii", "core" }),
            new ShippedRefitPartDef("tacsim.part.core.command", "core_command", "Command core module", "core", "module_command", 500, 1000, 2500000L, new[] { "command", "class_iii" })
        };

        private static bool IsSpecificRefitPart(string shortSlug)
        {
            return shortSlug == "eccm_mk1" || shortSlug == "thermal_mk1" || shortSlug == "hauler_mk1" ||
                   shortSlug == "walker_mk1" || shortSlug == "light_mk1" || shortSlug == "core_command" ||
                   shortSlug == "core_doctrine";
        }

        private static ShippedRefitPartDef MatchRefitPartDef(string rawName)
        {
            string s = (rawName ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s)) return null;
            for (int i = 0; i < ShippedRefitParts.Length; i++)
            {
                var p = ShippedRefitParts[i];
                if (p.PartId == s || p.ShortSlug == s || p.WorksRecipeId == s) return p;
            }
            for (int pass = 0; pass < 2; pass++)
            {
                bool wantSpecific = pass == 0;
                for (int i = 0; i < ShippedRefitParts.Length; i++)
                {
                    var p = ShippedRefitParts[i];
                    if (IsSpecificRefitPart(p.ShortSlug) != wantSpecific) continue;
                    for (int k = 0; k < p.MatchKeywords.Length; k++)
                        if (s.IndexOf(p.MatchKeywords[k], StringComparison.Ordinal) >= 0) return p;
                }
            }
            return null;
        }

        public static List<BayRefitPartRow> BuildBayRefitPartsPlan(
            TacSimTradeAndShipState trade,
            ParsedBayReport bay = null,
            string fallbackHullRef = null,
            int maxRows = 16)
        {
            var stowed = CollectStowedQuantities(trade);
            string hullRef = !string.IsNullOrEmpty(bay?.HullRef) ? bay.HullRef : (fallbackHullRef ?? string.Empty);

            var neededPartIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (bay != null && bay.HasReport)
            {
                for (int i = 0; i < bay.QuotedJobs.Count; i++)
                {
                    var job = bay.QuotedJobs[i];
                    if (string.IsNullOrEmpty(job.StorePartUnavailable) && !string.Equals(job.Kind, "replace", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var m = MatchRefitPartDef($"{job.Target} {job.Description} {job.StorePartUnavailable}");
                    if (m != null && !neededPartIds.ContainsKey(m.PartId))
                        neededPartIds[m.PartId] = !string.IsNullOrEmpty(job.Target) ? job.Target : m.ShortSlug;
                }
                for (int i = 0; i < bay.Components.Count; i++)
                {
                    var comp = bay.Components[i];
                    string cond = (comp.Condition ?? string.Empty).Trim().ToLowerInvariant();
                    if (cond == "intact" || cond == "operational" || cond == "good") continue;
                    var m = MatchRefitPartDef(comp.Name);
                    if (m != null && !neededPartIds.ContainsKey(m.PartId))
                        neededPartIds[m.PartId] = comp.Name;
                }
            }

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
                long? worksEstCost = bom?.EstimatedShortfallCostMinor;

                long? savings = (askUnitMinor.HasValue && worksEstCost.HasValue)
                    ? (long?)(askUnitMinor.Value - worksEstCost.Value)
                    : null;

                string verdict = "unquoted";
                if (stowedQty > 0) verdict = "stowed";
                else if (askUnitMinor.HasValue && worksEstCost.HasValue)
                    verdict = worksEstCost.Value < askUnitMinor.Value ? "craft_cheaper" : "buy_local";
                else if (askUnitMinor.HasValue) verdict = "buy_local";
                else if (worksEstCost.HasValue || worksReadyPct == 100) verdict = "craft_only";

                string verdictLabel = verdict == "stowed"
                    ? "Stowed Ready"
                    : verdict == "craft_cheaper"
                        ? "Craft Cheaper"
                        : verdict == "buy_local"
                            ? "Buy Local"
                            : verdict == "craft_only"
                                ? "Craft at Works"
                                : "Check Works";

                bool needed = neededPartIds.TryGetValue(def.PartId, out string baySlot);
                string fitCmd = (stowedQty > 0 && !string.IsNullOrEmpty(hullRef) && !string.IsNullOrEmpty(baySlot))
                    ? BuildBayFitCommand(hullRef, baySlot, def.PartId)
                    : string.Empty;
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
                    BuyVsCraftSavingsMinor = savings,
                    Verdict = verdict,
                    VerdictLabel = verdictLabel,
                    FitCommand = fitCmd,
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

        public static BayStripVsRepairPlan BuildBayStripVsRepairPlan(
            ParsedBayReport bay,
            TacSimTradeAndShipState trade,
            string fallbackHullRef = null)
        {
            string hullRef = !string.IsNullOrEmpty(bay?.HullRef) ? bay.HullRef : (fallbackHullRef ?? string.Empty);
            long creditsMinor = trade != null ? trade.CreditsMinor : 0L;
            var triage = BuildBayTriagePlan(bay, creditsMinor, null, hullRef);
            long repairCost = triage.FullOverhaul.EstimatedCostMinor;

            var plan = new BayStripVsRepairPlan
            {
                HasReport = bay != null && bay.HasReport,
                HullRef = hullRef,
                HullName = bay != null ? bay.HullName : string.Empty,
                TotalRepairCostMinor = repairCost
            };

            long intactPartsVal = 0L;
            int strippableCount = 0;

            if (bay != null)
            {
                for (int i = 0; i < bay.Components.Count; i++)
                {
                    var comp = bay.Components[i];
                    string cond = (comp.Condition ?? string.Empty).Trim().ToLowerInvariant();
                    bool destroyed = cond.Contains("destroy") || cond.Contains("missing") || cond.Contains("empty") || cond.Contains("gone");
                    bool damaged = destroyed || cond.Contains("damag") || cond.Contains("jam") || cond.Contains("crippl");
                    var matched = MatchRefitPartDef(comp.Name);
                    long estVal = 0L;
                    if (matched != null)
                    {
                        long baseVal = TryBestBidQuoteForGood(trade, matched.PartId, out long liveBid, out _) ? liveBid : matched.ReferenceMinor;
                        estVal = destroyed ? 0L : (damaged ? (long)Math.Round(baseVal * 0.4) : baseVal);
                    }
                    bool strippable = !destroyed && !bay.IsScrapped && (bay.InWorkshop || bay.AwayFromPort);
                    if (strippable)
                    {
                        strippableCount++;
                        intactPartsVal += estVal;
                    }
                    string stripCmd = (strippable && !string.IsNullOrEmpty(hullRef)) ? BuildBayStripCommand(hullRef, comp.Name) : string.Empty;
                    plan.Parts.Add(new BayStrippablePartRow
                    {
                        ComponentName = comp.Name,
                        Section = comp.Section,
                        Condition = comp.Condition,
                        MatchedPartId = matched != null ? matched.PartId : string.Empty,
                        MatchedPartLabel = matched != null ? matched.Label : comp.Name,
                        MassKg = matched != null ? matched.MassKg : 0,
                        EstimatedValueMinor = estVal,
                        Strippable = strippable,
                        StripCommand = stripCmd
                    });
                }
            }

            plan.Parts.Sort((a, b) => b.EstimatedValueMinor.CompareTo(a.EstimatedValueMinor));
            plan.TotalIntactPartsValueMinor = intactPartsVal;
            plan.StrippableCount = strippableCount;

            long baleVal = 0L;
            if (bay != null && bay.BaleAlloysKg > 0)
            {
                long alloyUnit = TryBestBidQuoteForGood(trade, "structural_alloys", out long u, out _) ? u : 40000L;
                baleVal += (long)Math.Round((bay.BaleAlloysKg / 1000.0) * alloyUnit);
            }
            if (bay != null && bay.BaleFittingsKg > 0)
            {
                long fitUnit = TryBestBidQuoteForGood(trade, "industrial_parts", out long u, out _) ? u : 40000L;
                baleVal += (long)Math.Round((bay.BaleFittingsKg / 1000.0) * fitUnit);
            }
            plan.TotalBaleMetalsValueMinor = baleVal;

            string condState = (bay?.ConditionState ?? string.Empty).ToLowerInvariant();
            bool isWrecked = condState.Contains("wreck") || condState.Contains("crippl") || condState.Contains("hulk");
            if (bay != null && bay.HasReport && !bay.NothingNeedsDoing && (repairCost > 0L || isWrecked))
            {
                bool highRatio = intactPartsVal > 0L && repairCost >= (long)Math.Round(intactPartsVal * 0.8);
                if ((isWrecked || highRatio) && strippableCount > 0)
                {
                    plan.Verdict = "strip_first";
                    plan.VerdictLabel = "Strip Parts First";
                    plan.VerdictNote = $"Repair est. ({FormatMinorCreditsCompact(repairCost)}) approaches or exceeds salvageable hardware ({FormatMinorCreditsCompact(intactPartsVal)}) — strip intact parts before scrapping.";
                }
                else
                {
                    plan.Verdict = "repair";
                    plan.VerdictLabel = "Repair Worthwhile";
                    plan.VerdictNote = $"Repair est. ({FormatMinorCreditsCompact(repairCost)}) is economical relative to installed hardware ({FormatMinorCreditsCompact(intactPartsVal)}).";
                }
            }
            else
            {
                plan.Verdict = "clean";
                plan.VerdictLabel = "No Damage";
                plan.VerdictNote = "Hull is intact — no strip or major repair required.";
            }

            return plan;
        }

        // ── Wave OU: Mining Haul & Deposit Yield Advisor + Bay Ordnance & Munitions Restock Planner ──

        public static readonly ShippedMiningOreDef[] ShippedMiningOres =
        {
            new ShippedMiningOreDef("metal_ore", "Metal Ore", 500, 7000L, "metals", 10, "metals", 4),
            new ShippedMiningOreDef("ice_ore", "Ice Ore", 1000, 3500L, "volatiles", 20, "volatiles", 8),
            new ShippedMiningOreDef("carbon_ore", "Carbon Ore", 1200, 5000L, "carbon_feedstock", 5, "carbon_feedstock", 4),
            new ShippedMiningOreDef("strategic_ore", "Strategic Ore", 600, 60000L, string.Empty, 0, string.Empty, 0)
        };

        public static MiningYieldAdvisorPlan BuildMiningYieldAdvisor(
            TacSimTradeAndShipState trade,
            ParsedExtractionDesk extractionDesk = null,
            ParsedClaimsPortfolio miningClaims = null)
        {
            var stowed = CollectStowedQuantities(trade);
            long maxKg = trade != null && trade.HoldMassLimitKg > 0L
                ? trade.HoldMassLimitKg
                : (trade != null && trade.HoldMassLimitTonnes > 0 ? trade.HoldMassLimitTonnes * 1000L : 100000L);
            int fullMassT = Math.Max(1, (int)(maxKg / 1000L));
            long fullVolL = trade != null && trade.HoldVolumeLimitL > 0L
                ? trade.HoldVolumeLimitL
                : (trade != null && trade.HoldVolumeLimitM3 > 0f ? (long)Math.Round(trade.HoldVolumeLimitM3 * 1000f) : 120000L);

            var plan = new MiningYieldAdvisorPlan();
            long totalStowedVal = 0L;

            for (int i = 0; i < ShippedMiningOres.Length; i++)
            {
                var def = ShippedMiningOres[i];
                bool hasLiveBid = TryBestBidQuoteForGood(trade, def.OreGood, out long bidUnit, out string buyerPort);
                long effectiveBid = hasLiveBid ? bidUnit : def.ReferenceMinor;
                if (!hasLiveBid) buyerPort = "Reference";

                int byVolT = Math.Max(1, (int)(fullVolL / Math.Max(1, def.VolumeLPerTonne)));
                int maxFullT = Math.Max(1, Math.Min(fullMassT, byVolT));
                long rawHoldVal = effectiveBid * maxFullT;

                stowed.TryGetValue(def.OreGood, out int stowedT);
                long stowedVal = stowedT * effectiveBid;
                totalStowedVal += stowedVal;

                long? refHoldVal = null;
                string worksCmd = string.Empty;
                if (!string.IsNullOrEmpty(def.RefineRecipeId) && !string.IsNullOrEmpty(def.RefineOutGood) && def.RefineInQty > 0)
                {
                    if (TryBestBidQuoteForGood(trade, def.RefineOutGood, out long outBid, out _))
                    {
                        int batches = maxFullT / def.RefineInQty;
                        int rem = maxFullT - batches * def.RefineInQty;
                        refHoldVal = batches * def.RefineOutQty * outBid + rem * effectiveBid;
                    }
                    int qBatches = Math.Max(1, stowedT / def.RefineInQty);
                    worksCmd = $"+works/quote {def.RefineRecipeId} {qBatches}";
                }

                bool recRefine = refHoldVal.HasValue && refHoldVal.Value > rawHoldVal;
                long bestVal = recRefine ? refHoldVal.Value : rawHoldVal;

                string oreBase = def.OreGood.Replace("_ore", string.Empty);
                int depCount = 0;
                ParsedOreDepositRow topDep = null;
                if (extractionDesk?.Deposits != null)
                {
                    for (int d = 0; d < extractionDesk.Deposits.Count; d++)
                    {
                        var dep = extractionDesk.Deposits[d];
                        string c = NormalizeGoodSlug(dep.Commodity);
                        if (c == def.OreGood || c.Contains(oreBase))
                        {
                            depCount++;
                            if (topDep == null) topDep = dep;
                        }
                    }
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
                    BestFullHoldValueMinor = bestVal,
                    RecommendRefine = recRefine,
                    StowedTonnes = stowedT,
                    StowedRawValueMinor = stowedVal,
                    MatchingDepositCount = depCount,
                    TopDepositId = topDep != null ? topDep.Id : string.Empty,
                    TopDepositGradeBand = topDep != null ? topDep.GradeBand : string.Empty,
                    SurveyCommand = topDep != null ? topDep.SurveyCommand : string.Empty,
                    CycleCommand = topDep != null ? topDep.CycleCommand : string.Empty,
                    WorksQuoteCommand = worksCmd
                });
            }

            plan.Ores.Sort((a, b) => b.BestFullHoldValueMinor.CompareTo(a.BestFullHoldValueMinor));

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
                    plan.ClaimsUrgency.TopClaimPlotCommand = topClaim.PlotCommand;
                    plan.ClaimsUrgency.TopClaimRenewCommand = topClaim.CanRenew ? topClaim.RenewCommand : string.Empty;
                }
            }

            if (plan.Ores.Count > 0)
            {
                plan.BestOreGood = plan.Ores[0].OreGood;
                plan.BestOreLabel = plan.Ores[0].Label;
                plan.BestFullHoldRevenueMinor = plan.Ores[0].BestFullHoldValueMinor;
            }
            plan.TotalStowedOreValueMinor = totalStowedVal;
            plan.RefreshClaimsCommand = "+claim/list";
            return plan;
        }

        public static readonly ShippedMunitionDef[] ShippedMunitions =
        {
            new ShippedMunitionDef("ammo_ap_30", "30 mm AP rounds", "round", 1, 1, 1, 1200L, "ap_30", 500, new[] { "30", "autocannon", "ap_30" }),
            new ShippedMunitionDef("ammo_ball_762", "7.62 mm ball, boxed", "box", 100, 3, 3, 2500L, "ball_762", 240, new[] { "coax", "mg", "762", "machine" }),
            new ShippedMunitionDef("ammo_he_105", "105 mm HE rounds", "round", 1, 21, 30, 15000L, "he_105", 40, new[] { "105", "cannon", "main_gun", "he_105" }),
            new ShippedMunitionDef("ammo_missile", "Anti-armor missiles", "round", 1, 50, 100, 150000L, "missile", 4, new[] { "missile", "rack", "launcher", "atgm" }),
            new ShippedMunitionDef("pd_box", "Point-defense rounds, boxed", "box", 500, 40, 40, 25000L, "pd_box", 24, new[] { "pdc", "pd_", "point_defense", "rotary" }),
            new ShippedMunitionDef("spinal_round", "Spinal gun rounds", "round", 1, 200, 250, 60000L, "spinal_round", 10, new[] { "spinal", "rail" }),
            new ShippedMunitionDef("torpedo", "Space torpedoes", "round", 1, 1000, 1500, 400000L, "torpedo", 2, new[] { "torp", "torpedo" })
        };

        private static ShippedMunitionDef MatchMunitionDef(string rawComponentName)
        {
            string s = (rawComponentName ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s)) return null;
            for (int i = 0; i < ShippedMunitions.Length; i++)
            {
                if (ShippedMunitions[i].GoodId == s || ShippedMunitions[i].WorksRecipeId == s) return ShippedMunitions[i];
            }
            for (int i = 0; i < ShippedMunitions.Length; i++)
            {
                var m = ShippedMunitions[i];
                for (int k = 0; k < m.MatchKeywords.Length; k++)
                    if (s.IndexOf(m.MatchKeywords[k], StringComparison.Ordinal) >= 0) return m;
            }
            return null;
        }

        public static MunitionsRestockPlan BuildMunitionsRestockPlan(
            TacSimTradeAndShipState trade,
            ParsedBayReport bay = null,
            string fallbackHullRef = null)
        {
            var stowed = CollectStowedQuantities(trade);
            string hullRef = !string.IsNullOrEmpty(bay?.HullRef) ? bay.HullRef : (fallbackHullRef ?? string.Empty);

            var missingRoundsByGood = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            bool hasShortAmmo = bay != null && bay.HasShortAmmo;
            if (bay != null && bay.HasReport)
            {
                for (int i = 0; i < bay.Components.Count; i++)
                {
                    var comp = bay.Components[i];
                    if (!comp.HasAmmo || comp.AmmoMax <= comp.AmmoCurrent) continue;
                    hasShortAmmo = true;
                    var matched = MatchMunitionDef(comp.Name);
                    if (matched != null)
                    {
                        int missing = comp.AmmoMax - comp.AmmoCurrent;
                        missingRoundsByGood.TryGetValue(matched.GoodId, out int prev);
                        missingRoundsByGood[matched.GoodId] = prev + missing;
                    }
                }
            }

            var plan = new MunitionsRestockPlan
            {
                HullRef = hullRef,
                HasAnyBayAmmoShortage = hasShortAmmo,
                BayRearmCommand = (hasShortAmmo && !string.IsNullOrEmpty(hullRef)) ? $"+bay/order {hullRef}=rearm" : string.Empty
            };

            int totalShortUnits = 0;
            long totalBuyCost = 0L;

            for (int i = 0; i < ShippedMunitions.Length; i++)
            {
                var def = ShippedMunitions[i];
                missingRoundsByGood.TryGetValue(def.GoodId, out int missingRounds);
                int unitsNeeded = missingRounds > 0
                    ? (missingRounds + Math.Max(1, def.RoundsPerUnit) - 1) / Math.Max(1, def.RoundsPerUnit)
                    : 0;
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
                long? buyShortCost = askUnit.HasValue
                    ? (long?)(askUnit.Value * (shortfall > 0 ? shortfall : def.WorksOutputUnits))
                    : null;
                if (shortfall > 0 && askUnit.HasValue) totalBuyCost += askUnit.Value * shortfall;

                int batches = shortfall > 0
                    ? Math.Max(1, (shortfall + Math.Max(1, def.WorksOutputUnits) - 1) / Math.Max(1, def.WorksOutputUnits))
                    : 1;
                var bom = BuildRecipeProcurementPlan(trade, def.WorksRecipeId, batches);
                int worksWu = bom != null ? bom.TotalWorkUnits : 122 * batches;
                int worksReadyPct = bom != null ? bom.ReadinessPct : 0;
                long? worksEstCost = bom?.EstimatedShortfallCostMinor;

                string verdict = "unquoted";
                if (unitsNeeded > 0 && shortfall == 0) verdict = "stowed";
                else if (askUnit.HasValue && worksEstCost.HasValue)
                {
                    long buyBatchEquiv = askUnit.Value * (batches * def.WorksOutputUnits);
                    verdict = worksEstCost.Value < buyBatchEquiv ? "craft_cheaper" : "buy_local";
                }
                else if (askUnit.HasValue) verdict = "buy_local";
                else if (worksEstCost.HasValue || worksReadyPct == 100) verdict = "craft_only";

                string verdictLabel = verdict == "stowed"
                    ? "Stowed Ready"
                    : verdict == "craft_cheaper"
                        ? "Craft Cheaper"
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

        private static readonly Dictionary<string, (string RecipeId, int InQty, string OutGood, int OutQty)> PrimaryRefineByInput =
            new Dictionary<string, (string RecipeId, int InQty, string OutGood, int OutQty)>(StringComparer.OrdinalIgnoreCase)
            {
                { "metal_ore", ("metals", 10, "metals", 4) },
                { "ice_ore", ("volatiles", 20, "volatiles", 8) },
                { "carbon_ore", ("carbon_feedstock", 5, "carbon_feedstock", 4) },
                { "metals", ("structural_alloys", 5, "structural_alloys", 4) },
                { "structural_alloys", ("fittings", 5, "industrial_parts", 5) }
            };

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
                int localBidQty = bestLocalBid != null ? (bestLocalBid.Quantity > 0 ? bestLocalBid.Quantity : totalQty) : 0;
                int localSellQty = bestLocalBid != null ? Math.Min(totalQty, Math.Max(1, localBidQty)) : 0;
                long localVal = localBidUnit.HasValue ? localBidUnit.Value * totalQty : 0L;

                string remotePortId = string.Empty;
                string remotePortName = string.Empty;
                long? remoteBidUnit = null;
                if (trade.BulletinByGood != null && trade.BulletinByGood.TryGetValue(slug, out var bQuotes) && bQuotes != null)
                {
                    for (int bi = 0; bi < bQuotes.Count; bi++)
                    {
                        var q = bQuotes[bi];
                        if (q == null || q.IsCurrentPort || !q.BestBidMinor.HasValue || q.BestBidMinor.Value <= 0L) continue;
                        if (!remoteBidUnit.HasValue || q.BestBidMinor.Value > remoteBidUnit.Value)
                        {
                            remoteBidUnit = q.BestBidMinor.Value;
                            remotePortId = NormalizeCorridorHubId(!string.IsNullOrEmpty(q.PortId) ? q.PortId : (!string.IsNullOrEmpty(q.Venue) ? q.Venue : q.PortName));
                            remotePortName = !string.IsNullOrEmpty(q.PortName) ? q.PortName : (!string.IsNullOrEmpty(q.PortId) ? q.PortId : q.Venue);
                        }
                    }
                }

                long? remoteVal = remoteBidUnit.HasValue ? (long?)(remoteBidUnit.Value * totalQty) : null;
                long? haulUplift = remoteVal.HasValue
                    ? (localBidUnit.HasValue ? (long?)(remoteVal.Value - localVal) : remoteVal)
                    : null;
                var risk = !string.IsNullOrEmpty(remotePortId)
                    ? ResolveCorridorRisk(originHub, remotePortId)
                    : (CorridorId: string.Empty, RiskTier: "low", HazardHint: "local lane");

                string refRecipe = string.Empty;
                int refBatches = 0;
                long? refVal = null;
                long? refUplift = null;
                if (PrimaryRefineByInput.TryGetValue(slug, out var refSpec))
                {
                    refRecipe = refSpec.RecipeId;
                    refBatches = totalQty / Math.Max(1, refSpec.InQty);
                    if (refBatches > 0 && TryBestBidQuoteForGood(trade, refSpec.OutGood, out long outBid, out _))
                    {
                        int rem = totalQty - refBatches * refSpec.InQty;
                        long remUnit = localBidUnit ?? remoteBidUnit ?? 0L;
                        refVal = refBatches * refSpec.OutQty * outBid + rem * remUnit;
                        refUplift = refVal.Value - localVal;
                    }
                }

                string bestAct = "hold_no_bid";
                long bestVal = 0L;
                if (localVal > 0L) { bestAct = "sell_local"; bestVal = localVal; }
                if (remoteVal.HasValue && remoteVal.Value > bestVal) { bestAct = "haul_remote"; bestVal = remoteVal.Value; }
                if (refVal.HasValue && refVal.Value > bestVal) { bestAct = "refine_first"; bestVal = refVal.Value; }

                string bestLabel = bestAct == "refine_first"
                    ? "Refine First"
                    : bestAct == "haul_remote"
                        ? "Haul Remote"
                        : bestAct == "sell_local"
                            ? "Sell Local"
                            : "No Local Bid";

                string sellCmd = (localListingId.HasValue && localSellQty > 0) ? $"+market/sell {localListingId.Value}={localSellQty}" : string.Empty;
                string plotCmd = (!string.IsNullOrEmpty(remotePortId) && CorridorVenueWordSet.Contains(remotePortId)) ? $"+ship/plan {remotePortId}" : string.Empty;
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
                    LocalSellQty = localSellQty,
                    LocalValueMinor = localVal,
                    RemoteBestPortId = remotePortId,
                    RemoteBestPortName = remotePortName,
                    RemoteBestBidMinor = remoteBidUnit,
                    RemoteValueMinor = remoteVal,
                    HaulUpliftMinor = haulUplift,
                    CorridorRiskTier = risk.RiskTier,
                    CorridorHazardHint = risk.HazardHint,
                    RefineRecipeId = refRecipe,
                    RefineBatches = refBatches,
                    RefinedValueMinor = refVal,
                    RefineUpliftMinor = refUplift,
                    BestAction = bestAct,
                    BestActionLabel = bestLabel,
                    BestValueMinor = bestVal,
                    SellLocalCommand = sellCmd,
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

        public static LockerEconomicsAdvisor BuildLockerEconomicsAdvisor(
            TacSimTradeAndShipState trade,
            CargoLiquidationPlan liquidation = null)
        {
            bool isOpen = trade != null && trade.PortLockerOpen;
            long massKg = trade != null ? Math.Max(0L, trade.PortLockerMassKg) : 0L;
            long massLimitKg = (trade != null && trade.PortLockerMassLimitKg > 0L) ? trade.PortLockerMassLimitKg : 20000L;
            long volL = trade != null ? Math.Max(0L, trade.PortLockerVolumeL) : 0L;
            long volLimitL = (trade != null && trade.PortLockerVolumeLimitL > 0L) ? trade.PortLockerVolumeLimitL : 40000L;
            int massPct = Math.Min(100, (int)Math.Round(massKg * 100.0 / massLimitKg));
            int volPct = Math.Min(100, (int)Math.Round(volL * 100.0 / volLimitL));
            int utilPct = Math.Max(massPct, volPct);
            string binding = volPct > massPct ? "Volume" : "Mass";

            int startedTonnes = massKg > 0L ? (int)((massKg + 999L) / 1000L) : 0;
            long dailyRent = isOpen
                ? (trade.PortLockerRateMinor > 0L ? trade.PortLockerRateMinor : startedTonnes * 100L)
                : 0L;
            long arrears = isOpen ? Math.Max(0L, trade.PortLockerArrearsMinor) : 0L;

            long totalLockerVal = 0L;
            long lockerUplift = 0L;
            if (isOpen)
            {
                var liq = liquidation ?? BuildCargoLiquidationPlan(trade);
                for (int i = 0; i < liq.Rows.Count; i++)
                {
                    var r = liq.Rows[i];
                    if (r.LockerQty <= 0 || r.TotalQty <= 0) continue;
                    double frac = (double)r.LockerQty / r.TotalQty;
                    totalLockerVal += (long)Math.Round(r.BestValueMinor * frac);
                    long up = Math.Max(0L, r.BestValueMinor - r.LocalValueMinor);
                    lockerUplift += (long)Math.Round(up * frac);
                }
            }

            int monthlyDragPct = (dailyRent > 0L && totalLockerVal > 0L)
                ? (int)Math.Round(dailyRent * 30.0 * 100.0 / totalLockerVal)
                : 0;
            int? breakEvenDays = (dailyRent > 0L && lockerUplift > 0L)
                ? (int?)(lockerUplift / dailyRent)
                : null;

            string status = "closed";
            string statusLabel = "No Locker";
            string note = "Open a port locker (+locker/open) to stage up to 20 t / 40 m3 at 1 cr/t per IC day.";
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
                OpenLockerCommand = !isOpen ? "+locker/open" : string.Empty,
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

        public static IndustryQueueTrackerPlan BuildIndustryQueueTracker(
            IReadOnlyList<ParsedIndustryOrderCard> orders,
            TacSimTradeAndShipState trade)
        {
            var stowed = CollectStowedQuantities(trade);
            long creditsMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;

            var plan = new IndustryQueueTrackerPlan
            {
                CreditsMinor = creditsMinor,
                RefreshWorksCommand = "+works",
                RefreshYardCommand = "+yard"
            };

            var neededByGood = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            if (orders != null)
            {
                for (int i = 0; i < orders.Count; i++)
                {
                    var ord = orders[i];
                    if (ord == null || ord.Phase == IndustryOrderPhase.Closed) continue;
                    plan.ActiveOrderCount++;
                    if (ord.Phase == IndustryOrderPhase.Ready) plan.ReadyCount++;
                    else if (ord.Phase == IndustryOrderPhase.NeedsBill) plan.NeedsBillCount++;
                    else if (ord.Phase == IndustryOrderPhase.Running) plan.RunningCount++;
                    else if (ord.Phase == IndustryOrderPhase.Queued) plan.QueuedCount++;

                    int deliverableLines = 0;
                    string firstDeliverCmd = string.Empty;
                    string prefix = ord.IsYard ? "+yard" : "+works";

                    if (ord.Phase == IndustryOrderPhase.NeedsBill && ord.Shortfalls != null)
                    {
                        for (int s = 0; s < ord.Shortfalls.Count; s++)
                        {
                            var sf = ord.Shortfalls[s];
                            string slug = NormalizeGoodSlug(sf.GoodSlug);
                            if (string.IsNullOrEmpty(slug) || sf.RequiredQty <= 0) continue;
                            neededByGood.TryGetValue(slug, out int prev);
                            neededByGood[slug] = prev + sf.RequiredQty;
                            stowed.TryGetValue(slug, out int have);
                            if (have > 0)
                            {
                                deliverableLines++;
                                if (string.IsNullOrEmpty(firstDeliverCmd))
                                    firstDeliverCmd = $"{prefix}/deliver {ord.OrderId}={slug} {Math.Min(have, sf.RequiredQty)}";
                            }
                        }
                    }

                    bool canDeliver = deliverableLines > 0;
                    if (canDeliver) plan.DeliverableOrderCount++;
                    string delivCmd = deliverableLines >= 2 ? $"{prefix}/deliver {ord.OrderId}=all" : firstDeliverCmd;

                    plan.Orders.Add(new IndustryQueueOrderSummary
                    {
                        OrderId = ord.OrderId,
                        IsYard = ord.IsYard,
                        Recipe = ord.Recipe,
                        Quantity = ord.Quantity,
                        Phase = ord.Phase,
                        CanDeliverFromHold = canDeliver,
                        DeliverCommand = delivCmd,
                        BuyCommand = ord.BuyCommand,
                        CollectCommand = ord.CollectCommand
                    });
                }
            }

            IndustryQueueOrderSummary firstReady = plan.Orders.Find(o => o.Phase == IndustryOrderPhase.Ready && !string.IsNullOrEmpty(o.CollectCommand));
            IndustryQueueOrderSummary firstDeliver = plan.Orders.Find(o => o.CanDeliverFromHold && !string.IsNullOrEmpty(o.DeliverCommand));
            IndustryQueueOrderSummary firstBuy = plan.Orders.Find(o => o.Phase == IndustryOrderPhase.NeedsBill && !string.IsNullOrEmpty(o.BuyCommand));
            if (firstReady != null)
            {
                plan.PriorityActionLabel = $"Collect #{firstReady.OrderId} ({firstReady.Recipe})";
                plan.PriorityActionCommand = firstReady.CollectCommand;
                plan.PriorityRequiresConfirm = false;
            }
            else if (firstDeliver != null)
            {
                plan.PriorityActionLabel = $"Deliver Held to #{firstDeliver.OrderId}";
                plan.PriorityActionCommand = firstDeliver.DeliverCommand;
                plan.PriorityRequiresConfirm = false;
            }
            else if (firstBuy != null)
            {
                plan.PriorityActionLabel = $"Buy Bill for #{firstBuy.OrderId}";
                plan.PriorityActionCommand = firstBuy.BuyCommand;
                plan.PriorityRequiresConfirm = true;
            }

            bool costKnown = true;
            long costSum = 0L;
            foreach (var kv in neededByGood)
            {
                string slug = kv.Key;
                int totalNeeded = kv.Value;
                stowed.TryGetValue(slug, out int haveQty);
                int netShort = Math.Max(0, totalNeeded - haveQty);

                var matchingAsks = new List<MarketListingRow>();
                if (trade?.Listings != null)
                {
                    for (int li = 0; li < trade.Listings.Count; li++)
                    {
                        var row = trade.Listings[li];
                        if (row == null || row.IsWantedBid || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                        if (NormalizeGoodSlug(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName) == slug)
                            matchingAsks.Add(row);
                    }
                }
                matchingAsks.Sort((a, b) => a.UnitPriceMinor.CompareTo(b.UnitPriceMinor));
                int localAvail = 0;
                for (int ai = 0; ai < matchingAsks.Count; ai++) localAvail += matchingAsks[ai].Quantity;
                MarketListingRow bestAsk = matchingAsks.Count > 0 ? matchingAsks[0] : null;
                ulong? bestListingId = (bestAsk != null && bestAsk.ListingId > 0UL) ? (ulong?)bestAsk.ListingId : null;
                long? bestAskUnit = bestAsk != null ? (long?)bestAsk.UnitPriceMinor : LowestLocalAskForGood(trade, slug);

                long? estCost = 0L;
                if (netShort > 0)
                {
                    if (matchingAsks.Count > 0)
                    {
                        int rem = netShort;
                        long sum = 0L;
                        for (int ai = 0; ai < matchingAsks.Count && rem > 0; ai++)
                        {
                            int take = Math.Min(rem, matchingAsks[ai].Quantity);
                            sum += take * matchingAsks[ai].UnitPriceMinor;
                            rem -= take;
                        }
                        if (rem > 0 && bestAsk != null) sum += rem * bestAsk.UnitPriceMinor;
                        estCost = sum;
                    }
                    else if (bestAskUnit.HasValue)
                    {
                        estCost = bestAskUnit.Value * netShort;
                    }
                    else
                    {
                        estCost = null;
                    }
                }

                if (!estCost.HasValue) costKnown = false;
                else costSum += estCost.Value;

                int qQty = (netShort > 0 && bestAsk != null) ? Math.Max(1, Math.Min(netShort, bestAsk.Quantity)) : 0;
                string mqCmd = (bestListingId.HasValue && qQty > 0) ? $"+market/quote {bestListingId.Value}={qQty}" : string.Empty;

                plan.ConsolidatedShortfalls.Add(new IndustryQueueMaterialShortfall
                {
                    GoodId = slug,
                    TotalNeededQty = totalNeeded,
                    StowedQty = haveQty,
                    NetShortfallQty = netShort,
                    BestAskListingId = bestListingId,
                    BestAskUnitMinor = bestAskUnit,
                    LocalAvailableQty = localAvail,
                    EstimatedBuyCostMinor = estCost,
                    QuoteQty = qQty,
                    MarketQuoteCommand = mqCmd
                });
            }

            plan.ConsolidatedShortfalls.Sort((a, b) =>
            {
                int cmp = b.NetShortfallQty.CompareTo(a.NetShortfallQty);
                return cmp != 0 ? cmp : b.TotalNeededQty.CompareTo(a.TotalNeededQty);
            });
            plan.TotalEstimatedShortfallCostMinor = costKnown ? (long?)costSum : null;
            plan.CreditShortfallMinor = plan.TotalEstimatedShortfallCostMinor.HasValue
                ? Math.Max(0L, plan.TotalEstimatedShortfallCostMinor.Value - creditsMinor)
                : 0L;
            plan.Affordable = plan.TotalEstimatedShortfallCostMinor.HasValue && plan.CreditShortfallMinor == 0L;
            return plan;
        }

        public static List<MarketMakerSpreadRow> BuildMarketMakerSpreadAdvisor(
            TacSimTradeAndShipState trade,
            int maxRows = 6)
        {
            var rows = new List<MarketMakerSpreadRow>();
            if (trade?.Listings == null || trade.Listings.Count == 0) return rows;

            var stowed = CollectStowedQuantities(trade);
            long creditsMinor = Math.Max(0L, trade.CreditsMinor);
            long maxKg = trade.HoldMassLimitKg > 0L ? trade.HoldMassLimitKg : (trade.HoldMassLimitTonnes > 0 ? trade.HoldMassLimitTonnes * 1000L : 100000L);
            long usedKg = trade.HoldMassKg > 0L ? trade.HoldMassKg : trade.HoldMassTonnes * 1000L;
            int freeMassT = Math.Max(1, (int)(Math.Max(1000L, maxKg - usedKg) / 1000L));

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
                int spreadPct = (int)Math.Round(spread * 100.0 / Math.Max(1L, bid.HighestMinor));
                long tick = spread >= 400L ? 100L : Math.Max(1L, spread / 4L);
                long sugBid = bid.HighestMinor + tick;
                long sugAsk = ask.LowestMinor - tick;
                if (sugAsk <= sugBid) continue;

                long flipMargin = sugAsk - sugBid;
                int flipRoi = (int)Math.Round(flipMargin * 100.0 / Math.Max(1L, sugBid));
                stowed.TryGetValue(slug, out int stowedQty);
                int affordQty = creditsMinor > 0L ? Math.Max(1, (int)Math.Min(int.MaxValue, creditsMinor / sugBid)) : 10;
                int recBidQty = Math.Max(1, Math.Min(25, Math.Min(freeMassT, affordQty)));
                long estProfit = flipMargin * Math.Max(1, stowedQty > 0 ? stowedQty : recBidQty);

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

        private static readonly Dictionary<string, string> PreflightDestLabels =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "ceres", "Ceres Freeport" },
                { "stickney", "Stickney Yards" },
                { "luna", "Luna Aitken" },
                { "deimos", "Deimos Voltaire" },
                { "titan", "Titan Ligeia" },
                { "rheasilvia", "Vesta Rheasilvia" },
                { "commons", "Freeport Commons" },
                { "occator", "Occator Rim" },
                { "isidis", "Isidis Drop" }
            };

        public static VoyagePreflightChecklist BuildVoyagePreflightChecklist(
            TacSimTradeAndShipState trade,
            string destPortId,
            ParsedBayReport bay = null,
            int crewCount = 1,
            bool roundTripReserve = true,
            string fallbackHullRef = null)
        {
            string originHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(trade?.ActiveVenue) ? trade.ActiveVenue : trade?.ShipDockedPort);
            if (string.IsNullOrEmpty(originHub)) originHub = "ceres";
            string rawDest = NormalizeCorridorHubId(destPortId);
            string destHub = (!string.IsNullOrEmpty(rawDest) && rawDest != originHub)
                ? rawDest
                : (originHub == "ceres" ? "stickney" : "ceres");
            string destName = PreflightDestLabels.TryGetValue(destHub, out string lbl) ? lbl : destHub;
            int safeCrew = Math.Max(1, Math.Min(16, crewCount));
            long creditsMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;

            var profile = EstimateRoundTripFlightProfile(originHub, destHub);
            int estDays = roundTripReserve ? profile.RoundTripDays : Math.Max(1, (profile.RoundTripDays + 1) / 2);
            int reqProp = roundTripReserve ? profile.PropTonnes : Math.Max(1, (profile.PropTonnes + 1) / 2);
            int reqProv = estDays * safeCrew;

            int haveProp = trade != null ? Math.Max(0, trade.TankTonnes) : 0;
            int maxProp = (trade != null && trade.TankLimitTonnes > 0) ? trade.TankLimitTonnes : 80;
            int missProp = Math.Max(0, reqProp - haveProp);

            int haveProv = trade != null ? Math.Max(0, trade.StoresCrewDays) : 0;
            int maxProv = (trade != null && trade.StoresLimitCrewDays > 0) ? trade.StoresLimitCrewDays : 120;
            int missProv = Math.Max(0, reqProv - haveProv);

            MarketListingRow FindBestAsk(string slug)
            {
                MarketListingRow best = null;
                if (trade?.Listings == null) return null;
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var r = trade.Listings[i];
                    if (r == null || r.IsWantedBid || r.Quantity <= 0 || r.UnitPriceMinor <= 0L) continue;
                    if (NormalizeGoodSlug(!string.IsNullOrEmpty(r.GoodCode) ? r.GoodCode : r.ItemName) != slug) continue;
                    if (best == null || r.UnitPriceMinor < best.UnitPriceMinor) best = r;
                }
                return best;
            }

            var propAsk = FindBestAsk("propellant");
            long propUnit = propAsk != null ? propAsk.UnitPriceMinor : DefaultPropellantUnitMinor;
            long propCost = missProp * propUnit;
            ulong? propListingId = (propAsk != null && propAsk.ListingId > 0UL) ? (ulong?)propAsk.ListingId : null;
            int propQuoteQty = (missProp > 0 && propAsk != null) ? Math.Max(1, Math.Min(missProp, propAsk.Quantity)) : 0;
            string propQuoteCmd = (propListingId.HasValue && propQuoteQty > 0) ? $"+market/quote {propListingId.Value}={propQuoteQty}" : string.Empty;

            var provAsk = FindBestAsk("provisions");
            long provUnit = provAsk != null ? provAsk.UnitPriceMinor : DefaultProvisionsUnitMinor;
            long provCost = missProv * provUnit;
            ulong? provListingId = (provAsk != null && provAsk.ListingId > 0UL) ? (ulong?)provAsk.ListingId : null;
            int provQuoteQty = (missProv > 0 && provAsk != null) ? Math.Max(1, Math.Min(missProv, provAsk.Quantity)) : 0;
            string provQuoteCmd = (provListingId.HasValue && provQuoteQty > 0) ? $"+market/quote {provListingId.Value}={provQuoteQty}" : string.Empty;

            long totalTopUp = propCost + provCost;
            long creditShort = Math.Max(0L, totalTopUp - creditsMinor);
            bool affordable = creditShort == 0L;

            bool hullDamaged = bay != null && bay.HasReport && bay.HasDamage;
            bool ordnanceShort = bay != null && bay.HasReport && bay.HasShortAmmo;
            string hullRef = !string.IsNullOrEmpty(bay?.HullRef) ? bay.HullRef : (fallbackHullRef ?? string.Empty);

            string status = "ready";
            string statusLabel = "Cleared to Depart";
            if (totalTopUp > 0L && !affordable)
            {
                status = "short_credits";
                statusLabel = "Short Credits";
            }
            else if (missProp > 0 || missProv > 0)
            {
                status = "needs_supplies";
                statusLabel = "Top Up Supplies";
            }
            else if (hullDamaged || ordnanceShort)
            {
                status = "needs_repair";
                statusLabel = "Repair Recommended";
            }

            return new VoyagePreflightChecklist
            {
                OriginPortId = originHub,
                DestPortId = destHub,
                DestPortName = destName,
                RoundTripReserve = roundTripReserve,
                CrewCount = safeCrew,
                EstTransitDays = estDays,
                HavePropellantTonnes = haveProp,
                MaxPropellantTonnes = maxProp,
                RequiredPropellantTonnes = reqProp,
                MissingPropellantTonnes = missProp,
                PropellantAskListingId = propListingId,
                PropellantTopUpCostMinor = propCost,
                PropellantQuoteCommand = propQuoteCmd,
                HaveProvisionsDays = haveProv,
                MaxProvisionsDays = maxProv,
                RequiredProvisionsDays = reqProv,
                MissingProvisionsDays = missProv,
                ProvisionsAskListingId = provListingId,
                ProvisionsTopUpCostMinor = provCost,
                ProvisionsQuoteCommand = provQuoteCmd,
                TotalTopUpCostMinor = totalTopUp,
                CreditsMinor = creditsMinor,
                Affordable = affordable,
                CreditShortfallMinor = creditShort,
                HullDamaged = hullDamaged,
                OrdnanceShort = ordnanceShort,
                Status = status,
                StatusLabel = statusLabel,
                PlotRouteCommand = CorridorVenueWordSet.Contains(destHub) ? $"+ship/plan {destHub}" : string.Empty,
                InspectBayCommand = (hullDamaged && !string.IsNullOrEmpty(hullRef)) ? $"+bay {hullRef}" : string.Empty,
                RearmBayCommand = (ordnanceShort && !string.IsNullOrEmpty(hullRef)) ? $"+bay/order {hullRef}=rearm" : string.Empty
            };
        }

        public static DebtSolvencyPlan BuildDebtSolvencyPlan(
            IReadOnlyList<ParsedDebtCard> debts,
            TacSimTradeAndShipState trade,
            IReadOnlyList<RoundTripCircuitRow> circuits = null)
        {
            long creditsMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;
            long lockerArrears = (trade != null && trade.PortLockerOpen) ? Math.Max(0L, trade.PortLockerArrearsMinor) : 0L;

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
                    long amt = ParseBayQuoteCreditsMinor(d.AmountText);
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

            RoundTripCircuitRow top = (circuits != null && circuits.Count > 0 && circuits[0].NetTakeHomeMinor > 0L) ? circuits[0] : null;
            int? trips = null;
            int? estDays = null;
            if (totalOblig > 0L)
            {
                if (shortToFree == 0L)
                {
                    trips = 0;
                    estDays = 0;
                }
                else if (top != null && top.NetTakeHomeMinor > 0L)
                {
                    trips = (int)((shortToFree + top.NetTakeHomeMinor - 1L) / top.NetTakeHomeMinor);
                    estDays = trips.Value * top.RoundTripIcDays;
                }
            }

            string status = "debt_free";
            string statusLabel = "Debt Free";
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
            plan.TripsToDebtFree = trips;
            plan.EstIcDaysToDebtFree = estDays;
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
                int byCred = remCredits > 0L ? (int)Math.Min(int.MaxValue, remCredits / Math.Max(1L, c.AskMinor)) : bookLeft;
                int add = Math.Max(0, Math.Min(want, Math.Min(bookLeft, Math.Min(remMassT, Math.Min(byVol, byCred)))));
                if (add <= 0) return;
                trial.Qtys[idx] = already + add;
                remMassT -= add;
                remVolL -= (long)add * c.VolL;
                if (remCredits > 0L) remCredits -= add * c.AskMinor;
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
            long reservedCreditsMinor = 0L)
        {
            string originHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(trade?.ActiveVenue) ? trade.ActiveVenue : trade?.ShipDockedPort);
            if (string.IsNullOrEmpty(originHub)) originHub = "ceres";
            string rawDest = NormalizeCorridorHubId(destPortId);
            string destHub = (!string.IsNullOrEmpty(rawDest) && rawDest != originHub)
                ? rawDest
                : (originHub == "ceres" ? "stickney" : "ceres");
            string destName = PreflightDestLabels.TryGetValue(destHub, out string lbl) ? lbl : destHub;

            long maxKg = (trade != null && trade.HoldMassLimitKg > 0L)
                ? trade.HoldMassLimitKg
                : (trade != null && trade.HoldMassLimitTonnes > 0 ? trade.HoldMassLimitTonnes * 1000L : 100000L);
            long usedKg = (trade != null && trade.HoldMassKg > 0L)
                ? trade.HoldMassKg
                : (trade != null ? trade.HoldMassTonnes * 1000L : 0L);
            long freeMassKg = Math.Max(0L, maxKg - usedKg - Math.Max(0L, reservedMassKg));
            int freeMassT = (int)(freeMassKg / 1000L);

            long maxVolL = (trade != null && trade.HoldVolumeLimitL > 0L)
                ? trade.HoldVolumeLimitL
                : (trade != null && trade.HoldVolumeLimitM3 > 0f ? (long)Math.Round(trade.HoldVolumeLimitM3 * 1000f) : 120000L);
            long usedVolL = (trade != null && trade.HoldVolumeL > 0L)
                ? trade.HoldVolumeL
                : (trade != null ? (long)Math.Round(trade.HoldVolumeM3 * 1000f) : 0L);
            long freeVolL = Math.Max(0L, maxVolL - usedVolL - Math.Max(0L, reservedMassKg));
            long availCredits = Math.Max(0L, (trade != null ? trade.CreditsMinor : 0L) - Math.Max(0L, reservedCreditsMinor));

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
                        int maxQty = Math.Min(ask.Qty, q.BidQuantity > 0 ? q.BidQuantity : ask.Qty);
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
                AvailableCreditsMinor = availCredits,
                UsedMassKg = (long)bestTrial.MassT * 1000L,
                UsedVolumeL = bestTrial.VolL,
                MassUtilizationPct = freeMassKg > 0L ? Math.Min(100, (int)Math.Round(bestTrial.MassT * 1000.0 * 100.0 / freeMassKg)) : 0,
                VolumeUtilizationPct = freeVolL > 0L ? Math.Min(100, (int)Math.Round(bestTrial.VolL * 100.0 / freeVolL)) : 0,
                TotalSpendMinor = bestTrial.Spend,
                TotalExpectedProfitMinor = bestTrial.Profit,
                SingleGoodBestProfitMinor = singleBestProfit,
                MixProfitBonusMinor = Math.Max(0L, bestTrial.Profit - singleBestProfit),
                PlotRouteCommand = CorridorVenueWordSet.Contains(destHub) ? $"+ship/plan {destHub}" : string.Empty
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

        private static readonly Regex RxJobHaulTonnes = new Regex(@"\b(\d+)\s*t\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static bool JobMatchesDestinationHub(string subject, string destHub)
        {
            string s = (subject ?? string.Empty).ToLowerInvariant();
            if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(destHub)) return false;
            if (s.Contains(destHub)) return true;
            var aliases = CorridorEndpointAliases(destHub);
            for (int i = 0; i < aliases.Length; i++)
                if (s.Contains(aliases[i])) return true;
            if (destHub == "ceres" && s.Contains("freeport")) return true;
            if (destHub == "stickney" && s.Contains("phobos")) return true;
            return false;
        }

        public static JobAndTradeStackPlan BuildJobAndTradeStackPlan(
            IReadOnlyList<ParsedJobBoardCard> jobs,
            TacSimTradeAndShipState trade,
            string destPortId = null)
        {
            string originHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(trade?.ActiveVenue) ? trade.ActiveVenue : trade?.ShipDockedPort);
            if (string.IsNullOrEmpty(originHub)) originHub = "ceres";
            string rawDest = NormalizeCorridorHubId(destPortId);
            string destHub = (!string.IsNullOrEmpty(rawDest) && rawDest != originHub)
                ? rawDest
                : (originHub == "ceres" ? "stickney" : "ceres");
            string destName = PreflightDestLabels.TryGetValue(destHub, out string lbl) ? lbl : destHub;

            long maxKg = (trade != null && trade.HoldMassLimitKg > 0L)
                ? trade.HoldMassLimitKg
                : (trade != null && trade.HoldMassLimitTonnes > 0 ? trade.HoldMassLimitTonnes * 1000L : 100000L);
            long usedKg = (trade != null && trade.HoldMassKg > 0L)
                ? trade.HoldMassKg
                : (trade != null ? trade.HoldMassTonnes * 1000L : 0L);
            long freeMassKg = Math.Max(0L, maxKg - usedKg);
            long creditsMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;

            var matching = new List<StackedDestinationJob>();
            if (jobs != null)
            {
                for (int i = 0; i < jobs.Count; i++)
                {
                    var j = jobs[i];
                    if (j == null || !JobMatchesDestinationHub(j.Subject, destHub)) continue;
                    long payMinor = ParseBayQuoteCreditsMinor(j.PayText);
                    long bondMinor = !string.IsNullOrEmpty(j.BondText) ? ParseBayQuoteCreditsMinor(j.BondText) : 0L;
                    long resKg = 0L;
                    if (string.Equals(j.Kind, "haul", StringComparison.OrdinalIgnoreCase))
                    {
                        var tm = RxJobHaulTonnes.Match(j.Subject ?? string.Empty);
                        if (tm.Success && int.TryParse(tm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int t))
                            resKg = t * 1000L;
                    }
                    string cmd = !string.IsNullOrEmpty(j.PrimaryCommand) ? j.PrimaryCommand : j.TakeCommand;
                    matching.Add(new StackedDestinationJob
                    {
                        Key = !string.IsNullOrEmpty(cmd) ? cmd : $"{j.Kind}_{i}",
                        Kind = j.Kind,
                        Subject = j.Subject,
                        PayText = j.PayText,
                        PayMinor = payMinor,
                        BondMinor = bondMinor,
                        ReservedMassKg = resKg,
                        PrimaryLabel = j.PrimaryLabel,
                        PrimaryCommand = cmd
                    });
                }
            }
            matching.Sort((a, b) => b.PayMinor.CompareTo(a.PayMinor));

            var plan = new JobAndTradeStackPlan
            {
                DestPortId = destHub,
                DestPortName = destName,
                RefreshJobsCommand = "+market/jobs"
            };

            long remMassKg = freeMassKg;
            long remCred = creditsMinor;
            for (int i = 0; i < matching.Count; i++)
            {
                var job = matching[i];
                if (job.ReservedMassKg > remMassKg) continue;
                if (creditsMinor > 0L && job.BondMinor > remCred) continue;
                plan.StackedJobs.Add(job);
                remMassKg -= job.ReservedMassKg;
                if (creditsMinor > 0L) remCred -= job.BondMinor;
                plan.GuaranteedJobPayMinor += job.PayMinor;
                plan.ReservedJobMassKg += job.ReservedMassKg;
                plan.ReservedJobBondMinor += job.BondMinor;
            }

            plan.MatchedJobCount = plan.StackedJobs.Count;
            plan.RemainingCargoMix = BuildOptimalCargoMixPlan(trade, destHub, plan.ReservedJobMassKg, plan.ReservedJobBondMinor);
            plan.SpeculativeCargoProfitMinor = plan.RemainingCargoMix.TotalExpectedProfitMinor;
            plan.CombinedVoyageGrossMinor = plan.GuaranteedJobPayMinor + plan.SpeculativeCargoProfitMinor;
            return plan;
        }

        // ── Wave OZ: Facility Capacity & Work-Order Margin Router + Salvage & Restored Hull Deal Advisor ──

        public static FacilityWorkOrderRouterPlan BuildFacilityWorkOrderRouter(ParsedFacilityWorkOrderDesk desk)
        {
            var plan = new FacilityWorkOrderRouterPlan();
            var facilities = desk != null ? desk.Facilities : null;
            var workOrders = desk != null ? desk.WorkOrders : null;

            int totalSlots = 0;
            int availSlots = 0;
            if (facilities != null)
            {
                for (int i = 0; i < facilities.Count; i++)
                {
                    var f = facilities[i];
                    if (f == null) continue;
                    int maxS = Math.Max(0, f.MaxSlots);
                    int availS = Math.Max(0, Math.Min(maxS, f.AvailableSlots));
                    totalSlots += maxS;
                    availSlots += availS;
                    int usedS = Math.Max(0, maxS - availS);
                    var row = new RankedFacilitySlotRow
                    {
                        Id = f.Id,
                        MaxSlots = maxS,
                        AvailableSlots = availS,
                        UtilizationPct = maxS > 0 ? Math.Min(100, (int)Math.Round(usedS * 100.0 / maxS)) : 0,
                        MarginPermille = f.MarginPermille,
                        CustomersText = f.CustomersText,
                        Owner = f.Owner,
                        HasOpenSlot = availS > 0,
                        ShowCommand = f.ShowCommand
                    };
                    if (f.Capabilities != null) row.Capabilities.AddRange(f.Capabilities);
                    plan.RankedFacilities.Add(row);
                }
            }

            plan.RankedFacilities.Sort((a, b) =>
            {
                if (a.HasOpenSlot != b.HasOpenSlot) return a.HasOpenSlot ? -1 : 1;
                int aM = a.MarginPermille ?? int.MaxValue;
                int bM = b.MarginPermille ?? int.MaxValue;
                if (aM != bM) return aM.CompareTo(bM);
                return b.AvailableSlots.CompareTo(a.AvailableSlots);
            });

            ParsedWorkOrderRow readyWo = null;
            ParsedWorkOrderRow draftWo = null;
            if (workOrders != null)
            {
                for (int i = 0; i < workOrders.Count; i++)
                {
                    var wo = workOrders[i];
                    if (wo == null || wo.IsTerminal) continue;
                    plan.ActiveWorkOrderCount++;
                    if (wo.IsReadyOrCompleted)
                    {
                        plan.ReadyWorkOrderCount++;
                        if (readyWo == null) readyWo = wo;
                    }
                    if (wo.IsDraft)
                    {
                        plan.DraftWorkOrderCount++;
                        if (draftWo == null) draftWo = wo;
                    }
                    if (wo.IsInterrupted) plan.InterruptedWorkOrderCount++;
                }
            }

            if (readyWo != null && !string.IsNullOrEmpty(readyWo.DeliverCommand))
            {
                plan.PriorityActionLabel = $"Deliver {readyWo.Id}";
                plan.PriorityActionCommand = readyWo.DeliverCommand;
                plan.PriorityRequiresConfirm = false;
            }
            else if (draftWo != null && !string.IsNullOrEmpty(draftWo.SubmitCommand) && !string.IsNullOrEmpty(draftWo.QuoteSummary))
            {
                plan.PriorityActionLabel = $"Submit {draftWo.Id}";
                plan.PriorityActionCommand = draftWo.SubmitCommand;
                plan.PriorityRequiresConfirm = true;
            }
            else if (draftWo != null && !string.IsNullOrEmpty(draftWo.QuoteCommand))
            {
                plan.PriorityActionLabel = $"Quote {draftWo.Id}";
                plan.PriorityActionCommand = draftWo.QuoteCommand;
                plan.PriorityRequiresConfirm = false;
            }

            RankedFacilitySlotRow bestOpen = null;
            for (int i = 0; i < plan.RankedFacilities.Count; i++)
            {
                if (plan.RankedFacilities[i].HasOpenSlot)
                {
                    bestOpen = plan.RankedFacilities[i];
                    break;
                }
            }
            if (bestOpen == null && plan.RankedFacilities.Count > 0) bestOpen = plan.RankedFacilities[0];

            int usedTotal = Math.Max(0, totalSlots - availSlots);
            plan.FacilityCount = plan.RankedFacilities.Count;
            plan.TotalSlots = totalSlots;
            plan.AvailableSlots = availSlots;
            plan.SaturationPct = totalSlots > 0 ? Math.Min(100, (int)Math.Round(usedTotal * 100.0 / totalSlots)) : 0;
            plan.BestFacilityId = bestOpen != null ? bestOpen.Id : string.Empty;
            plan.BestFacilityMarginPermille = bestOpen != null ? bestOpen.MarginPermille : null;
            return plan;
        }

        private static readonly (string[] Keywords, string RecipeId)[] HullNameToYardRecipe =
        {
            (new[] { "dray-p", "dray_p", "prospector dray" }, "dray_p"),
            (new[] { "dray" }, "dray"),
            (new[] { "prospector" }, "tv_prospector"),
            (new[] { "escort" }, "tv_escort"),
            (new[] { "tender" }, "tv_tender"),
            (new[] { "wrecker" }, "tv_wrecker"),
            (new[] { "scout" }, "scout_mk1"),
            (new[] { "laser" }, "line_tank_laser"),
            (new[] { "thermal" }, "line_tank_thermal"),
            (new[] { "eccm" }, "line_tank_eccm"),
            (new[] { "ecm" }, "line_tank_ecm"),
            (new[] { "line tank", "line_tank" }, "line_tank"),
            (new[] { "heavy" }, "heavy_mk1"),
            (new[] { "biped mk2", "biped_mk2", "mk2 biped" }, "biped_mk2"),
            (new[] { "biped" }, "biped_mk1"),
            (new[] { "crawler" }, "tycho_crawler"),
            (new[] { "lifter" }, "tycho_lifter")
        };

        private static IndustryCatalogEntry MatchYardRecipeForHullName(string hullName)
        {
            string s = (hullName ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s)) return null;
            for (int i = 0; i < HullNameToYardRecipe.Length; i++)
            {
                var entry = HullNameToYardRecipe[i];
                for (int k = 0; k < entry.Keywords.Length; k++)
                {
                    if (s.Contains(entry.Keywords[k]))
                    {
                        for (int y = 0; y < YardCatalog.Length; y++)
                        {
                            if (string.Equals(YardCatalog[y].Id, entry.RecipeId, StringComparison.OrdinalIgnoreCase))
                                return YardCatalog[y];
                        }
                    }
                }
            }
            return null;
        }

        public static SalvagePortfolioAdvisorPlan BuildSalvagePortfolioAdvisor(
            ParsedSalvageDesk salvageDesk,
            TacSimTradeAndShipState trade)
        {
            var plan = new SalvagePortfolioAdvisorPlan();
            long creditsMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;

            if (salvageDesk != null && salvageDesk.Claims != null)
            {
                for (int i = 0; i < salvageDesk.Claims.Count; i++)
                {
                    var cl = salvageDesk.Claims[i];
                    if (cl == null) continue;
                    if (!cl.IsFiled) plan.UnfiledClaimCount++;
                    else if (cl.ContestCount > 0) plan.ContestedClaimCount++;
                    else plan.UncontestedFiledCount++;

                    string urgency = !cl.IsFiled
                        ? "Unfiled Wreck"
                        : (cl.ContestCount > 0 ? $"Contested ({cl.ContestCount})" : "Uncontested Filed");

                    plan.Claims.Add(new SalvageClaimActionRow
                    {
                        HullId = cl.HullId,
                        HullRef = cl.HullRef,
                        HullName = cl.HullName,
                        Site = cl.Site,
                        IsFiled = cl.IsFiled,
                        ContestCount = cl.ContestCount,
                        UrgencyLabel = urgency,
                        InspectCommand = $"+salvage/inspect {cl.HullRef}",
                        ClaimCommand = !cl.IsFiled ? $"+salvage/claim {cl.HullRef}" : string.Empty,
                        BlackBoxCommand = $"+hull/box {cl.HullRef}"
                    });
                }
            }

            plan.Claims.Sort((a, b) =>
            {
                if (a.IsFiled != b.IsFiled) return a.IsFiled ? 1 : -1;
                return b.ContestCount.CompareTo(a.ContestCount);
            });

            long alloyRefMinor = LowestLocalAskForGood(trade, "structural_alloys") ?? 40000L;
            long partsRefMinor = LowestLocalAskForGood(trade, "industrial_parts") ?? 40000L;

            if (salvageDesk != null && salvageDesk.ForSaleHulls != null)
            {
                for (int i = 0; i < salvageDesk.ForSaleHulls.Count; i++)
                {
                    var h = salvageDesk.ForSaleHulls[i];
                    if (h == null) continue;
                    long priceMinor = ParseBayQuoteCreditsMinor(h.PriceText);
                    bool affordable = priceMinor > 0L && creditsMinor >= priceMinor;
                    if (affordable) plan.AffordableDealCount++;

                    var matchedYard = MatchYardRecipeForHullName(h.HullName);
                    long? estNewBuild = null;
                    if (matchedYard != null)
                    {
                        var inputs = ParseRecipeInputsSummary(matchedYard.InputsSummary);
                        long matCost = 0L;
                        for (int ii = 0; ii < inputs.Count; ii++)
                        {
                            var ing = inputs[ii];
                            long unit = ing.GoodId == "structural_alloys"
                                ? alloyRefMinor
                                : (ing.GoodId == "industrial_parts"
                                    ? partsRefMinor
                                    : (LowestLocalAskForGood(trade, ing.GoodId) ?? 40000L));
                            matCost += unit * ing.QtyPerBatch;
                        }
                        estNewBuild = matCost;
                    }

                    long? savings = (estNewBuild.HasValue && priceMinor > 0L)
                        ? (long?)(estNewBuild.Value - priceMinor)
                        : null;

                    string verdict = "unmatched";
                    string verdictLabel = "Market Listing";
                    if (savings.HasValue && estNewBuild.HasValue && estNewBuild.Value > 0L)
                    {
                        int ratioPct = (int)Math.Round(priceMinor * 100.0 / estNewBuild.Value);
                        if (ratioPct <= 90)
                        {
                            verdict = "bargain";
                            verdictLabel = "Bargain Hull";
                        }
                        else if (ratioPct <= 115)
                        {
                            verdict = "fair";
                            verdictLabel = "Fair Value";
                        }
                        else
                        {
                            verdict = "premium";
                            verdictLabel = "Premium Price";
                        }
                    }

                    plan.ForSaleDeals.Add(new RestoredHullDealRow
                    {
                        HullId = h.HullId,
                        HullRef = h.HullRef,
                        HullName = h.HullName,
                        House = h.House,
                        Port = h.Port,
                        PriceText = h.PriceText,
                        PriceMinor = priceMinor,
                        MatchedYardRecipeId = matchedYard != null ? matchedYard.Id : string.Empty,
                        MatchedYardWorkUnits = matchedYard != null ? matchedYard.WorkUnits : 0,
                        EstNewBuildMaterialMinor = estNewBuild,
                        SavingsVsNewBuildMinor = savings,
                        AffordableNow = affordable,
                        DealVerdict = verdict,
                        DealLabel = verdictLabel,
                        PreviewCommand = h.PreviewCommand,
                        BuyCommand = h.BuyCommand
                    });
                }
            }

            plan.ForSaleDeals.Sort((a, b) =>
            {
                long aSav = a.SavingsVsNewBuildMinor ?? long.MinValue;
                long bSav = b.SavingsVsNewBuildMinor ?? long.MinValue;
                if (aSav != bSav) return bSav.CompareTo(aSav);
                return a.PriceMinor.CompareTo(b.PriceMinor);
            });

            plan.ClaimCount = plan.Claims.Count;
            plan.ForSaleCount = plan.ForSaleDeals.Count;
            plan.BestDealHullRef = plan.ForSaleDeals.Count > 0 ? plan.ForSaleDeals[0].HullRef : string.Empty;
            return plan;
        }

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
            Dictionary<string, Dictionary<string, PortAskQuoteEntry>> asksByPort,
            Dictionary<string, Dictionary<string, PortBidQuoteEntry>> bidsByPort,
            int massTonnes,
            long volLiters,
            long creditsMinor)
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
                int bookCap = Math.Min(ask.AskQty, bid.BidQty > 0 ? bid.BidQty : ask.AskQty);
                var clamped = ClampCircuitLegQuantity(slug, ask.AskMinor, bookCap, massTonnes, volLiters, creditsMinor);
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
            int crewCount = 1,
            int maxRows = 4)
        {
            var loops = new List<TriangleTradeLoopRow>();
            if (trade?.BulletinByGood == null || trade.BulletinByGood.Count == 0) return loops;

            string originHub = NormalizeCorridorHubId(!string.IsNullOrEmpty(trade.ActiveVenue) ? trade.ActiveVenue : trade.ShipDockedPort);
            if (string.IsNullOrEmpty(originHub)) originHub = "ceres";
            string originPortName = !string.IsNullOrEmpty(trade.ShipDockedPort)
                ? trade.ShipDockedPort
                : (PreflightDestLabels.TryGetValue(originHub, out string olbl) ? olbl : originHub);

            long creditsMinor = Math.Max(0L, trade.CreditsMinor);
            int safeCrew = Math.Max(1, Math.Min(16, crewCount));

            long maxKg = trade.HoldMassLimitKg > 0L
                ? trade.HoldMassLimitKg
                : (trade.HoldMassLimitTonnes > 0 ? trade.HoldMassLimitTonnes * 1000L : 100000L);
            long usedKg = trade.HoldMassKg > 0L ? trade.HoldMassKg : trade.HoldMassTonnes * 1000L;
            int freeMassTonnes = Math.Max(1, (int)(Math.Max(1000L, maxKg - usedKg) / 1000L));
            int fullMassTonnes = Math.Max(1, (int)(Math.Max(1000L, maxKg) / 1000L));

            long maxVolL = trade.HoldVolumeLimitL > 0L
                ? trade.HoldVolumeLimitL
                : (trade.HoldVolumeLimitM3 > 0f ? (long)Math.Round(trade.HoldVolumeLimitM3 * 1000f) : 120000L);
            long usedVolL = trade.HoldVolumeL > 0L ? trade.HoldVolumeL : (long)Math.Round(trade.HoldVolumeM3 * 1000f);
            long freeVolLiters = Math.Max(1000L, maxVolL - usedVolL);
            long fullVolLiters = Math.Max(1000L, maxVolL);

            long propAskUnit = LowestLocalAskForGood(trade, "propellant") ?? DefaultPropellantUnitMinor;
            long provAskUnit = LowestLocalAskForGood(trade, "provisions") ?? DefaultProvisionsUnitMinor;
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
                        : (PreflightDestLabels.TryGetValue(pHub, out string plbl) ? plbl : pHub);
                    if (!portNames.ContainsKey(pHub)) portNames[pHub] = pName;

                    if (q.BestAskMinor.HasValue && q.BestAskMinor.Value > 0L)
                    {
                        SetAsk(pHub, slug, new PortAskQuoteEntry
                        {
                            AskMinor = q.BestAskMinor.Value,
                            AskQty = Math.Max(1, q.AskQuantity > 0 ? q.AskQuantity : 50),
                            ListingId = null,
                            Label = label
                        });
                    }
                    if (q.BestBidMinor.HasValue && q.BestBidMinor.Value > 0L)
                    {
                        SetBid(pHub, slug, new PortBidQuoteEntry
                        {
                            BidMinor = q.BestBidMinor.Value,
                            BidQty = Math.Max(1, q.BidQuantity > 0 ? q.BidQuantity : 50)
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
                    asksByPort, bidsByPort, freeMassTonnes, freeVolLiters, creditsMinor);
                if (leg1 == null) continue;

                for (int ci = 0; ci < remoteHubs.Count; ci++)
                {
                    if (ci == bi) continue;
                    string portC = remoteHubs[ci];
                    string portCName = portNames[portC];

                    long cashAfter1 = creditsMinor > 0L ? creditsMinor + leg1.LegGrossProfitMinor : 0L;
                    var leg2 = PickBestTriangleLeg(
                        portB, portBName, portC, portCName,
                        asksByPort, bidsByPort, fullMassTonnes, fullVolLiters, cashAfter1);
                    long cashAfter2 = creditsMinor > 0L ? cashAfter1 + (leg2 != null ? leg2.LegGrossProfitMinor : 0L) : 0L;
                    var leg3 = PickBestTriangleLeg(
                        portC, portCName, originHub, originPortName,
                        asksByPort, bidsByPort, fullMassTonnes, fullVolLiters, cashAfter2);

                    int loadedLegs = 1 + (leg2 != null ? 1 : 0) + (leg3 != null ? 1 : 0);
                    if (loadedLegs < 2) continue;

                    var p1 = EstimateRoundTripFlightProfile(originHub, portB);
                    var p2 = EstimateRoundTripFlightProfile(portB, portC);
                    var p3 = EstimateRoundTripFlightProfile(portC, originHub);
                    int totalDays =
                        Math.Max(1, (int)Math.Round(p1.RoundTripDays / 2.0, MidpointRounding.AwayFromZero)) +
                        Math.Max(1, (int)Math.Round(p2.RoundTripDays / 2.0, MidpointRounding.AwayFromZero)) +
                        Math.Max(1, (int)Math.Round(p3.RoundTripDays / 2.0, MidpointRounding.AwayFromZero));
                    int totalProp =
                        Math.Max(1, (int)Math.Round(p1.PropTonnes / 2.0, MidpointRounding.AwayFromZero)) +
                        Math.Max(1, (int)Math.Round(p2.PropTonnes / 2.0, MidpointRounding.AwayFromZero)) +
                        Math.Max(1, (int)Math.Round(p3.PropTonnes / 2.0, MidpointRounding.AwayFromZero));
                    int totalProv = totalDays * safeCrew;
                    long opCost = totalProp * propAskUnit + totalProv * provAskUnit;

                    long grossProfit = leg1.LegGrossProfitMinor +
                                       (leg2 != null ? leg2.LegGrossProfitMinor : 0L) +
                                       (leg3 != null ? leg3.LegGrossProfitMinor : 0L);
                    long shareDed = (activeSharePermille > 0 && grossProfit > 0L)
                        ? (long)Math.Round(grossProfit * activeSharePermille / 1000.0, MidpointRounding.AwayFromZero)
                        : 0L;
                    long netProfit = grossProfit - opCost - shareDed;
                    long netPerDay = (long)Math.Round((double)netProfit / Math.Max(1, totalDays), MidpointRounding.AwayFromZero);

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
                        TotalIcDays = totalDays,
                        EstPropellantTonnes = totalProp,
                        EstProvisionsCrewDays = totalProv,
                        OperatingCostMinor = opCost,
                        GrossLoopProfitMinor = grossProfit,
                        CoopSharePermille = activeSharePermille,
                        CoopShareDeductionMinor = shareDed,
                        NetTakeHomeMinor = netProfit,
                        NetMinorPerIcDay = netPerDay,
                        Leg1QuoteCommand = leg1.MarketQuoteCommand,
                        Leg1PlotCommand = CorridorVenueWordSet.Contains(portB) ? $"+ship/plan {portB}" : string.Empty,
                        Leg1CorridorRulesCommand = !string.IsNullOrEmpty(risk1.CorridorId) ? $"@corridor/rules {risk1.CorridorId}" : string.Empty
                    });
                }
            }

            loops.Sort((a, b) =>
            {
                int dCmp = b.NetMinorPerIcDay.CompareTo(a.NetMinorPerIcDay);
                return dCmp != 0 ? dCmp : b.NetTakeHomeMinor.CompareTo(a.NetTakeHomeMinor);
            });
            int lim = Math.Max(1, maxRows);
            if (loops.Count > lim) loops.RemoveRange(lim, loops.Count - lim);
            return loops;
        }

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
            string goodId = NormalizeGoodSlug(goodLabel);
            var stowed = CollectStowedQuantities(trade);
            stowed.TryGetValue(goodId, out int stowedQty);

            long? liveAskMinor = null;
            ulong? liveAskListingId = null;
            int liveAskQty = 0;
            long? liveBidMinor = null;
            ulong? liveBidListingId = null;
            int liveBidQty = 0;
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
                            liveBidListingId = row.ListingId > 0UL ? (ulong?)row.ListingId : null;
                            liveBidQty = row.Quantity;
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
                    ? Math.Max(0, Math.Min(100, (int)Math.Round((refAskMinor.Value - minM) * 100.0 / (maxM - minM))))
                    : 50;
            }

            long maxKg = (trade != null && trade.HoldMassLimitKg > 0L)
                ? trade.HoldMassLimitKg
                : (trade != null && trade.HoldMassLimitTonnes > 0 ? trade.HoldMassLimitTonnes * 1000L : 100000L);
            long usedKg = (trade != null && trade.HoldMassKg > 0L)
                ? trade.HoldMassKg
                : (trade != null ? trade.HoldMassTonnes * 1000L : 0L);
            int freeMassT = Math.Max(1, (int)(Math.Max(1000L, maxKg - usedKg) / 1000L));
            long creditsMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;
            int affordableBuy = (liveAskMinor.HasValue && liveAskMinor.Value > 0L && creditsMinor > 0L)
                ? (int)Math.Min(int.MaxValue, creditsMinor / liveAskMinor.Value)
                : liveAskQty;
            int recBuyQty = (liveAskListingId.HasValue && liveAskQty > 0)
                ? Math.Max(1, Math.Min(10, Math.Min(liveAskQty, Math.Min(freeMassT, Math.Max(1, affordableBuy)))))
                : 0;
            int recSellQty = (liveBidListingId.HasValue && liveBidQty > 0 && stowedQty > 0)
                ? Math.Min(stowedQty, liveBidQty)
                : 0;

            bool isBuyDip = askVsAvgPct.HasValue && askVsAvgPct.Value <= -10;
            bool isSellPeak = bidVsAvgPct.HasValue && bidVsAvgPct.Value >= 10;

            string verdict = "fair_band";
            string verdictLabel = "Fair Band";
            string note = $"{goodLabel} is trading within +/-10% of its {history.RowsNewestFirst.Count}w house average.";
            if (isSellPeak && (stowedQty > 0 || !isBuyDip || Math.Abs(bidVsAvgPct.Value) > Math.Abs(askVsAvgPct.Value)))
            {
                verdict = "sell_peak";
                verdictLabel = $"Sell Peak (+{bidVsAvgPct.Value}%)";
                note = recSellQty > 0
                    ? $"Live bid sits +{bidVsAvgPct.Value}% above {history.RowsNewestFirst.Count}w avg — strong window to offload {recSellQty} stowed unit(s)."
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
            plan.RecommendedSellQty = recSellQty;
            plan.SellPeakCommand = (liveBidListingId.HasValue && recSellQty > 0) ? $"+market/sell {liveBidListingId.Value}={recSellQty}" : string.Empty;
            plan.DepthCommand = $"+market/depth tacsim:{goodId}";
            plan.RefreshHistoryCommand = $"+market/history tacsim:{goodId}";
            return plan;
        }

        // ── Wave PB: Crew Payroll & Passage Burn Economics + Governed Core Shop Upgrade & End-User Planner ──

        private static long ParseDailyCrewWageMinor(string wageSummary)
        {
            string s = (wageSummary ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(s) || Regex.IsMatch(s, @"no\s+wage", RegexOptions.IgnoreCase))
                return 0L;
            long raw = ParseBayQuoteCreditsMinor(s);
            if (raw <= 0L) return 0L;
            if (Regex.IsMatch(s, @"(?:/\s*w(?:ee)?k|per\s+(?:ic\s+)?week)", RegexOptions.IgnoreCase))
                return (long)Math.Round(raw / 7.0, MidpointRounding.AwayFromZero);
            if (Regex.IsMatch(s, @"(?:/\s*h(?:ou)?r|per\s+(?:ic\s+)?hour)", RegexOptions.IgnoreCase))
                return raw * 24L;
            return raw;
        }

        public static CrewPayrollBurnPlan BuildCrewPayrollBurnAdvisor(
            IReadOnlyList<ParsedActiveCrewCard> crew,
            IReadOnlyList<ParsedPassageCard> passengers,
            TacSimTradeAndShipState trade,
            IReadOnlyList<RoundTripCircuitRow> circuits = null)
        {
            var plan = new CrewPayrollBurnPlan();
            long creditsMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;

            long dailyCrewWage = 0L;
            int crewCount = crew != null ? crew.Count : 0;
            if (crew != null)
            {
                for (int i = 0; i < crew.Count; i++)
                {
                    if (crew[i] != null) dailyCrewWage += ParseDailyCrewWageMinor(crew[i].WageSummary);
                }
            }

            int activePax = 0;
            int readyPax = 0;
            long pendingFares = 0L;
            string boardCmd = string.Empty;
            if (passengers != null)
            {
                for (int i = 0; i < passengers.Count; i++)
                {
                    var p = passengers[i];
                    if (p == null || p.Phase == "delivered" || p.Phase == "canceled") continue;
                    activePax++;
                    pendingFares += ParseBayQuoteCreditsMinor(p.FareText);
                    if (p.CanBoard && !string.IsNullOrEmpty(p.BoardCommand))
                    {
                        readyPax++;
                        if (string.IsNullOrEmpty(boardCmd)) boardCmd = p.BoardCommand;
                    }
                }
            }

            int totalSouls = 1 + crewCount + activePax;
            long provAskUnit = LowestLocalAskForGood(trade, "provisions") ?? DefaultProvisionsUnitMinor;
            long dailyProvCost = totalSouls * provAskUnit;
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

            long? bestCircuitDaily = null;
            if (circuits != null)
            {
                for (int i = 0; i < circuits.Count; i++)
                {
                    var c = circuits[i];
                    if (c != null && c.NetMinorPerIcDay > 0L && (!bestCircuitDaily.HasValue || c.NetMinorPerIcDay > bestCircuitDaily.Value))
                        bestCircuitDaily = c.NetMinorPerIcDay;
                }
            }

            long dailyNetCashflow = bestCircuitDaily.HasValue
                ? bestCircuitDaily.Value - dailyCrewWage
                : -dailyBurn;

            string status = "solo";
            string statusLabel = "Solo Ops";
            string note = $"Solo command burning {FormatMinorCreditsCompact(dailyProvCost)}/d in provisions ({provRunway}d galley runway).";

            if (crewCount > 0 || activePax > 0)
            {
                if (bestCircuitDaily.HasValue && dailyNetCashflow > 0L)
                {
                    status = "profitable";
                    statusLabel = "Payroll Covered";
                    note = $"Top trade loop covers {FormatMinorCreditsCompact(dailyCrewWage)}/d wages with +{FormatMinorCreditsCompact(dailyNetCashflow)}/d net surplus.";
                }
                else if (bestCircuitDaily.HasValue && dailyNetCashflow <= 0L)
                {
                    status = "bleeding";
                    statusLabel = "Payroll Deficit";
                    note = $"Wages ({FormatMinorCreditsCompact(dailyCrewWage)}/d) exceed current circuit net — pick a higher-yield route or trim crew.";
                }
                else
                {
                    status = "active";
                    statusLabel = "Roster Active";
                    note = $"{totalSouls} aboard burning {FormatMinorCreditsCompact(dailyBurn)}/d total ({cashRunway ?? 0}d cash runway).";
                }
            }

            plan.CrewCount = crewCount;
            plan.ActivePassengerCount = activePax;
            plan.ReadyToBoardPassengerCount = readyPax;
            plan.TotalSoulsAboard = totalSouls;
            plan.DailyCrewWageMinor = dailyCrewWage;
            plan.DailyProvisionsCostMinor = dailyProvCost;
            plan.DailyOperatingBurnMinor = dailyBurn;
            plan.PendingPassengerFareMinor = pendingFares;
            plan.HaveProvisionsDays = haveProvDays;
            plan.ProvisionsRunwayDays = provRunway;
            plan.CashRunwayDays = cashRunway;
            plan.BestCircuitDailyNetMinor = bestCircuitDaily;
            plan.DailyNetCashflowMinor = dailyNetCashflow;
            plan.Status = status;
            plan.StatusLabel = statusLabel;
            plan.AdvisoryNote = note;
            plan.BoardNextPassengerCommand = boardCmd;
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

        public static CoreUpgradePlannerPlan BuildCoreUpgradePlanner(
            ParsedCoreDesk coreDesk,
            TacSimTradeAndShipState trade,
            string fallbackHullRef = "ship")
        {
            var plan = new CoreUpgradePlannerPlan();
            long creditsMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;
            string hullRef = !string.IsNullOrWhiteSpace(fallbackHullRef) ? fallbackHullRef.Trim() : "ship";
            var inHand = coreDesk?.CoresInHand;
            var firstHand = (inHand != null && inHand.Count > 0) ? inHand[0] : null;

            var eu = coreDesk?.EndUserStatus;
            var euState = eu != null ? eu.State : EndUserStandingState.Unknown;
            bool euReg = euState == EndUserStandingState.Registered;

            string euLabel = "Check Registry";
            string applyCmd = string.Empty;
            bool applyConfirm = false;
            if (euState == EndUserStandingState.Registered)
            {
                euLabel = !string.IsNullOrEmpty(eu.AccountId)
                    ? $"Class III Registered (#{eu.AccountId})"
                    : "Class III Registered";
            }
            else if (euState == EndUserStandingState.Suspended)
            {
                euLabel = "End-User Suspended";
            }
            else if (euState == EndUserStandingState.Preview)
            {
                euLabel = !string.IsNullOrEmpty(eu.FeeText) ? $"Fee Quoted ({eu.FeeText})" : "Registration Quoted";
                applyCmd = "+enduser/apply go";
                applyConfirm = true;
            }
            else if (euState == EndUserStandingState.Unlisted)
            {
                euLabel = "Unlisted (Apply for Class III)";
                applyCmd = "+enduser/apply";
                applyConfirm = false;
            }

            var sellQuote = coreDesk?.SellQuote;
            long buyBackMinor = sellQuote != null ? ParseBayQuoteCreditsMinor(sellQuote.PriceText) : 0L;
            string buyBackConfirm = sellQuote != null ? sellQuote.ConfirmCommand : string.Empty;
            string quoteTradeIn = (sellQuote == null && firstHand != null) ? $"+core/sell {firstHand.CoreRef}" : string.Empty;
            string previewFit = firstHand != null ? $"+core/fit {firstHand.CoreRef}={hullRef}" : string.Empty;

            string previewCls = coreDesk != null ? (coreDesk.BuyPreviewClass ?? string.Empty).Trim().ToUpperInvariant() : string.Empty;
            string previewPrice = coreDesk != null ? (coreDesk.BuyPreviewPrice ?? string.Empty) : string.Empty;
            string previewHours = coreDesk != null ? (coreDesk.BuyPreviewHours ?? string.Empty) : string.Empty;

            for (int i = 0; i < CoreCatalogueTiers.Length; i++)
            {
                var t = CoreCatalogueTiers[i];
                bool held = false;
                if (inHand != null)
                {
                    for (int h = 0; h < inHand.Count; h++)
                    {
                        if (string.Equals(inHand[h].CoreClass, t.CoreClass, StringComparison.OrdinalIgnoreCase))
                        {
                            held = true;
                            break;
                        }
                    }
                }
                bool blocked = t.RequiresEndUser && !euReg;
                bool isQuoted = !string.IsNullOrEmpty(previewCls) && previewCls == t.CoreClass && !string.IsNullOrEmpty(previewPrice);
                long? quotedMinor = isQuoted ? (long?)ParseBayQuoteCreditsMinor(previewPrice) : null;
                long? netOutlay = quotedMinor.HasValue ? (long?)Math.Max(0L, quotedMinor.Value - buyBackMinor) : null;
                long shortfall = netOutlay.HasValue ? Math.Max(0L, netOutlay.Value - creditsMinor) : 0L;
                bool affordable = netOutlay.HasValue && !blocked && shortfall == 0L;

                plan.Tiers.Add(new CoreUpgradeTierRow
                {
                    CoreClass = t.CoreClass,
                    Title = t.Title,
                    RoleSummary = t.RoleSummary,
                    RequiresEndUser = t.RequiresEndUser,
                    BlockedByEndUser = blocked,
                    HeldInHand = held,
                    QuotedPriceMinor = quotedMinor,
                    QuotedHoursText = isQuoted ? previewHours : string.Empty,
                    NetOutlayAfterBuyBackMinor = netOutlay,
                    AffordableNow = affordable,
                    ShortfallMinor = shortfall,
                    PreviewBuyCommand = $"+core/buy {t.CoreClass}",
                    BuyConfirmCommand = (isQuoted && !blocked) ? $"+core/buy {t.CoreClass} go" : string.Empty
                });
            }

            plan.ShopLocation = coreDesk != null ? coreDesk.ShopLocation : string.Empty;
            plan.CoresInHandCount = inHand != null ? inHand.Count : 0;
            plan.FirstCoreInHandRef = firstHand != null ? firstHand.CoreRef : string.Empty;
            plan.FirstCoreInHandClass = firstHand != null ? firstHand.CoreClass : string.Empty;
            plan.EndUserState = euState;
            plan.EndUserRegistered = euReg;
            plan.EndUserLabel = euLabel;
            plan.BuyBackQuoteCoreId = sellQuote != null ? sellQuote.CoreId : string.Empty;
            plan.BuyBackQuoteMinor = buyBackMinor;
            plan.BuyBackConfirmCommand = buyBackConfirm;
            plan.QuoteTradeInCommand = quoteTradeIn;
            plan.PreviewFitCommand = previewFit;
            plan.StandingOffersCount = coreDesk != null ? coreDesk.Offers.Count : 0;
            plan.ApplyEndUserCommand = applyCmd;
            plan.ApplyEndUserRequiresConfirm = applyConfirm;
            return plan;
        }

        // ── Wave PC: Ground Mining Prospector Hopper Cycle Planner & Fleet Custody / Bay Readiness Advisor ──

        public const int ProspectorHopperMaxKg = 12000;
        public const int ProspectorHopperMaxL = 13200;

        public static MiningRigCyclePlannerPlan BuildMiningRigCyclePlanner(
            TacSimTradeAndShipState trade,
            ParsedExtractionDesk extractionDesk = null,
            ParsedAutonomyAndCaptivesDesk autonomyDesk = null)
        {
            long maxKg = (trade != null && trade.HoldMassLimitKg > 0L)
                ? trade.HoldMassLimitKg
                : (trade != null && trade.HoldMassLimitTonnes > 0 ? trade.HoldMassLimitTonnes * 1000L : 100000L);
            long usedKg = (trade != null && trade.HoldMassKg > 0L)
                ? trade.HoldMassKg
                : (trade != null ? trade.HoldMassTonnes * 1000L : 0L);
            int freeMassT = Math.Max(1, (int)(Math.Max(1000L, maxKg - usedKg) / 1000L));

            long maxVolL = (trade != null && trade.HoldVolumeLimitL > 0L)
                ? trade.HoldVolumeLimitL
                : (trade != null && trade.HoldVolumeLimitM3 > 0f ? (long)Math.Round(trade.HoldVolumeLimitM3 * 1000f) : 120000L);
            long usedVolL = (trade != null && trade.HoldVolumeL > 0L)
                ? trade.HoldVolumeL
                : (trade != null ? (long)Math.Round(trade.HoldVolumeM3 * 1000f) : 0L);
            long freeVolL = Math.Max(1000L, maxVolL - usedVolL);

            var plan = new MiningRigCyclePlannerPlan
            {
                CarrierFreeMassTonnes = freeMassT,
                CarrierFreeVolumeL = freeVolL
            };

            var deposits = extractionDesk?.Deposits;
            for (int i = 0; i < ShippedMiningOres.Length; i++)
            {
                var spec = ShippedMiningOres[i];
                int byMass = ProspectorHopperMaxKg / 1000;
                int byVol = ProspectorHopperMaxL / Math.Max(1, spec.VolumeLPerTonne);
                int hopperT = Math.Max(1, Math.Min(byMass, byVol));
                string constraint = byVol < byMass ? "volume" : "mass";
                string constraintLbl = constraint == "volume" ? "Volume 13.2m3" : "Mass 12t";

                bool hasLive = TryBestBidQuoteForGood(trade, spec.OreGood, out long liveBidUnit, out _);
                long bidUnit = hasLive ? liveBidUnit : spec.ReferenceMinor;

                int carrierByVol = (int)Math.Min(int.MaxValue, freeVolL / Math.Max(1, spec.VolumeLPerTonne));
                int carrierCapT = Math.Max(1, Math.Min(freeMassT, carrierByVol));
                int trips = Math.Max(1, (carrierCapT + hopperT - 1) / hopperT);
                long tripRev = hopperT * bidUnit;
                long fillRev = carrierCapT * bidUnit;

                ParsedOreDepositRow matchDep = null;
                if (deposits != null)
                {
                    for (int d = 0; d < deposits.Count; d++)
                    {
                        if (NormalizeGoodSlug(deposits[d].Commodity) == spec.OreGood)
                        {
                            matchDep = deposits[d];
                            break;
                        }
                    }
                }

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
                    CarrierFillRevenueMinor = fillRev,
                    MatchingDepositId = matchDep != null ? matchDep.Id : string.Empty,
                    SurveyCommand = matchDep != null ? $"@survey {matchDep.Id}" : string.Empty,
                    CycleCommand = matchDep != null ? $"@extract/cycle {matchDep.Id}" : string.Empty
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

        public static FleetBayReadinessPlan BuildFleetBayReadinessAdvisor(
            ParsedFleetCustodyDesk custodyDesk,
            ParsedBayReport bayReport,
            ParsedWreckAndLedgerDesk wreckDesk,
            ParsedRecoveryAndContactsDesk recoveryDesk,
            string fallbackHullRef = "ship")
        {
            string hullRef = (bayReport != null && !string.IsNullOrEmpty(bayReport.HullRef))
                ? bayReport.HullRef
                : (!string.IsNullOrWhiteSpace(fallbackHullRef) ? fallbackHullRef.Trim() : "ship");

            int totalAssets = 0;
            int frozenAssets = 0;
            int activeVaults = 0;
            int activeGrants = 0;
            if (custodyDesk != null)
            {
                totalAssets = custodyDesk.Assets.Count;
                for (int i = 0; i < custodyDesk.Assets.Count; i++)
                    if (custodyDesk.Assets[i].Frozen) frozenAssets++;
                for (int i = 0; i < custodyDesk.Vaults.Count; i++)
                    if (custodyDesk.Vaults[i].IsActive) activeVaults++;
                for (int i = 0; i < custodyDesk.UnitGrants.Count; i++)
                    if (custodyDesk.UnitGrants[i].IsActive) activeGrants++;
            }

            bool bayInspected = bayReport != null && bayReport.HasReport;
            bool hullDamaged = bayReport != null && bayReport.HasReport && bayReport.HasDamage;
            bool ordnanceShort = bayReport != null && bayReport.HasReport && bayReport.HasShortAmmo;
            int pendingJobs = bayReport != null ? bayReport.QuotedJobs.Count : 0;

            var shipMind = wreckDesk?.ShipMind;
            bool mindSealed = shipMind != null && shipMind.RefitBlocked;
            string mindSummary = (shipMind != null && shipMind.State != "unknown" && !string.IsNullOrEmpty(shipMind.SummaryText))
                ? shipMind.SummaryText
                : "Mind berth not checked";

            string loanerId = (recoveryDesk?.ActiveLoaner != null) ? recoveryDesk.ActiveLoaner.LoanerId : string.Empty;

            var plan = new FleetBayReadinessPlan
            {
                HullRef = hullRef,
                TotalAssets = totalAssets,
                FrozenAssetCount = frozenAssets,
                ActiveVaultCount = activeVaults,
                ActiveGrantCount = activeGrants,
                BayInspected = bayInspected,
                HullDamaged = hullDamaged,
                OrdnanceShort = ordnanceShort,
                PendingBayJobCount = pendingJobs,
                ShipMindSealed = mindSealed,
                ShipMindSummary = mindSummary,
                ActiveRecoveryLoanerId = loanerId,
                InspectBayCommand = $"+bay {hullRef}",
                UnsealMindPreviewCommand = mindSealed ? "+ship/mind off" : string.Empty,
                UnsealMindConfirmCommand = mindSealed ? "+ship/mind off go" : string.Empty,
                ReturnLoanerCommand = !string.IsNullOrEmpty(loanerId) ? "@recovery/return" : string.Empty,
                RearmBayCommand = ordnanceShort ? $"+bay/order {hullRef}=rearm" : string.Empty
            };

            int score = 100;
            if (frozenAssets > 0) { score -= 20; plan.Blockers.Add($"{frozenAssets} frozen fleet asset(s)"); }
            if (mindSealed) { score -= 25; plan.Blockers.Add("Ship mind sealed (blocks hull refit)"); }
            if (!string.IsNullOrEmpty(loanerId)) { score -= 20; plan.Blockers.Add($"Active recovery loaner #{loanerId} (blocks fleet assignment)"); }
            if (hullDamaged) { score -= 35; plan.Blockers.Add("Hull/system battle damage in bay"); }
            if (ordnanceShort) { score -= 20; plan.Blockers.Add("Bay ordnance magazines below full load"); }
            plan.ReadinessScorePct = Math.Max(0, Math.Min(100, score));

            if (frozenAssets > 0)
            {
                plan.Verdict = "asset_frozen";
                plan.VerdictLabel = "Asset Frozen";
            }
            else if (mindSealed || !string.IsNullOrEmpty(loanerId))
            {
                plan.Verdict = "refit_locked";
                plan.VerdictLabel = "Refit / Loaner Lock";
            }
            else if (hullDamaged || ordnanceShort)
            {
                plan.Verdict = "needs_maintenance";
                plan.VerdictLabel = "Bay Work Needed";
            }
            else
            {
                plan.Verdict = "fleet_ready";
                plan.VerdictLabel = "Fleet Ready";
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
                OpenQuoteCount = personalDesk != null ? personalDesk.Quotes.Count : 0,
                SlotSummary = personalDesk != null ? personalDesk.SlotSummary : string.Empty
            };

            if (personalDesk != null && personalDesk.Listings != null)
            {
                for (int i = 0; i < personalDesk.Listings.Count; i++)
                {
                    var item = personalDesk.Listings[i];
                    if (item == null) continue;
                    int qty = 1;
                    if (!string.IsNullOrWhiteSpace(item.QuantityText))
                    {
                        int.TryParse(item.QuantityText.Replace(",", string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pq);
                        if (pq > 0) qty = pq;
                    }
                    long unitMinor = ParseBayQuoteCreditsMinor(item.UnitPriceText);
                    long exposure = qty * unitMinor;
                    string goodId = NormalizeGoodSlug(item.ItemName);

                    if (!item.IsBid) plan.TotalAskInventoryMinor += exposure;
                    else plan.TotalEscrowedBidMinor += exposure;

                    long? bestComp = null;
                    if (trade?.Listings != null)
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

                    string status = "competitive";
                    string statusLabel = "Top of Book";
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
                        DepthCommand = !string.IsNullOrEmpty(goodId) ? $"+market/depth tacsim:{goodId}" : "+market/show"
                    });
                }
            }

            plan.Rows.Sort((a, b) =>
            {
                int aBad = a.Status != "competitive" ? 1 : 0;
                int bBad = b.Status != "competitive" ? 1 : 0;
                if (aBad != bBad) return bBad.CompareTo(aBad);
                return b.TotalExposureMinor.CompareTo(a.TotalExposureMinor);
            });
            plan.ListingCount = plan.Rows.Count;
            return plan;
        }

        public static FieldRepairBalePlan BuildFieldRepairBalePlanner(
            ParsedBayReport bayReport,
            TacSimTradeAndShipState trade,
            string fallbackHullRef = "ship")
        {
            string hullRef = (bayReport != null && !string.IsNullOrEmpty(bayReport.HullRef))
                ? bayReport.HullRef
                : (!string.IsNullOrWhiteSpace(fallbackHullRef) ? fallbackHullRef.Trim() : "ship");

            int baleAlloys = bayReport != null ? Math.Max(0, bayReport.BaleAlloysKg) : 0;
            int baleFittings = bayReport != null ? Math.Max(0, bayReport.BaleFittingsKg) : 0;
            int baleTotal = baleAlloys + baleFittings;
            bool hasBale = (bayReport != null && bayReport.HasBale) || baleTotal > 0;

            long alloyBid = TryBestBidQuoteForGood(trade, "structural_alloys", out long ab, out _) ? ab : 40000L;
            long partsBid = TryBestBidQuoteForGood(trade, "industrial_parts", out long pb, out _) ? pb : 40000L;
            long baleLiq =
                (long)Math.Round((baleAlloys / 1000.0) * alloyBid, MidpointRounding.AwayFromZero) +
                (long)Math.Round((baleFittings / 1000.0) * partsBid, MidpointRounding.AwayFromZero);

            var stowed = CollectStowedQuantities(trade);
            stowed.TryGetValue("structural_alloys", out int stowedAlloys);
            stowed.TryGetValue("industrial_parts", out int stowedParts);

            int missAlloys = Math.Max(0, 2 - stowedAlloys - (baleAlloys / 1000));
            int missParts = Math.Max(0, 1 - stowedParts - (baleFittings / 1000));

            string FindAskQuote(string slug, int qty)
            {
                if (qty <= 0 || trade?.Listings == null) return string.Empty;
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

            bool hullDamaged = bayReport != null && bayReport.HasReport && bayReport.HasDamage;
            bool inWorkshop = bayReport != null && bayReport.InWorkshop;
            bool inCarrierBay = bayReport != null && bayReport.InCarrierBay;
            bool awayFromPort = bayReport != null && bayReport.AwayFromPort;

            long totalRepairCost = 0L;
            if (bayReport?.QuotedJobs != null)
            {
                for (int i = 0; i < bayReport.QuotedJobs.Count; i++)
                    totalRepairCost += ParseBayQuoteCreditsMinor(bayReport.QuotedJobs[i].CostText);
            }

            string status = "ready";
            string statusLabel = "Spares Ready";
            string note = $"Hold carries {stowedAlloys}t alloys + {stowedParts}t parts for field patching.";
            if (hasBale && !hullDamaged && baleTotal > 0)
            {
                status = "return_bale";
                statusLabel = "Return Unused Bale";
                note = $"Opened bale holds {baleAlloys} kg alloys + {baleFittings} kg fittings ({FormatMinorCreditsCompact(baleLiq)}) — return to hold before departure.";
            }
            else if (hullDamaged && !inWorkshop && !inCarrierBay && !awayFromPort)
            {
                status = "take_berth";
                statusLabel = "Berth Required";
                note = $"Hull shows damage ({FormatMinorCreditsCompact(totalRepairCost)} quoted) — claim a workshop berth for repairs.";
            }
            else if (!hasBale && (missAlloys > 0 || missParts > 0))
            {
                status = "stock_bale";
                statusLabel = "Stock Field Spares";
                note = $"Recommended 2t alloys / 1t parts field kit short by {missAlloys}t alloys and {missParts}t parts.";
            }

            return new FieldRepairBalePlan
            {
                HullRef = hullRef,
                HasBale = hasBale,
                BaleAlloysKg = baleAlloys,
                BaleFittingsKg = baleFittings,
                BaleTotalKg = baleTotal,
                BaleLiquidationMinor = baleLiq,
                StowedAlloysTonnes = stowedAlloys,
                StowedPartsTonnes = stowedParts,
                MissingAlloysTonnes = missAlloys,
                MissingPartsTonnes = missParts,
                HullDamaged = hullDamaged,
                InWorkshop = inWorkshop,
                AwayFromPort = awayFromPort,
                TotalRepairCostMinor = totalRepairCost,
                Status = status,
                StatusLabel = statusLabel,
                AdvisoryNote = note,
                InspectBayCommand = $"+bay {hullRef}",
                TakeBerthCommand = (hullDamaged && !inWorkshop && !inCarrierBay && !awayFromPort) ? $"+bay/berth {hullRef}" : string.Empty,
                ReturnBaleCommand = (hasBale && baleTotal > 0) ? $"+bay/return {hullRef}" : string.Empty,
                QuoteAlloysCommand = FindAskQuote("structural_alloys", missAlloys),
                QuotePartsCommand = FindAskQuote("industrial_parts", missParts)
            };
        }

        // ── Wave PE: Mind License & AI Fleet Operating Economics + Active Contract & Escort Risk Advisor ──

        public static MindLicenseEconomicsPlan BuildMindLicenseEconomicsAdvisor(
            ParsedMindMarketDesk mindDesk,
            TacSimTradeAndShipState trade,
            ParsedWreckAndLedgerDesk wreckDesk = null)
        {
            long creditsMinor = trade != null ? Math.Max(0L, trade.CreditsMinor) : 0L;
            int holdingsCount = mindDesk != null ? mindDesk.Holdings.Count : 0;
            int listingsCount = mindDesk != null ? mindDesk.Listings.Count : 0;
            var waiting = mindDesk?.WaitingPurchases;
            var offers = mindDesk?.PrivateTradeOffers;
            var renewal = mindDesk?.RenewalOffer;
            bool mindSealed = wreckDesk?.ShipMind != null && wreckDesk.ShipMind.RefitBlocked;

            long renewalCost = renewal != null ? ParseBayQuoteCreditsMinor(renewal.PriceText) : 0L;
            bool renewalAffordable = renewal != null && creditsMinor >= renewalCost;
            int? renewalHours = renewal != null ? (int?)renewal.HoursLeft : null;

            string status = holdingsCount > 0 ? "healthy" : "empty";
            string statusLabel = holdingsCount > 0 ? "Licenses Current" : "No Licenses Loaded";
            string note = holdingsCount > 0
                ? $"{holdingsCount} active mind license(s) held with no urgent renewals or waiting escrows."
                : "Refresh holdings or browse the mind market to provision autonomous rig and ship minds.";
            string prioLabel = string.Empty;
            string prioCmd = string.Empty;
            bool prioConfirm = false;

            if (renewal != null && !string.IsNullOrEmpty(renewal.PayCommand))
            {
                status = "renewal_urgent";
                statusLabel = $"Renewal Due ({renewal.HoursLeft}h)";
                note = renewalAffordable
                    ? $"License #{renewal.LicenseId} renews for {FormatMinorCreditsCompact(renewalCost)} ({renewal.TermDays}+{renewal.GraceDays}d) — cash covers renewal."
                    : $"License #{renewal.LicenseId} needs {FormatMinorCreditsCompact(renewalCost)} ({renewal.HoursLeft}h left) — short {FormatMinorCreditsCompact(Math.Max(0L, renewalCost - creditsMinor))}.";
                prioLabel = $"Pay Renewal #{renewal.LicenseId}";
                prioCmd = renewal.PayCommand;
                prioConfirm = true;
            }
            else if (waiting != null && waiting.Count > 0 && !string.IsNullOrEmpty(waiting[0].CompleteCommand))
            {
                var first = waiting[0];
                status = "escrow_waiting";
                statusLabel = $"Escrow Waiting ({waiting.Count})";
                note = $"Payment for listing {first.Code} is held in escrow — complete claim to issue the license.";
                prioLabel = $"Claim {first.Code}";
                prioCmd = first.CompleteCommand;
                prioConfirm = true;
            }
            else if (offers != null && offers.Count > 0 && !string.IsNullOrEmpty(offers[0].AcceptCommand))
            {
                var first = offers[0];
                status = "offer_expiring";
                statusLabel = $"Private Offer ({first.MinutesLeft}m)";
                note = $"{(first.Kind == "resale" ? "Resale" : "Charter")} offer on #{first.SubjectId} for {first.PriceText} expires in {first.MinutesLeft}m.";
                prioLabel = $"Accept #{first.SubjectId}";
                prioCmd = first.AcceptCommand;
                prioConfirm = true;
            }

            return new MindLicenseEconomicsPlan
            {
                HoldingsCount = holdingsCount,
                MarketListingsCount = listingsCount,
                WaitingEscrowCount = waiting != null ? waiting.Count : 0,
                PrivateOfferCount = offers != null ? offers.Count : 0,
                RenewalLicenseId = renewal != null ? renewal.LicenseId : string.Empty,
                RenewalHoursLeft = renewalHours,
                RenewalCostMinor = renewalCost,
                RenewalAffordable = renewalAffordable,
                ShipMindSealed = mindSealed,
                Status = status,
                StatusLabel = statusLabel,
                AdvisoryNote = note,
                PriorityActionLabel = prioLabel,
                PriorityActionCommand = prioCmd,
                PriorityRequiresConfirm = prioConfirm
            };
        }

        public static ActiveContractPortfolioPlan BuildActiveContractPortfolioAdvisor(
            IReadOnlyList<ParsedActiveContractCard> contracts,
            ParsedCorridorAtlasAndClockDesk corridorDesk = null)
        {
            int haulCount = 0;
            int escortCount = 0;
            int surveyCount = 0;
            int retrievalCount = 0;
            int urgentCount = 0;
            ParsedActiveContractCard top = null;

            if (contracts != null)
            {
                for (int i = 0; i < contracts.Count; i++)
                {
                    var c = contracts[i];
                    if (c == null) continue;
                    if (string.Equals(c.Kind, "Haul", StringComparison.OrdinalIgnoreCase)) haulCount++;
                    else if (string.Equals(c.Kind, "Escort", StringComparison.OrdinalIgnoreCase)) escortCount++;
                    else if (string.Equals(c.Kind, "Survey", StringComparison.OrdinalIgnoreCase)) surveyCount++;
                    else if (string.Equals(c.Kind, "Retrieval", StringComparison.OrdinalIgnoreCase)) retrievalCount++;
                    if (c.IsUrgentOrActive) urgentCount++;
                    if (top == null && !string.IsNullOrEmpty(c.PrimaryCommand)) top = c;
                    else if (c.IsUrgentOrActive && !string.IsNullOrEmpty(c.PrimaryCommand) && top != null && !top.IsUrgentOrActive) top = c;
                }
            }

            int total = contracts != null ? contracts.Count : 0;
            string corridorId = corridorDesk != null ? corridorDesk.CorridorId : string.Empty;
            bool interdicted = corridorDesk != null && string.Equals(corridorDesk.InterdictedVerdict, "interdicted", StringComparison.OrdinalIgnoreCase);
            if (!interdicted && corridorDesk?.Legs != null)
            {
                for (int i = 0; i < corridorDesk.Legs.Count; i++)
                {
                    if (corridorDesk.Legs[i].RaisesInterception || corridorDesk.Legs[i].DomainStatus == "promotes")
                    {
                        interdicted = true;
                        break;
                    }
                }
            }

            bool unescortedRisk = haulCount > 0 && escortCount == 0 && interdicted;
            string status = "clear";
            string statusLabel = "No Active Contracts";
            string note = "No open haul, escort, survey, or retrieval obligations loaded.";
            if (unescortedRisk)
            {
                status = "unescorted_interdicted";
                statusLabel = "Unescorted Haul Risk";
                note = $"{haulCount} active haul(s) with no escort while corridor {(string.IsNullOrEmpty(corridorId) ? "lane" : corridorId)} is interdicted — hire escort cover or check corridor rules.";
            }
            else if (total > 0)
            {
                status = "active_commitments";
                statusLabel = $"{total} Active Contract(s)";
                note = $"Tracking {haulCount} haul · {escortCount} escort · {surveyCount} survey · {retrievalCount} retrieval commitment(s).";
            }

            return new ActiveContractPortfolioPlan
            {
                TotalActiveCount = total,
                HaulCount = haulCount,
                EscortCount = escortCount,
                SurveyCount = surveyCount,
                RetrievalCount = retrievalCount,
                UrgentCount = urgentCount,
                CorridorInterdicted = interdicted,
                CorridorId = corridorId,
                UnescortedHaulRisk = unescortedRisk,
                Status = status,
                StatusLabel = statusLabel,
                AdvisoryNote = note,
                PriorityContractLabel = top != null ? top.PrimaryLabel : string.Empty,
                PriorityContractCommand = top != null ? top.PrimaryCommand : string.Empty,
                InspectCorridorRulesCommand = !string.IsNullOrEmpty(corridorId) ? $"@corridor/rules {corridorId}" : string.Empty
            };
        }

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
                totalBal += ParseBayQuoteCreditsMinor(treasuryDesk.Accounts[i].BalanceText);

            int activeHolds = 0;
            long totalHeld = 0L;
            for (int i = 0; i < treasuryDesk.Holds.Count; i++)
            {
                var h = treasuryDesk.Holds[i];
                if (!h.IsActive) continue;
                activeHolds++;
                totalHeld += ParseBayQuoteCreditsMinor(h.AmountText);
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
            MiningYieldAdvisorPlan miningYield = null,
            IReadOnlyList<RoundTripCircuitRow> circuits = null,
            string fallbackHullRef = "ship")
        {
            string hullRef = !string.IsNullOrWhiteSpace(fallbackHullRef) ? fallbackHullRef.Trim() : "ship";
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
            long bestFreight = 0L;
            if (circuits != null)
            {
                for (int i = 0; i < circuits.Count; i++)
                    if (circuits[i] != null && circuits[i].NetTakeHomeMinor > bestFreight)
                        bestFreight = circuits[i].NetTakeHomeMinor;
            }

            string recVar = "keep";
            string recLabel = "Keep Current Hull";
            if (curVar == "standard" || curVar == "prospector" || curVar == "unknown")
            {
                if (bestMining > bestFreight && bestMining > 0L)
                {
                    recVar = "prospector";
                    recLabel = curVar == "prospector" ? "Optimal: Prospector" : "Switch to Prospector";
                }
                else if (bestFreight > 0L)
                {
                    recVar = "standard";
                    recLabel = curVar == "standard" ? "Optimal: Standard Dray" : "Switch to Standard Dray";
                }
            }
            else
            {
                recLabel = "Non-Dray Hull";
            }

            bool canProsp = drydock != null && drydock.CanRefitProspector;
            bool canStd = drydock != null && drydock.CanRefitStandard;
            string note = failed.Count > 0
                ? $"Drydock blocked ({failed.Count} gate(s)): {failed[0]}."
                : $"All {totalChecks} drydock gates green — ready for permanent Dray / Dray-P re-dressing.";
            if (curVar == "other")
                note = "Co-op drydock re-dressing applies to Dray and Prospector Dray hulls.";

            var plan = new HullVariantRefitAdvisorPlan
            {
                HullRef = hullRef,
                CurrentVariant = curVar,
                AllDrydockChecksGreen = allGreen,
                PassedCheckCount = passed,
                TotalCheckCount = totalChecks,
                BestMiningHoldRevenueMinor = bestMining,
                BestFreightLoopNetMinor = bestFreight,
                RecommendedVariant = recVar,
                RecommendationLabel = recLabel,
                AdvisoryNote = note,
                CanRefitProspector = canProsp,
                CanRefitStandard = canStd,
                RefitProspectorCommand = canProsp ? "+coop/refit prospector" : string.Empty,
                RefitStandardCommand = canStd ? "+coop/refit standard" : string.Empty,
                InspectBayCommand = $"+bay {hullRef}"
            };
            plan.FailedCheckLabels.AddRange(failed);
            return plan;
        }

        public static CarrierJourneyAdvisorPlan BuildCarrierJourneyAdvisor(
            ParsedJourneyAndMindWorkshopDesk journeyDesk,
            VoyagePreflightChecklist preflight = null)
        {
            var journeys = journeyDesk?.Journeys;
            var detail = journeyDesk?.JourneyDetail;
            bool pfReady = preflight == null || preflight.Status == "ready";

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
                if (!pfReady)
                {
                    status = "planned_preflight_warn";
                    statusLabel = "Planned — Check Supplies";
                    note = $"Planned route {routeId} ({remLegs} leg(s)) ready to commit, but preflight flags: {preflight.StatusLabel}.";
                }
                else
                {
                    status = "planned_ready";
                    statusLabel = "Planned — Ready to Depart";
                    note = $"Planned route {routeId} ({remLegs} leg(s), ~{Math.Round(remSecs / 60.0)}m real) cleared for departure.";
                }
            }
            else if ((journeys != null && journeys.Count > 0) || (detail != null && !detail.IsPlanned))
            {
                status = "en_route";
                statusLabel = $"In Transit ({cursor}/{totalLegs})";
                note = $"{(string.IsNullOrEmpty(carrier) ? "Carrier" : carrier)} on {(string.IsNullOrEmpty(routeId) ? "route" : routeId)} — {remLegs} leg(s) remaining (~{Math.Round(remSecs / 60.0)}m).";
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
                PreflightReady = pfReady,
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
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            if (CorridorVenueWordSet.Contains(raw)) return raw;
            string[] parts = raw.Split(new[] { ' ', '/', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0 && CorridorVenueWordSet.Contains(parts[0])) return parts[0];
            return raw;
        }

        public static CommoditySpreadMatrixPlan BuildCommoditySpreadMatrixAdvisor(TacSimTradeAndShipState trade)
        {
            var plan = new CommoditySpreadMatrixPlan();
            long cargoMaxKg = (trade != null && trade.HoldMassLimitTonnes > 0) ? trade.HoldMassLimitTonnes * 1000L : 60000L;
            long cargoMaxL = (trade != null && trade.HoldVolumeLimitL > 0L)
                ? trade.HoldVolumeLimitL
                : ((trade != null && trade.HoldVolumeLimitM3 > 0f) ? (long)Math.Round(trade.HoldVolumeLimitM3 * 1000f) : 80000L);

            if (trade != null && trade.BulletinByGood != null)
            {
                foreach (var kv in trade.BulletinByGood)
                {
                    var quotes = kv.Value;
                    if (quotes == null || quotes.Count == 0) continue;
                    string slug = (kv.Key ?? string.Empty).Trim().ToLowerInvariant();
                    if (slug.StartsWith("tacsim:", StringComparison.Ordinal)) slug = slug.Substring(7);
                    if (string.IsNullOrEmpty(slug)) continue;

                    string cheapAskPortId = string.Empty;
                    string cheapAskPortName = string.Empty;
                    long? cheapAskMinor = null;
                    int cheapAskQty = 0;

                    for (int i = 0; i < quotes.Count; i++)
                    {
                        var q = quotes[i];
                        if (!q.BestAskMinor.HasValue || q.BestAskMinor.Value <= 0L) continue;
                        if (!cheapAskMinor.HasValue || q.BestAskMinor.Value < cheapAskMinor.Value)
                        {
                            cheapAskMinor = q.BestAskMinor.Value;
                            cheapAskPortId = NormalizeSpreadPortKey(q.PortId, q.PortName);
                            cheapAskPortName = !string.IsNullOrWhiteSpace(q.PortName) ? q.PortName.Trim() : (!string.IsNullOrWhiteSpace(q.PortId) ? q.PortId.Trim() : cheapAskPortId);
                            cheapAskQty = Math.Max(0, q.AskQuantity);
                        }
                    }

                    string bestBidPortId = string.Empty;
                    string bestBidPortName = string.Empty;
                    long? bestBidMinor = null;
                    int bestBidQty = 0;

                    for (int i = 0; i < quotes.Count; i++)
                    {
                        var q = quotes[i];
                        if (!q.BestBidMinor.HasValue || q.BestBidMinor.Value <= 0L) continue;
                        string pid = NormalizeSpreadPortKey(q.PortId, q.PortName);
                        if (!string.IsNullOrEmpty(cheapAskPortId) && string.Equals(pid, cheapAskPortId, StringComparison.OrdinalIgnoreCase) && quotes.Count > 1)
                            continue;
                        if (!bestBidMinor.HasValue || q.BestBidMinor.Value > bestBidMinor.Value)
                        {
                            bestBidMinor = q.BestBidMinor.Value;
                            bestBidPortId = pid;
                            bestBidPortName = !string.IsNullOrWhiteSpace(q.PortName) ? q.PortName.Trim() : (!string.IsNullOrWhiteSpace(q.PortId) ? q.PortId.Trim() : bestBidPortId);
                            bestBidQty = Math.Max(0, q.BidQuantity);
                        }
                    }
                    if (!bestBidMinor.HasValue)
                    {
                        for (int i = 0; i < quotes.Count; i++)
                        {
                            var q = quotes[i];
                            if (!q.BestBidMinor.HasValue || q.BestBidMinor.Value <= 0L) continue;
                            if (!bestBidMinor.HasValue || q.BestBidMinor.Value > bestBidMinor.Value)
                            {
                                bestBidMinor = q.BestBidMinor.Value;
                                bestBidPortId = NormalizeSpreadPortKey(q.PortId, q.PortName);
                                bestBidPortName = !string.IsNullOrWhiteSpace(q.PortName) ? q.PortName.Trim() : (!string.IsNullOrWhiteSpace(q.PortId) ? q.PortId.Trim() : bestBidPortId);
                                bestBidQty = Math.Max(0, q.BidQuantity);
                            }
                        }
                    }

                    int unitVolL = GoodPackedVolumeLitersPerTonne.TryGetValue(slug, out int v) ? v : 1000;
                    int byMass = Math.Max(1, (int)(cargoMaxKg / 1000L));
                    int byVol = Math.Max(1, (int)(cargoMaxL / Math.Max(1, unitVolL)));
                    int maxHoldUnits = Math.Max(1, Math.Min(byMass, byVol));

                    bool distinctPorts = !string.IsNullOrEmpty(cheapAskPortId) &&
                                         !string.IsNullOrEmpty(bestBidPortId) &&
                                         !string.Equals(cheapAskPortId, bestBidPortId, StringComparison.OrdinalIgnoreCase);
                    long unitSpread = (distinctPorts && cheapAskMinor.HasValue && bestBidMinor.HasValue)
                        ? bestBidMinor.Value - cheapAskMinor.Value
                        : 0L;
                    int spreadPct = (unitSpread > 0L && cheapAskMinor.HasValue && cheapAskMinor.Value > 0L)
                        ? TacSimTradeAndShipState.RoundHalfUpInt((unitSpread * 100.0) / cheapAskMinor.Value)
                        : 0;

                    int execUnits = maxHoldUnits;
                    if (cheapAskQty > 0) execUnits = Math.Min(execUnits, cheapAskQty);
                    if (bestBidQty > 0) execUnits = Math.Min(execUnits, bestBidQty);
                    execUnits = Math.Max(0, execUnits);

                    long fullProfit = unitSpread > 0L ? unitSpread * maxHoldUnits : 0L;
                    long execProfit = unitSpread > 0L ? unitSpread * execUnits : 0L;

                    var roleInfo = ClassifyCommoditySpreadRole(slug);
                    plan.Rows.Add(new CommoditySpreadMatrixRow
                    {
                        GoodSlug = slug,
                        Role = roleInfo.Role,
                        RoleLabel = roleInfo.Label,
                        PortCount = quotes.Count,
                        CheapestAskPortId = cheapAskPortId,
                        CheapestAskPortName = cheapAskPortName,
                        CheapestAskMinor = cheapAskMinor,
                        CheapestAskQty = cheapAskQty,
                        BestBidPortId = bestBidPortId,
                        BestBidPortName = bestBidPortName,
                        BestBidMinor = bestBidMinor,
                        BestBidQty = bestBidQty,
                        UnitSpreadMinor = unitSpread,
                        SpreadPct = spreadPct,
                        MaxHoldUnits = maxHoldUnits,
                        ExecutableUnits = execUnits,
                        EstFullHoldProfitMinor = fullProfit,
                        EstExecutableProfitMinor = execProfit,
                        PlotSourceCommand = (!string.IsNullOrEmpty(cheapAskPortId) && CorridorVenueWordSet.Contains(cheapAskPortId)) ? $"+ship/plan {cheapAskPortId}" : string.Empty,
                        PlotSellCommand = (!string.IsNullOrEmpty(bestBidPortId) && CorridorVenueWordSet.Contains(bestBidPortId)) ? $"+ship/plan {bestBidPortId}" : string.Empty,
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
            IReadOnlyList<ParsedIndustryOrderCard> orders,
            ParsedIndustryQuote latestQuote = null,
            ParsedBayReport bayReport = null)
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

            if (latestQuote?.BillItems != null)
            {
                string qLabel = $"{(latestQuote.IsYard ? "Yard" : "Works")} quote: {latestQuote.Recipe}";
                for (int i = 0; i < latestQuote.BillItems.Count; i++)
                    AddDemand(latestQuote.BillItems[i].GoodSlug, latestQuote.BillItems[i].RequiredQty, qLabel);
            }
            if (orders != null)
            {
                for (int i = 0; i < orders.Count; i++)
                {
                    var ord = orders[i];
                    if (ord.Phase == IndustryOrderPhase.NeedsBill && ord.Shortfalls != null && ord.Shortfalls.Count > 0)
                    {
                        string oLabel = $"Order #{ord.OrderId} ({ord.Recipe})";
                        for (int j = 0; j < ord.Shortfalls.Count; j++)
                            AddDemand(ord.Shortfalls[j].GoodSlug, ord.Shortfalls[j].RequiredQty, oLabel);
                    }
                }
            }
            if (bayReport != null && bayReport.HasReport && bayReport.HasDamage)
            {
                if (!bayReport.HasBale || bayReport.BaleAlloysKg <= 0)
                    AddDemand("structural_alloys", 1, "Bay repair spares");
                if (!bayReport.HasBale || bayReport.BaleFittingsKg <= 0)
                    AddDemand("industrial_parts", 1, "Bay fitting spares");
            }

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
            var localAskPrice = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var localAskQtyMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (trade?.Listings != null)
            {
                for (int i = 0; i < trade.Listings.Count; i++)
                {
                    var l = trade.Listings[i];
                    if (l.IsWantedBid || l.UnitPriceMinor <= 0L || l.Quantity <= 0) continue;
                    string s = (l.GoodCode ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.StartsWith("tacsim:", StringComparison.Ordinal)) s = s.Substring(7);
                    if (string.IsNullOrEmpty(s)) continue;
                    if (!localAskPrice.TryGetValue(s, out long prevPrice) || l.UnitPriceMinor < prevPrice)
                    {
                        localAskPrice[s] = l.UnitPriceMinor;
                        localAskQtyMap[s] = l.Quantity;
                    }
                    else if (l.UnitPriceMinor == prevPrice)
                    {
                        localAskQtyMap[s] += l.Quantity;
                    }
                }
            }

            ulong holdVaultId = trade != null ? trade.ShipHoldVaultId : 0UL;
            ulong lockerVaultId = (trade != null && trade.PortLockerOpen) ? trade.PortLockerVaultId : 0UL;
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

                long? localAskMinor = localAskPrice.TryGetValue(slug, out long ap) ? ap : (long?)null;
                int localQty = localAskQtyMap.TryGetValue(slug, out int aq) ? aq : 0;
                long? estLocalCost = (shortfall > 0 && localAskMinor.HasValue) ? shortfall * localAskMinor.Value : (long?)null;

                string cheapSysPortId = string.Empty;
                string cheapSysPortName = string.Empty;
                long? cheapSysAskMinor = null;
                var bQuotes = trade != null ? trade.GetBulletinQuotesForGood(slug) : null;
                if (bQuotes != null)
                {
                    for (int i = 0; i < bQuotes.Count; i++)
                    {
                        var q = bQuotes[i];
                        if (!q.BestAskMinor.HasValue || q.BestAskMinor.Value <= 0L) continue;
                        if (!cheapSysAskMinor.HasValue || q.BestAskMinor.Value < cheapSysAskMinor.Value)
                        {
                            cheapSysAskMinor = q.BestAskMinor.Value;
                            cheapSysPortId = NormalizeSpreadPortKey(q.PortId, q.PortName);
                            cheapSysPortName = !string.IsNullOrWhiteSpace(q.PortName) ? q.PortName.Trim() : (!string.IsNullOrWhiteSpace(q.PortId) ? q.PortId.Trim() : cheapSysPortId);
                        }
                    }
                }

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
                    int moveQty = reqQty - holdQty;
                    if (lockerVaultId > 0UL && holdVaultId > 0UL && lockerVaultId != holdVaultId)
                    {
                        actLabel = $"Load {moveQty}t";
                        actCmd = TacSimTradeAndShipState.FormatVaultMoveCommand(lockerVaultId, holdVaultId, slug, moveQty);
                    }
                    else
                    {
                        actLabel = "Check Locker";
                        actCmd = "+locker";
                    }
                }
                else if (localAskMinor.HasValue && localQty >= shortfall)
                {
                    covStatus = "buy_local";
                    covLabel = $"Buy {shortfall}t Local";
                    shortCount++;
                    totalLocalMinor += estLocalCost ?? 0L;
                    actLabel = $"Quote {shortfall}t";
                    actCmd = $"+market/buy {slug} {shortfall}";
                }
                else if (!string.IsNullOrEmpty(cheapSysPortId) && CorridorVenueWordSet.Contains(cheapSysPortId))
                {
                    covStatus = "source_remote";
                    covLabel = $"Source @ {(!string.IsNullOrEmpty(cheapSysPortName) ? cheapSysPortName : cheapSysPortId)}";
                    shortCount++;
                    if (estLocalCost.HasValue) totalLocalMinor += estLocalCost.Value;
                    actLabel = $"Plan -> {(!string.IsNullOrEmpty(cheapSysPortName) ? cheapSysPortName : cheapSysPortId)}";
                    actCmd = $"+ship/plan {cheapSysPortId}";
                }
                else
                {
                    covStatus = "mine_or_craft";
                    covLabel = isRawOre ? "Mine Ore" : "Check Depth";
                    shortCount++;
                    if (isRawOre)
                    {
                        actLabel = "Scan Deposits";
                        actCmd = "@deposit/list";
                    }
                    else
                    {
                        actLabel = "Market Depth";
                        actCmd = $"+market/depth tacsim:{slug}";
                    }
                }

                var row = new SupplyChainMaterialRow
                {
                    GoodSlug = slug,
                    RequiredQty = reqQty,
                    HoldQty = holdQty,
                    LockerQty = lockerQty,
                    OnHandTotalQty = onHand,
                    ShortfallQty = shortfall,
                    LocalAskMinor = localAskMinor,
                    LocalAskQty = localQty,
                    EstLocalFillCostMinor = estLocalCost,
                    CheapestSystemPortId = cheapSysPortId,
                    CheapestSystemPortName = cheapSysPortName,
                    CheapestSystemAskMinor = cheapSysAskMinor,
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
                plan.StatusLabel = "No Active BOM";
                plan.AdvisoryNote = "Quote a +works / +yard recipe or inspect +bay damage to audit material coverage across hold, locker, and exchange.";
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
                plan.AdvisoryNote = $"{shortCount} material(s) short across hold + locker{(totalLocalMinor > 0L ? $" (~{FormatMinorCreditsCompact(totalLocalMinor)} to buy locally)" : string.Empty)}.";
            }
            return plan;
        }

        // ── Wave PI: Mining Claim Work-Floor & Renewal Cash-Reserve Planner + Multi-Leg Loop Autopilot Sequencer ──

        public const long ClaimTermFeeMinor = 200000L; // 2,000.00cr per 168-IC-day renewal term
        public const long ClaimStakeFeeMinor = 200000L; // 2,000.00cr stake fee
        public const int ClaimStandardFloorT = 50;
        public const int ClaimRegistrarPaperFloorT = 100;
        public const int ProspectorStandardTripT = 12;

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
                        PlotCommand = c.PlotCommand ?? string.Empty,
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
                    plan.AdvisoryNote = $"{plan.NeedsWorkCount} claim(s) need {totalRemT}t mined (~{totalTrips} Prospector trips at 12t) to qualify for renewal; cash covers {FormatMinorCreditsCompact(plan.TotalRenewalReserveMinor)} reserve.";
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
                for (int i = 0; i < triangles.Count; i++)
                    if (triangles[i].NetTakeHomeMinor > 0L) { topTri = triangles[i]; break; }
            }
            RoundTripCircuitRow topCir = null;
            if (circuits != null)
            {
                for (int i = 0; i < circuits.Count; i++)
                    if (circuits[i].NetTakeHomeMinor > 0L) { topCir = circuits[i]; break; }
            }

            bool chooseTri = topTri != null &&
                (topCir == null ||
                 topTri.NetMinorPerIcDay > topCir.NetMinorPerIcDay ||
                 (topTri.NetMinorPerIcDay == topCir.NetMinorPerIcDay && topTri.NetTakeHomeMinor >= topCir.NetTakeHomeMinor));

            if (chooseTri && topTri != null)
            {
                plan.SourceKind = "triangle";
                plan.RouteLabel = topTri.RouteLabel;
                plan.EstNetProfitMinor = topTri.NetTakeHomeMinor;
                plan.EstNetPerIcDayMinor = topTri.NetMinorPerIcDay;
                plan.TotalIcDays = topTri.TotalIcDays;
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
                plan.EstNetProfitMinor = topCir.NetTakeHomeMinor;
                plan.EstNetPerIcDayMinor = topCir.NetMinorPerIcDay;
                plan.TotalIcDays = topCir.RoundTripIcDays;
                plan.Leg1CapitalNeededMinor = (topCir.Outbound != null && topCir.Outbound.RecommendedQty > 0)
                    ? topCir.Outbound.BuyUnitMinor * topCir.Outbound.RecommendedQty
                    : 0L;
                AppendAutopilotLegCommands(plan.Commands, topCir.Outbound, topCir.DestPortId, includeConsumableFill);
                AppendAutopilotLegCommands(plan.Commands, topCir.Backhaul, topCir.OriginPortId, false);
            }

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
                plan.AdvisoryNote = $"{plan.RouteLabel} requires {plan.OrderCount} sailing orders, but only {remSlots}/16 slots are free.";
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
                plan.AdvisoryNote = $"Compiled {plan.OrderCount} protected +ship/order step(s) for {plan.RouteLabel} (~+{FormatMinorCreditsCompact(plan.EstNetProfitMinor)} net, {FormatMinorCreditsCompact(plan.EstNetPerIcDayMinor)}/IC day).";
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
            long totalInv = Math.Max(lockerCargo, cargoLiquidation != null ? cargoLiquidation.TotalLocalValueMinor : 0L);
            long holdCargo = Math.Max(0L, totalInv - lockerCargo);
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

        private static (string Tier, int Rank, string Label) ClassifyRefitCashflowTier(ParsedBayQuotedJob job)
        {
            string k = (job.Kind ?? string.Empty).ToLowerInvariant();
            string hay = $"{job.Target} {job.Description}";
            if (k == "rebuild" || k == "armor" || RxBayFlightCritical.IsMatch(hay))
                return ("flight_critical", 0, "Flight Critical");
            if (k == "unjam" || k == "rearm" || k == "recharge" || RxBayCombatReady.IsMatch(hay))
                return ("combat_sensors", 1, "Combat/Sensors");
            return ("utility", 2, "Utility");
        }

        public static RefitCashflowSequencePlan BuildRefitCashflowSequencer(
            ParsedBayReport bayReport,
            long creditsMinor,
            string fallbackHullRef = "ship")
        {
            string hullRef = (bayReport != null && !string.IsNullOrWhiteSpace(bayReport.HullRef))
                ? bayReport.HullRef.Trim()
                : (!string.IsNullOrWhiteSpace(fallbackHullRef) ? fallbackHullRef.Trim() : "ship");
            long cash = Math.Max(0L, creditsMinor);
            var plan = new RefitCashflowSequencePlan
            {
                HullRef = hullRef,
                CashMinor = cash,
                InspectBayCommand = $"+bay {hullRef}"
            };

            var decorated = new List<(ParsedBayQuotedJob Job, string Tier, int Rank, string Label, long Cost, int Mins, bool Blocked)>();
            if (bayReport != null && bayReport.QuotedJobs != null)
            {
                for (int i = 0; i < bayReport.QuotedJobs.Count; i++)
                {
                    var j = bayReport.QuotedJobs[i];
                    var t = ClassifyRefitCashflowTier(j);
                    long cost = ParseBayQuoteCreditsMinor(j.CostText) +
                        (!string.IsNullOrEmpty(j.StorePartCostText) ? ParseBayQuoteCreditsMinor(j.StorePartCostText) : 0L);
                    int mins = ParseBayQuoteMinutes(j.HoursText);
                    bool blocked = !string.IsNullOrEmpty(j.StorePartUnavailable);
                    decorated.Add((j, t.Tier, t.Rank, t.Label, cost, mins, blocked));
                }
            }

            decorated.Sort((a, b) =>
            {
                int cmp = a.Rank.CompareTo(b.Rank);
                if (cmp != 0) return cmp;
                if (a.Blocked != b.Blocked) return a.Blocked ? 1 : -1;
                cmp = a.Cost.CompareTo(b.Cost);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.Job.OrderToken, b.Job.OrderToken);
            });

            var affordableTokens = new List<string>();
            long runningSpend = 0L;
            long totalSeqCost = 0L;
            int affordCnt = 0;
            int blockedCnt = 0;
            int unaffordCnt = 0;
            string firstBreak = string.Empty;

            for (int i = 0; i < decorated.Count; i++)
            {
                var d = decorated[i];
                totalSeqCost += d.Cost;
                bool funded = false;
                long cumForRow = runningSpend + d.Cost;

                if (d.Blocked)
                {
                    blockedCnt++;
                    funded = runningSpend + d.Cost <= cash;
                }
                else if (runningSpend + d.Cost <= cash)
                {
                    runningSpend += d.Cost;
                    cumForRow = runningSpend;
                    funded = true;
                    affordCnt++;
                    if (!string.IsNullOrEmpty(d.Job.OrderToken) && !affordableTokens.Contains(d.Job.OrderToken))
                        affordableTokens.Add(d.Job.OrderToken);
                }
                else
                {
                    unaffordCnt++;
                    if (string.IsNullOrEmpty(firstBreak)) firstBreak = d.Job.Description ?? string.Empty;
                }

                plan.Steps.Add(new RefitCashflowStep
                {
                    OrderToken = d.Job.OrderToken ?? string.Empty,
                    Description = d.Job.Description ?? string.Empty,
                    Kind = d.Job.Kind ?? string.Empty,
                    Tier = d.Tier,
                    TierLabel = d.Label,
                    JobCostMinor = d.Cost,
                    Minutes = d.Mins,
                    CumulativeCostMinor = cumForRow,
                    CashAfterMinor = cash - cumForRow,
                    FundedByCash = funded,
                    BlockedByPart = d.Blocked,
                    MissingPartNotice = d.Job.StorePartUnavailable ?? string.Empty,
                    SingleOrderCommand = (!d.Blocked && !string.IsNullOrEmpty(d.Job.OrderToken))
                        ? BuildBaySelectiveOrderCommand(hullRef, new[] { d.Job.OrderToken })
                        : string.Empty
                });
            }

            plan.TotalJobCount = plan.Steps.Count;
            plan.AffordableJobCount = affordCnt;
            plan.BlockedByPartCount = blockedCnt;
            plan.UnaffordableJobCount = unaffordCnt;
            plan.TotalSequenceCostMinor = totalSeqCost;
            plan.AffordableBatchCostMinor = runningSpend;
            plan.RemainingCashAfterAffordableMinor = Math.Max(0L, cash - runningSpend);
            plan.TotalShortfallMinor = Math.Max(0L, totalSeqCost - cash);
            plan.FirstLiquidityBreakJob = firstBreak;
            plan.MaxAffordableOrderCommand = affordableTokens.Count > 0
                ? BuildBaySelectiveOrderCommand(hullRef, affordableTokens)
                : string.Empty;

            if (plan.TotalJobCount == 0)
            {
                plan.Status = "no_quotes";
                plan.StatusLabel = "No Quoted Repairs";
                plan.AdvisoryNote = $"Run +bay {hullRef} in a workshop or carrier bay to sequence repair jobs against cashflow.";
            }
            else if (affordCnt == plan.TotalJobCount)
            {
                plan.Status = "all_funded";
                plan.StatusLabel = $"All {plan.TotalJobCount} Funded";
                plan.AdvisoryNote = $"All {plan.TotalJobCount} quoted repair job(s) ({FormatMinorCreditsCompact(runningSpend)}) fit inside liquid cash with {FormatMinorCreditsCompact(plan.RemainingCashAfterAffordableMinor)} left over.";
            }
            else if (affordCnt > 0)
            {
                plan.Status = "partial_funded";
                plan.StatusLabel = $"Fund {affordCnt}/{plan.TotalJobCount} Now";
                string blkPart = blockedCnt > 0 ? $"; {blockedCnt} blocked by missing workshop part" : string.Empty;
                string brkPart = !string.IsNullOrEmpty(firstBreak) ? $"; cash breaks at \"{firstBreak}\"" : string.Empty;
                plan.AdvisoryNote = $"Execute top {affordCnt} priority repair(s) now ({FormatMinorCreditsCompact(runningSpend)}){blkPart}{brkPart}.";
            }
            else if (blockedCnt == plan.TotalJobCount)
            {
                plan.Status = "parts_blocked";
                plan.StatusLabel = "Missing Parts";
                plan.AdvisoryNote = $"All {plan.TotalJobCount} quoted repair job(s) require parts missing from workshop stores — source spares first.";
            }
            else
            {
                plan.Status = "cash_blocked";
                plan.StatusLabel = $"Short {FormatMinorCreditsCompact(plan.TotalShortfallMinor)}";
                string brkPart = !string.IsNullOrEmpty(firstBreak) ? $" (\"{firstBreak}\")" : string.Empty;
                plan.AdvisoryNote = $"Cash ({FormatMinorCreditsCompact(cash)}) cannot cover even the highest-priority repair{brkPart} — short {FormatMinorCreditsCompact(plan.TotalShortfallMinor)} overall.";
            }

            return plan;
        }

        // ── Wave PK: Bay Workshop Tariff Multiplier Auditor & Order-Book Depth VWAP Slippage Calculator ──

        public const long WorkshopTariffStructuralPtMinor = 100L;
        public const int WorkshopTariffStructuralPtIcSecs = 36;
        public const long WorkshopTariffReconstructMinor = 80000L;
        public const int WorkshopTariffReconstructIcSecs = 28800;
        public const long WorkshopTariffRepairCompMinor = 20000L;
        public const int WorkshopTariffRepairCompIcSecs = 7200;
        public const long WorkshopTariffReplaceCompMinor = 40000L;
        public const int WorkshopTariffReplaceCompIcSecs = 14400;
        public const long WorkshopTariffAmmoRoundMinor = 25L;
        public const int WorkshopTariffRearmIcSecs = 1800;
        public const int WorkshopTariffMinMultPermille = 500;
        public const int WorkshopTariffMaxMultPermille = 2000;

        public static WorkshopTariffAuditPlan BuildWorkshopTariffAuditor(
            ParsedBayReport bayReport,
            string currentVenueId = null,
            string fallbackHullRef = "ship")
        {
            string hullRef = (bayReport != null && !string.IsNullOrWhiteSpace(bayReport.HullRef))
                ? bayReport.HullRef.Trim()
                : (!string.IsNullOrWhiteSpace(fallbackHullRef) ? fallbackHullRef.Trim() : "ship");
            string curPort = NormalizeSpreadPortKey(currentVenueId, null);
            string altPort = string.Equals(curPort, "ceres", StringComparison.OrdinalIgnoreCase) ? "stickney" : "ceres";

            int missingPts = 0;
            int destSecs = 0;
            int dmgComps = 0;
            int destComps = 0;
            int missingRounds = 0;
            int rearmComps = 0;

            if (bayReport != null && bayReport.HasReport)
            {
                for (int i = 0; i < bayReport.Sections.Count; i++)
                {
                    var sec = bayReport.Sections[i];
                    missingPts += Math.Max(0, sec.Max - sec.Current);
                    string cond = (sec.Condition ?? string.Empty).ToLowerInvariant();
                    if (sec.Current <= 0 || cond.Contains("destroy") || cond.Contains("wreck") || cond.Contains("shell"))
                        destSecs++;
                }
                for (int i = 0; i < bayReport.Components.Count; i++)
                {
                    var comp = bayReport.Components[i];
                    string cond = (comp.Condition ?? string.Empty).ToLowerInvariant();
                    if (cond.Contains("destroy") || cond.Contains("ruin") || cond.Contains("missing"))
                        destComps++;
                    else if (cond.Contains("damag") || cond.Contains("jam") || cond.Contains("fault"))
                        dmgComps++;
                    if (comp.HasAmmo && comp.AmmoMax > comp.AmmoCurrent)
                    {
                        missingRounds += comp.AmmoMax - comp.AmmoCurrent;
                        rearmComps++;
                    }
                }
            }

            long baseline =
                missingPts * WorkshopTariffStructuralPtMinor +
                destSecs * WorkshopTariffReconstructMinor +
                dmgComps * WorkshopTariffRepairCompMinor +
                destComps * WorkshopTariffReplaceCompMinor +
                missingRounds * WorkshopTariffAmmoRoundMinor;

            long icSecs =
                (long)missingPts * WorkshopTariffStructuralPtIcSecs +
                (long)destSecs * WorkshopTariffReconstructIcSecs +
                (long)dmgComps * WorkshopTariffRepairCompIcSecs +
                (long)destComps * WorkshopTariffReplaceCompIcSecs +
                (long)rearmComps * WorkshopTariffRearmIcSecs;
            int estMins = TacSimTradeAndShipState.RoundHalfUpInt(icSecs / 60.0);

            long minBand = TacSimTradeAndShipState.RoundHalfUp((baseline * (double)WorkshopTariffMinMultPermille) / 1000.0);
            long maxBand = TacSimTradeAndShipState.RoundHalfUp((baseline * (double)WorkshopTariffMaxMultPermille) / 1000.0);

            long? actualQuoted = null;
            if (bayReport != null && bayReport.HasReport)
            {
                if (bayReport.QuotedJobs.Count > 0)
                {
                    long sum = 0L;
                    for (int i = 0; i < bayReport.QuotedJobs.Count; i++)
                        sum += ParseBayQuoteCreditsMinor(bayReport.QuotedJobs[i].CostText);
                    if (sum > 0L) actualQuoted = sum;
                }
                else if (!string.IsNullOrEmpty(bayReport.AllQuoteCost))
                {
                    long pa = ParseBayQuoteCreditsMinor(bayReport.AllQuoteCost);
                    if (pa > 0L) actualQuoted = pa;
                }
            }

            int? impliedPermille = (actualQuoted.HasValue && baseline > 0L)
                ? (int?)TacSimTradeAndShipState.RoundHalfUpInt((actualQuoted.Value * 1000.0) / baseline)
                : null;
            string impliedLabel = impliedPermille.HasValue
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.00}x", impliedPermille.Value / 1000.0)
                : "1.00x est";

            string verdict = "undamaged";
            string verdictLabel = "No Repair Needed";
            string note = $"Run +bay {hullRef} to benchmark local workshop pricing against the 0.50x–2.00x standard tariff.";
            string altCmd = string.Empty;

            if (baseline > 0L || actualQuoted.HasValue)
            {
                if (impliedPermille.HasValue)
                {
                    if (impliedPermille.Value <= 850)
                    {
                        verdict = "bargain";
                        verdictLabel = $"Bargain ({impliedLabel})";
                        note = $"Quoted labor {FormatMinorCreditsCompact(actualQuoted.Value)} beats 1.00x baseline ({FormatMinorCreditsCompact(baseline)}) — great workshop rate to repair now.";
                    }
                    else if (impliedPermille.Value <= 1250)
                    {
                        verdict = "standard";
                        verdictLabel = $"Fair Tariff ({impliedLabel})";
                        note = $"Quoted labor {FormatMinorCreditsCompact(actualQuoted.Value)} tracks standard 1.00x schedule ({FormatMinorCreditsCompact(baseline)}, ~{TacSimTradeAndShipState.RoundHalfUpInt(estMins / 60.0)}h IC).";
                    }
                    else
                    {
                        verdict = "markup";
                        verdictLabel = $"High Markup ({impliedLabel})";
                        altCmd = $"+ship/plan {altPort}";
                        note = $"Quoted labor {FormatMinorCreditsCompact(actualQuoted.Value)} is {impliedLabel} of baseline ({FormatMinorCreditsCompact(baseline)}) — consider limping to {altPort} if flight-safe.";
                    }
                }
                else
                {
                    verdict = "estimate_only";
                    verdictLabel = $"Est {FormatMinorCreditsCompact(baseline)}";
                    note = $"Pre-quote tariff band: {FormatMinorCreditsCompact(minBand)} (0.5x) – {FormatMinorCreditsCompact(maxBand)} (2.0x), baseline {FormatMinorCreditsCompact(baseline)} (~{estMins}m IC).";
                }
            }

            return new WorkshopTariffAuditPlan
            {
                HullRef = hullRef,
                StructuralPointsMissing = missingPts,
                DestroyedSectionsCount = destSecs,
                DamagedComponentsCount = dmgComps,
                DestroyedComponentsCount = destComps,
                MissingAmmoRounds = missingRounds,
                BaselineTariffMinor = baseline,
                MinBandMinor = minBand,
                MaxBandMinor = maxBand,
                EstBaselineIcMinutes = estMins,
                ActualQuotedLaborMinor = actualQuoted,
                ImpliedMultiplierPermille = impliedPermille,
                ImpliedMultiplierLabel = impliedLabel,
                Verdict = verdict,
                VerdictLabel = verdictLabel,
                AdvisoryNote = note,
                InspectBayCommand = $"+bay {hullRef}",
                AltWorkshopPlanCommand = altCmd
            };
        }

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

            long cargoMaxKg = (trade != null && trade.HoldMassLimitTonnes > 0) ? trade.HoldMassLimitTonnes * 1000L : 60000L;
            long cargoMaxL = (trade != null && trade.HoldVolumeLimitL > 0L)
                ? trade.HoldVolumeLimitL
                : ((trade != null && trade.HoldVolumeLimitM3 > 0f) ? (long)Math.Round(trade.HoldVolumeLimitM3 * 1000f) : 80000L);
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

    public sealed class ParsedCorridorLegInfo
    {
        public int LegNumber;
        public string ToPlaceId = string.Empty;
        public int UnladenSeconds = -1;
        public string BodySpanText = string.Empty;
        public int Hazard = -1;
        public int Interdiction = -1;
        public bool RaisesInterception;
        public string DomainStatus = string.Empty;
        public string DomainNote = string.Empty;
    }

    public sealed class ParsedVendorCustodyOffer
    {
        public string ContractId = string.Empty;
        public string AcceptCommand = string.Empty;
        public string ShowCommand = string.Empty;
        public string SummaryText = string.Empty;
    }

    public sealed class ParsedRulesPackSummary
    {
        public string PackRef = string.Empty;
        public string Kind = string.Empty;
        public int EntryCount;
        public string DigestShort = string.Empty;
        public string ShowCommand = string.Empty;
    }

    public sealed class ParsedCorridorAtlasAndClockDesk
    {
        public bool HasData;
        public string CorridorId = string.Empty;
        public string FromPlaceId = string.Empty;
        public string ToPlaceId = string.Empty;
        public int LegCount;
        public string DriveClass = string.Empty;
        public int Propellant;
        public string Controller = string.Empty;
        public string DirectChordText = string.Empty;
        public string InterdictedVerdict = string.Empty;
        public ParsedVendorCustodyOffer VendorCustodyOffer;
        public bool HasWorldTime;
        public int WorldTimeGeneration;
        public int WorldTimeRate;
        public string WorldTimeAnchor = string.Empty;
        public string WorldTimeFrozenText = string.Empty;
        public string WorldTimeSummaryText = string.Empty;
        public string PackShowHeader = string.Empty;
        public string PackNextShowCommand = string.Empty;
        public string LatestNotice = string.Empty;
        public List<ParsedCorridorLegInfo> Legs { get; } = new List<ParsedCorridorLegInfo>();
        public List<string> WorldTimePolicies { get; } = new List<string>();
        public List<ParsedRulesPackSummary> Packs { get; } = new List<ParsedRulesPackSummary>();
        public List<string> PackEntries { get; } = new List<string>();
    }

    public sealed class ParsedMindMarketListingRow
    {
        public string Code = string.Empty;
        public string Name = string.Empty;
        public string Form = string.Empty;
        public string CoreClass = string.Empty;
        public string PriceText = string.Empty;
        public int TermDays;
        public int GraceDays;
        public string Flags = string.Empty;
        public string DetailCommand = string.Empty;
        public string QuoteCommand = string.Empty;
    }

    public sealed class ParsedMindListingDetail
    {
        public string Code = string.Empty;
        public string Name = string.Empty;
        public string Form = string.Empty;
        public string CoreClass = string.Empty;
        public string TermsText = string.Empty;
        public string SplitText = string.Empty;
        public string QuoteState = "none";
        public string QuoteStatusText = string.Empty;
    }

    public sealed class ParsedMindHoldingRow
    {
        public string Kind = string.Empty;
        public string Id = string.Empty;
        public string LineKind = string.Empty;
        public string Name = string.Empty;
        public string Form = string.Empty;
        public string PhaseAndFlags = string.Empty;
    }

    public sealed class ParsedMindWaitingPurchase
    {
        public string Code = string.Empty;
        public string CompleteCommand = string.Empty;
        public string RefundCommand = string.Empty;
    }

    public sealed class ParsedMindRenewalOffer
    {
        public string LicenseId = string.Empty;
        public string PriceText = string.Empty;
        public int TermDays;
        public int GraceDays;
        public int HoursLeft;
        public string PayCommand = string.Empty;
        public string DeclineCommand = string.Empty;
    }

    public sealed class ParsedMindPrivateTradeOffer
    {
        public string Kind = string.Empty;
        public string SubjectId = string.Empty;
        public string PriceText = string.Empty;
        public string PriceAmountToken = string.Empty;
        public int MinutesLeft;
        public string AcceptCommand = string.Empty;
    }

    public sealed class ParsedMindMarketDesk
    {
        public bool HasData;
        public bool ListingsEmpty;
        public string ListingsNextCode = string.Empty;
        public ParsedMindListingDetail Detail;
        public bool HoldingsEmpty;
        public string HoldingsMoreCommand = string.Empty;
        public ParsedMindRenewalOffer RenewalOffer;
        public string LatestNotice = string.Empty;
        public List<ParsedMindMarketListingRow> Listings { get; } = new List<ParsedMindMarketListingRow>();
        public List<ParsedMindHoldingRow> Holdings { get; } = new List<ParsedMindHoldingRow>();
        public List<ParsedMindWaitingPurchase> WaitingPurchases { get; } = new List<ParsedMindWaitingPurchase>();
        public List<ParsedMindPrivateTradeOffer> PrivateTradeOffers { get; } = new List<ParsedMindPrivateTradeOffer>();
    }

    public sealed class ParsedSortiePresetRow
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Revision = string.Empty;
        public string LoadCommand = string.Empty;
        public string DropCommand = string.Empty;
    }

    public sealed class ParsedSortieDraftRow
    {
        public string Id = string.Empty;
        public string Revision = string.Empty;
        public string OrganizerId = string.Empty;
        public string PlanCommand = string.Empty;
        public string ActiveCommand = string.Empty;
    }

    public sealed class ParsedSortieActiveSlot
    {
        public int Slot;
        public string UnitId = string.Empty;
        public string ControllerLabel = string.Empty;
        public string SeatCommand = string.Empty;
    }

    public sealed class ParsedSortieActiveRoster
    {
        public string Status = string.Empty;
        public string DraftId = string.Empty;
        public string ActivationRev = string.Empty;
        public string SourceRev = string.Empty;
        public string Duty = string.Empty;
        public string PreflightCommand = string.Empty;
        public string DeactivateCommand = string.Empty;
        public string ChatCommand = string.Empty;
        public List<ParsedSortieActiveSlot> Slots { get; } = new List<ParsedSortieActiveSlot>();
    }

    public sealed class ParsedStationBilletRow
    {
        public string UnitLabel = string.Empty;
        public string UnitId = string.Empty;
        public string Station = string.Empty;
        public string Role = string.Empty;
        public bool Focused;
        public string FocusCommand = string.Empty;
        public string ReleaseCommand = string.Empty;
        public string CancelCommand = string.Empty;
    }

    public sealed class ParsedSortiePlanningAndStationDesk
    {
        public bool HasData;
        public bool PlansEmpty;
        public bool InvitationsEmpty;
        public string WorkPointText = string.Empty;
        public string EditableDraftRev = string.Empty;
        public string AcceptFenceCommand = string.Empty;
        public string ReadyFenceCommand = string.Empty;
        public string DeclineFenceCommand = string.Empty;
        public ParsedSortieActiveRoster ActiveRoster;
        public bool BilletsEmpty;
        public string DrivingStatusText = string.Empty;
        public string DrivingUnitId = string.Empty;
        public string DrivingStation = string.Empty;
        public string LatestNotice = string.Empty;
        public List<ParsedSortiePresetRow> Presets { get; } = new List<ParsedSortiePresetRow>();
        public List<ParsedSortieDraftRow> Drafts { get; } = new List<ParsedSortieDraftRow>();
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

    public sealed class ParsedMindDraftInfo
    {
        public string Name = string.Empty;
        public int Bytes;
        public string DeclaredClass = string.Empty;
        public int Edit;
        public string Revision = string.Empty;
        public int NamedVersions;
    }

    public sealed class ParsedMindCheckReport
    {
        public string Picture = string.Empty;
        public bool Armed;
        public int Ops;
        public int Fees;
        public int Intents;
        public string Fault = string.Empty;
    }

    public sealed class ParsedMindProvingRun
    {
        public string Id = string.Empty;
        public string Status = string.Empty;
        public int Games;
        public string UnitMinutes = string.Empty;
        public bool IsDetailed;
        public string ProvingCommand = string.Empty;
        public string ReportCommand = string.Empty;
        public string CancelCommand = string.Empty;
        public string ForgetCommand = string.Empty;
    }

    public sealed class ParsedMindProvingReport
    {
        public string RunId = string.Empty;
        public int Page;
        public int TotalPages;
        public string PrevCommand = string.Empty;
        public string NextCommand = string.Empty;
        public List<string> Lines { get; } = new List<string>();
    }

    public sealed class ParsedMindDoctrineLesson
    {
        public string Preset = string.Empty;
        public string Summary = string.Empty;
        public string ReadCommand = string.Empty;
    }

    public sealed class ParsedMindDoctrinePage
    {
        public string Preset = string.Empty;
        public string Summary = string.Empty;
        public List<string> CardLines { get; } = new List<string>();
    }

    public sealed class ParsedJourneyAndMindWorkshopDesk
    {
        public bool HasData;
        public bool JourneysEmpty;
        public ParsedCarrierJourneyDetail JourneyDetail;
        public bool DraftsEmpty;
        public ParsedMindDraftInfo DraftInfo;
        public string PendingReserveFileCommand = string.Empty;
        public bool ProvingRunsEmpty;
        public ParsedMindProvingReport ProvingReport;
        public ParsedMindDoctrinePage DoctrinePage;
        public string LatestNotice = string.Empty;
        public List<ParsedCarrierJourneyRow> Journeys { get; } = new List<ParsedCarrierJourneyRow>();
        public List<string> DraftNames { get; } = new List<string>();
        public List<ParsedMindCheckReport> CheckReports { get; } = new List<ParsedMindCheckReport>();
        public List<ParsedMindProvingRun> ProvingRuns { get; } = new List<ParsedMindProvingRun>();
        public List<ParsedMindDoctrineLesson> DoctrineLessons { get; } = new List<ParsedMindDoctrineLesson>();
    }

    public sealed class ParsedRecoveryLoaner
    {
        public string LoanerId = string.Empty;
        public string Tier = string.Empty;
        public string ContractId = string.Empty;
        public string ReturnCommand = string.Empty;
        public string ContractShowCommand = string.Empty;
    }

    public sealed class ParsedSensorContactRow
    {
        public string Id = string.Empty;
        public int Generation;
        public int Revision;
        public string State = string.Empty;
        public string Age = string.Empty;
        public string Band = string.Empty;
        public string Source = string.Empty;
        public string InspectCommand = string.Empty;
    }

    public sealed class ParsedPropEnvelopeRow
    {
        public string Id = string.Empty;
        public int Revision;
        public string State = string.Empty;
        public string HopsText = string.Empty;
        public string Age = string.Empty;
        public string From = string.Empty;
        public string Payload = string.Empty;
        public string AckCommand = string.Empty;
    }

    public sealed class ParsedRecoveryAndContactsDesk
    {
        public bool HasData;
        public int? WaitingCount;
        public int? LoanersOut;
        public List<string> Tiers { get; } = new List<string>();
        public string ApplicationTier = string.Empty;
        public string ApplicationState = string.Empty;
        public int? QueuePosition;
        public ParsedRecoveryLoaner ActiveLoaner;
        public string LastReturnedLoanerId = string.Empty;
        public bool LossCovered;
        public bool CoverVoided;
        public bool? Eligible;
        public int? AccessibleAssets;
        public string EligibilityText = string.Empty;
        public string CooldownUntilIc = string.Empty;
        public bool ContactsEmpty;
        public bool EnvelopesEmpty;
        public int OlderEnvelopesHidden;
        public string LatestNotice = string.Empty;
        public List<ParsedSensorContactRow> Contacts { get; } = new List<ParsedSensorContactRow>();
        public List<ParsedPropEnvelopeRow> Envelopes { get; } = new List<ParsedPropEnvelopeRow>();
    }

    public sealed class ParsedFormationQualification
    {
        public string Scope = string.Empty;
        public string Status = string.Empty;
    }

    public sealed class ParsedFormationRow
    {
        public string Id = string.Empty;
        public string Kind = string.Empty;
        public string ScopeId = string.Empty;
        public int MemberCount;
        public string ParentId = string.Empty;
        public string ShowCommand = string.Empty;
        public string DetachCommand = string.Empty;
        public List<ParsedFormationQualification> Qualifications { get; } = new List<ParsedFormationQualification>();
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
        public bool FormationsEmpty;
        public bool OperationsEmpty;
        public string LatestCreatedFormationId = string.Empty;
        public string LatestDeclaredOpId = string.Empty;
        public string LatestNotice = string.Empty;
        public List<ParsedFormationRow> Formations { get; } = new List<ParsedFormationRow>();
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
        public string OrderCommand = string.Empty;
    }

    public sealed class BayTriageBucketSummary
    {
        public string Kind = string.Empty;
        public string Label = string.Empty;
        public int JobCount;
        public long EstimatedCostMinor;
        public string EstimatedCostText = "0cr";
        public int EstimatedMinutes;
        public string EstimatedTimeText = "0h00";
        public int MissingStorePartsCount;
        public bool Affordable;
        public long ShortfallMinor;
        public string OrderCommand = string.Empty;
        public List<string> Tokens { get; } = new List<string>();
    }

    public sealed class BayTriagePlan
    {
        public string HullRef = string.Empty;
        public BayTriageBucketSummary FlightReady = new BayTriageBucketSummary();
        public BayTriageBucketSummary CombatReady = new BayTriageBucketSummary();
        public BayTriageBucketSummary FullOverhaul = new BayTriageBucketSummary();
        public BayTriageBucketSummary Selected = new BayTriageBucketSummary();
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
        public string Stage1OrderCommand = string.Empty;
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
        public long? BestAskUnitMinor;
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
        public bool AllLocallyBuyable;
        public long? EstimatedShortfallCostMinor;
        public long CreditsMinor;
        public bool Affordable;
        public long CreditShortfallMinor;
        public string QuoteRecipeCommand = string.Empty;
        public string OrderRecipeCommand = string.Empty;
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
        public int RoundTripIcDays;
        public int EstPropellantTonnes;
        public int EstProvisionsCrewDays;
        public long PropellantCostMinor;
        public long ProvisionsCostMinor;
        public long OperatingCostMinor;
        public RoundTripCircuitLeg Outbound = new RoundTripCircuitLeg();
        public RoundTripCircuitLeg Backhaul;
        public long GrossLoopProfitMinor;
        public int CoopSharePermille;
        public long CoopShareDeductionMinor;
        public long NetTakeHomeMinor;
        public long NetMinorPerIcDay;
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
        public string BestCircuitLabel = string.Empty;
        public long? BestCircuitNetMinor;
        public int? BestCircuitIcDays;
        public int? TripsToBuyout;
        public int? EstIcDaysToBuyout;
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
        public readonly string[] MatchKeywords;

        public ShippedRefitPartDef(
            string partId,
            string shortSlug,
            string label,
            string category,
            string worksRecipeId,
            int massKg,
            int volumeL,
            long referenceMinor,
            string[] matchKeywords)
        {
            PartId = partId;
            ShortSlug = shortSlug;
            Label = label;
            Category = category;
            WorksRecipeId = worksRecipeId;
            MassKg = massKg;
            VolumeL = volumeL;
            ReferenceMinor = referenceMinor;
            MatchKeywords = matchKeywords;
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
        public long? BuyVsCraftSavingsMinor;
        public string Verdict = "unquoted";
        public string VerdictLabel = "Check Works";
        public string FitCommand = string.Empty;
        public string MarketQuoteCommand = string.Empty;
        public string WorksQuoteCommand = string.Empty;
    }

    public sealed class BayStrippablePartRow
    {
        public string ComponentName = string.Empty;
        public string Section = string.Empty;
        public string Condition = string.Empty;
        public string MatchedPartId = string.Empty;
        public string MatchedPartLabel = string.Empty;
        public int MassKg;
        public long EstimatedValueMinor;
        public bool Strippable;
        public string StripCommand = string.Empty;
    }

    public sealed class BayStripVsRepairPlan
    {
        public bool HasReport;
        public string HullRef = string.Empty;
        public string HullName = string.Empty;
        public long TotalRepairCostMinor;
        public long TotalIntactPartsValueMinor;
        public long TotalBaleMetalsValueMinor;
        public int StrippableCount;
        public string Verdict = "clean";
        public string VerdictLabel = "No Damage";
        public string VerdictNote = string.Empty;
        public List<BayStrippablePartRow> Parts { get; } = new List<BayStrippablePartRow>();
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
        public long? FullHoldRefinedValueMinor;
        public long BestFullHoldValueMinor;
        public bool RecommendRefine;
        public int StowedTonnes;
        public long StowedRawValueMinor;
        public int MatchingDepositCount;
        public string TopDepositId = string.Empty;
        public string TopDepositGradeBand = string.Empty;
        public string SurveyCommand = string.Empty;
        public string CycleCommand = string.Empty;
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
        public readonly string[] MatchKeywords;

        public ShippedMunitionDef(
            string goodId,
            string label,
            string ledgerUnit,
            int roundsPerUnit,
            int massKg,
            int volumeL,
            long referenceMinor,
            string worksRecipeId,
            int worksOutputUnits,
            string[] matchKeywords)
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
            MatchKeywords = matchKeywords;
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
        public long? BuyShortfallCostMinor;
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
        public string HullRef = string.Empty;
        public bool HasAnyBayAmmoShortage;
        public int TotalShortfallUnits;
        public long TotalEstimatedBuyCostMinor;
        public string BayRearmCommand = string.Empty;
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
        public int LocalSellQty;
        public long LocalValueMinor;
        public string RemoteBestPortId = string.Empty;
        public string RemoteBestPortName = string.Empty;
        public long? RemoteBestBidMinor;
        public long? RemoteValueMinor;
        public long? HaulUpliftMinor;
        public string CorridorRiskTier = "low";
        public string CorridorHazardHint = string.Empty;
        public string RefineRecipeId = string.Empty;
        public int RefineBatches;
        public long? RefinedValueMinor;
        public long? RefineUpliftMinor;
        public string BestAction = "hold_no_bid";
        public string BestActionLabel = "No Local Bid";
        public long BestValueMinor;
        public string SellLocalCommand = string.Empty;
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
        public long MassLimitKg = 20000L;
        public long VolumeL;
        public long VolumeLimitL = 40000L;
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

    public sealed class IndustryQueueMaterialShortfall
    {
        public string GoodId = string.Empty;
        public int TotalNeededQty;
        public int StowedQty;
        public int NetShortfallQty;
        public ulong? BestAskListingId;
        public long? BestAskUnitMinor;
        public int LocalAvailableQty;
        public long? EstimatedBuyCostMinor;
        public int QuoteQty;
        public string MarketQuoteCommand = string.Empty;
    }

    public sealed class IndustryQueueOrderSummary
    {
        public string OrderId = string.Empty;
        public bool IsYard;
        public string Recipe = string.Empty;
        public int Quantity = 1;
        public IndustryOrderPhase Phase = IndustryOrderPhase.Queued;
        public bool CanDeliverFromHold;
        public string DeliverCommand = string.Empty;
        public string BuyCommand = string.Empty;
        public string CollectCommand = string.Empty;
    }

    public sealed class IndustryQueueTrackerPlan
    {
        public int ActiveOrderCount;
        public int ReadyCount;
        public int NeedsBillCount;
        public int RunningCount;
        public int QueuedCount;
        public int DeliverableOrderCount;
        public string PriorityActionLabel = string.Empty;
        public string PriorityActionCommand = string.Empty;
        public bool PriorityRequiresConfirm;
        public long? TotalEstimatedShortfallCostMinor;
        public long CreditsMinor;
        public bool Affordable;
        public long CreditShortfallMinor;
        public string RefreshWorksCommand = "+works";
        public string RefreshYardCommand = "+yard";
        public List<IndustryQueueOrderSummary> Orders { get; } = new List<IndustryQueueOrderSummary>();
        public List<IndustryQueueMaterialShortfall> ConsolidatedShortfalls { get; } = new List<IndustryQueueMaterialShortfall>();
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
        public bool RoundTripReserve = true;
        public int CrewCount = 1;
        public int EstTransitDays;
        public int HavePropellantTonnes;
        public int MaxPropellantTonnes = 80;
        public int RequiredPropellantTonnes;
        public int MissingPropellantTonnes;
        public ulong? PropellantAskListingId;
        public long PropellantTopUpCostMinor;
        public string PropellantQuoteCommand = string.Empty;
        public int HaveProvisionsDays;
        public int MaxProvisionsDays = 120;
        public int RequiredProvisionsDays;
        public int MissingProvisionsDays;
        public ulong? ProvisionsAskListingId;
        public long ProvisionsTopUpCostMinor;
        public string ProvisionsQuoteCommand = string.Empty;
        public long TotalTopUpCostMinor;
        public long CreditsMinor;
        public bool Affordable;
        public long CreditShortfallMinor;
        public bool HullDamaged;
        public bool OrdnanceShort;
        public string Status = "ready";
        public string StatusLabel = "Cleared to Depart";
        public string PlotRouteCommand = string.Empty;
        public string InspectBayCommand = string.Empty;
        public string RearmBayCommand = string.Empty;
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
        public int? TripsToDebtFree;
        public int? EstIcDaysToDebtFree;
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

    public sealed class StackedDestinationJob
    {
        public string Key = string.Empty;
        public string Kind = string.Empty;
        public string Subject = string.Empty;
        public string PayText = string.Empty;
        public long PayMinor;
        public long BondMinor;
        public long ReservedMassKg;
        public string PrimaryLabel = "Accept";
        public string PrimaryCommand = string.Empty;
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
        public string RefreshJobsCommand = "+market/jobs";
        public OptimalCargoMixPlan RemainingCargoMix = new OptimalCargoMixPlan();
        public List<StackedDestinationJob> StackedJobs { get; } = new List<StackedDestinationJob>();
    }

    public sealed class RankedFacilitySlotRow
    {
        public string Id = string.Empty;
        public int MaxSlots;
        public int AvailableSlots;
        public int UtilizationPct;
        public int? MarginPermille;
        public string CustomersText = string.Empty;
        public string Owner = string.Empty;
        public bool HasOpenSlot;
        public string ShowCommand = string.Empty;
        public List<string> Capabilities { get; } = new List<string>();
    }

    public sealed class FacilityWorkOrderRouterPlan
    {
        public int FacilityCount;
        public int TotalSlots;
        public int AvailableSlots;
        public int SaturationPct;
        public string BestFacilityId = string.Empty;
        public int? BestFacilityMarginPermille;
        public int ActiveWorkOrderCount;
        public int DraftWorkOrderCount;
        public int InterruptedWorkOrderCount;
        public int ReadyWorkOrderCount;
        public string PriorityActionLabel = string.Empty;
        public string PriorityActionCommand = string.Empty;
        public bool PriorityRequiresConfirm;
        public string RefreshFacilitiesCommand = "@facility/list";
        public string RefreshWorkOrdersCommand = "@wo/list";
        public List<RankedFacilitySlotRow> RankedFacilities { get; } = new List<RankedFacilitySlotRow>();
    }

    public sealed class RestoredHullDealRow
    {
        public string HullId = string.Empty;
        public string HullRef = string.Empty;
        public string HullName = string.Empty;
        public string House = string.Empty;
        public string Port = string.Empty;
        public string PriceText = string.Empty;
        public long PriceMinor;
        public string MatchedYardRecipeId = string.Empty;
        public int MatchedYardWorkUnits;
        public long? EstNewBuildMaterialMinor;
        public long? SavingsVsNewBuildMinor;
        public bool AffordableNow;
        public string DealVerdict = "unmatched";
        public string DealLabel = "Market Listing";
        public string PreviewCommand = string.Empty;
        public string BuyCommand = string.Empty;
    }

    public sealed class SalvageClaimActionRow
    {
        public string HullId = string.Empty;
        public string HullRef = string.Empty;
        public string HullName = string.Empty;
        public string Site = string.Empty;
        public bool IsFiled;
        public int ContestCount;
        public string UrgencyLabel = string.Empty;
        public string InspectCommand = string.Empty;
        public string ClaimCommand = string.Empty;
        public string BlackBoxCommand = string.Empty;
    }

    public sealed class SalvagePortfolioAdvisorPlan
    {
        public int ClaimCount;
        public int ContestedClaimCount;
        public int UnfiledClaimCount;
        public int UncontestedFiledCount;
        public int ForSaleCount;
        public int AffordableDealCount;
        public string BestDealHullRef = string.Empty;
        public string RefreshClaimsCommand = "+salvage";
        public string RefreshForSaleCommand = "+salvage/forsale";
        public List<SalvageClaimActionRow> Claims { get; } = new List<SalvageClaimActionRow>();
        public List<RestoredHullDealRow> ForSaleDeals { get; } = new List<RestoredHullDealRow>();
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
        public int TotalIcDays;
        public int EstPropellantTonnes;
        public int EstProvisionsCrewDays;
        public long OperatingCostMinor;
        public long GrossLoopProfitMinor;
        public int CoopSharePermille;
        public long CoopShareDeductionMinor;
        public long NetTakeHomeMinor;
        public long NetMinorPerIcDay;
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
        public long? BestCircuitDailyNetMinor;
        public long DailyNetCashflowMinor;
        public string Status = "solo";
        public string StatusLabel = "Solo Ops";
        public string AdvisoryNote = string.Empty;
        public string RefreshCrewCommand = "+sortie/contract";
        public string RefreshPassagesCommand = "+passage";
        public string BoardNextPassengerCommand = string.Empty;
        public string TopUpProvisionsCommand = string.Empty;
        public int MissingProvisionsDays;
    }

    public sealed class CoreUpgradeTierRow
    {
        public string CoreClass = string.Empty;
        public string Title = string.Empty;
        public string RoleSummary = string.Empty;
        public bool RequiresEndUser;
        public bool BlockedByEndUser;
        public bool HeldInHand;
        public long? QuotedPriceMinor;
        public string QuotedHoursText = string.Empty;
        public long? NetOutlayAfterBuyBackMinor;
        public bool AffordableNow;
        public long ShortfallMinor;
        public string PreviewBuyCommand = string.Empty;
        public string BuyConfirmCommand = string.Empty;
    }

    public sealed class CoreUpgradePlannerPlan
    {
        public string ShopLocation = string.Empty;
        public int CoresInHandCount;
        public string FirstCoreInHandRef = string.Empty;
        public string FirstCoreInHandClass = string.Empty;
        public EndUserStandingState EndUserState = EndUserStandingState.Unknown;
        public bool EndUserRegistered;
        public string EndUserLabel = "Check Registry";
        public string BuyBackQuoteCoreId = string.Empty;
        public long BuyBackQuoteMinor;
        public string BuyBackConfirmCommand = string.Empty;
        public string QuoteTradeInCommand = string.Empty;
        public string PreviewFitCommand = string.Empty;
        public int StandingOffersCount;
        public string RefreshCoreShopCommand = "+core";
        public string RefreshCoreOffersCommand = "+core/offers";
        public string CheckEndUserCommand = "+enduser/show";
        public string ApplyEndUserCommand = string.Empty;
        public bool ApplyEndUserRequiresConfirm;
        public List<CoreUpgradeTierRow> Tiers { get; } = new List<CoreUpgradeTierRow>();
    }

    public sealed class MiningRigOreCycleRow
    {
        public string OreGood = string.Empty;
        public string Label = string.Empty;
        public int VolumeLPerTonne;
        public int RigHopperTonnes;
        public string HopperConstraint = "mass";
        public string HopperConstraintLabel = "Mass 12t";
        public long LiveBidUnitMinor;
        public bool IsLiveQuote;
        public long RigTripRevenueMinor;
        public int CarrierCapacityTonnes;
        public int TripsToFillCarrier;
        public long CarrierFillRevenueMinor;
        public string MatchingDepositId = string.Empty;
        public string SurveyCommand = string.Empty;
        public string CycleCommand = string.Empty;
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
        public string RefreshDepositsCommand = "@deposit/list";
        public string RefreshClaimsCommand = "+claim/list";
        public List<MiningRigOreCycleRow> Ores { get; } = new List<MiningRigOreCycleRow>();
    }

    public sealed class FleetBayReadinessPlan
    {
        public string HullRef = string.Empty;
        public int TotalAssets;
        public int FrozenAssetCount;
        public int ActiveVaultCount;
        public int ActiveGrantCount;
        public bool BayInspected;
        public bool HullDamaged;
        public bool OrdnanceShort;
        public int PendingBayJobCount;
        public bool ShipMindSealed;
        public string ShipMindSummary = string.Empty;
        public string ActiveRecoveryLoanerId = string.Empty;
        public int ReadinessScorePct = 100;
        public string Verdict = "fleet_ready";
        public string VerdictLabel = "Fleet Ready";
        public string RefreshAssetsCommand = "@asset/list";
        public string InspectBayCommand = string.Empty;
        public string CheckMindCommand = "+ship/mind";
        public string UnsealMindPreviewCommand = string.Empty;
        public string UnsealMindConfirmCommand = string.Empty;
        public string ReturnLoanerCommand = string.Empty;
        public string RearmBayCommand = string.Empty;
        public List<string> Blockers { get; } = new List<string>();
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
        public string HullRef = string.Empty;
        public bool HasBale;
        public int BaleAlloysKg;
        public int BaleFittingsKg;
        public int BaleTotalKg;
        public long BaleLiquidationMinor;
        public int StowedAlloysTonnes;
        public int StowedPartsTonnes;
        public int MissingAlloysTonnes;
        public int MissingPartsTonnes;
        public bool HullDamaged;
        public bool InWorkshop;
        public bool AwayFromPort;
        public long TotalRepairCostMinor;
        public string Status = "ready";
        public string StatusLabel = "Spares Ready";
        public string AdvisoryNote = string.Empty;
        public string InspectBayCommand = string.Empty;
        public string TakeBerthCommand = string.Empty;
        public string ReturnBaleCommand = string.Empty;
        public string QuoteAlloysCommand = string.Empty;
        public string QuotePartsCommand = string.Empty;
        public string CraftAlloysCommand = "+works/quote structural_alloys 1";
        public string CraftPartsCommand = "+works/quote fittings 1";
    }

    public sealed class MindLicenseEconomicsPlan
    {
        public int HoldingsCount;
        public int MarketListingsCount;
        public int WaitingEscrowCount;
        public int PrivateOfferCount;
        public string RenewalLicenseId = string.Empty;
        public int? RenewalHoursLeft;
        public long RenewalCostMinor;
        public bool RenewalAffordable;
        public bool ShipMindSealed;
        public string Status = "empty";
        public string StatusLabel = "No Licenses Loaded";
        public string AdvisoryNote = string.Empty;
        public string PriorityActionLabel = string.Empty;
        public string PriorityActionCommand = string.Empty;
        public bool PriorityRequiresConfirm;
        public string BrowseMarketCommand = "+minds";
        public string RefreshHoldingsCommand = "+minds/holdings";
    }

    public sealed class ActiveContractPortfolioPlan
    {
        public int TotalActiveCount;
        public int HaulCount;
        public int EscortCount;
        public int SurveyCount;
        public int RetrievalCount;
        public int UrgentCount;
        public bool CorridorInterdicted;
        public string CorridorId = string.Empty;
        public bool UnescortedHaulRisk;
        public string Status = "clear";
        public string StatusLabel = "No Active Contracts";
        public string AdvisoryNote = string.Empty;
        public string PriorityContractLabel = string.Empty;
        public string PriorityContractCommand = string.Empty;
        public string RefreshHaulsCommand = "+haul";
        public string RefreshEscortsCommand = "+escort";
        public string FindEscortsCommand = "+market/jobs escort";
        public string InspectCorridorRulesCommand = string.Empty;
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
        public string HullRef = string.Empty;
        public string CurrentVariant = "unknown";
        public bool AllDrydockChecksGreen;
        public int PassedCheckCount;
        public int TotalCheckCount;
        public long BestMiningHoldRevenueMinor;
        public long BestFreightLoopNetMinor;
        public string RecommendedVariant = "keep";
        public string RecommendationLabel = "Keep Current Hull";
        public string AdvisoryNote = string.Empty;
        public bool CanRefitProspector;
        public bool CanRefitStandard;
        public string RefitProspectorCommand = string.Empty;
        public string RefitStandardCommand = string.Empty;
        public string InspectBayCommand = string.Empty;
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
        public bool PreflightReady = true;
        public string Status = "idle";
        public string StatusLabel = "No Active Journey";
        public string AdvisoryNote = string.Empty;
        public string RefreshJourneysCommand = "@journey";
        public string ShowTopJourneyCommand = string.Empty;
        public string CommitDepartCommand = string.Empty;
    }

    public sealed class ParsedOreDepositRow
    {
        public string Id = string.Empty;
        public string Commodity = string.Empty;
        public string PlaceId = string.Empty;
        public string GradeBand = string.Empty;
        public string ReserveBand = string.Empty;
        public string ShowCommand = string.Empty;
        public string SurveyCommand = string.Empty;
        public string CycleCommand = string.Empty;
        public string StopCommand = string.Empty;
    }

    public sealed class ParsedIndustryClaimRow
    {
        public string Id = string.Empty;
        public string Subject = string.Empty;
        public string Issuer = string.Empty;
        public string Holder = string.Empty;
        public int Priority;
        public string ContestState = string.Empty;
        public bool IsPledged;
        public string ShowCommand = string.Empty;
    }

    public sealed class ParsedExtractionDesk
    {
        public bool HasData;
        public string DepositsNextAfter = string.Empty;
        public string LicenseStatus = string.Empty;
        public string LatestNotice = string.Empty;
        public List<ParsedOreDepositRow> Deposits { get; } = new List<ParsedOreDepositRow>();
        public List<ParsedIndustryClaimRow> Claims { get; } = new List<ParsedIndustryClaimRow>();
    }

    public sealed class ParsedIndustryFacilityRow
    {
        public string Id = string.Empty;
        public int MaxSlots;
        public int AvailableSlots;
        public string Owner = string.Empty;
        public string CustomersText = string.Empty;
        public int? MarginPermille;
        public string ShowCommand = string.Empty;
        public string ReclaimCommand = string.Empty;
        public List<string> Capabilities { get; } = new List<string>();
    }

    public sealed class ParsedWorkOrderRow
    {
        public string Id = string.Empty;
        public string State = string.Empty;
        public string FacilityId = string.Empty;
        public int? Quantity;
        public string QuoteSummary = string.Empty;
        public bool IsDraft;
        public bool IsInterrupted;
        public bool IsReadyOrCompleted;
        public bool IsTerminal;
        public string ShowCommand = string.Empty;
        public string QuoteCommand = string.Empty;
        public string SubmitCommand = string.Empty;
        public string DeliverCommand = string.Empty;
        public string CancelCommand = string.Empty;
    }

    public sealed class ParsedFacilityWorkOrderDesk
    {
        public bool HasData;
        public string FacilitiesNextAfter = string.Empty;
        public string WorkOrdersNextAfter = string.Empty;
        public string LatestNotice = string.Empty;
        public List<ParsedIndustryFacilityRow> Facilities { get; } = new List<ParsedIndustryFacilityRow>();
        public List<ParsedWorkOrderRow> WorkOrders { get; } = new List<ParsedWorkOrderRow>();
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
        public List<string> StatusNotices { get; } = new List<string>();
    }

    public sealed class ParsedSalvageClaimRow
    {
        public string HullId = string.Empty;
        public string HullRef = string.Empty;
        public string HullName = string.Empty;
        public string Site = string.Empty;
        public string Carrier = string.Empty;
        public bool IsFiled;
        public string ContractId = string.Empty;
        public string WindowText = string.Empty;
        public int ContestCount;
        public string RolesText = string.Empty;
        public bool IsCustodian;
        public bool AnswersForTitle;
        public bool IsLandholder;
        public bool HoldsEvidence;
    }

    public sealed class ParsedRestoredHullListing
    {
        public string HullId = string.Empty;
        public string HullRef = string.Empty;
        public string HullName = string.Empty;
        public string House = string.Empty;
        public string Port = string.Empty;
        public string PriceText = string.Empty;
        public string PreviewCommand = string.Empty;
        public string BuyCommand = string.Empty;
    }

    public sealed class ParsedSalvageDesk
    {
        public bool HasData;
        public bool NoClaims;
        public bool NoForSale;
        public string BlackBoxHullName = string.Empty;
        public string BlackBoxLines = string.Empty;
        public string BuyPreviewSummary = string.Empty;
        public string LatestNotice = string.Empty;
        public List<ParsedSalvageClaimRow> Claims { get; } = new List<ParsedSalvageClaimRow>();
        public List<ParsedRestoredHullListing> ForSaleHulls { get; } = new List<ParsedRestoredHullListing>();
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
        public long? LocalAskMinor;
        public int LocalAskQty;
        public long? EstLocalFillCostMinor;
        public string CheapestSystemPortId = string.Empty;
        public string CheapestSystemPortName = string.Empty;
        public long? CheapestSystemAskMinor;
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
        public int ClaimsCap = 2;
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
        public long EstNetProfitMinor;
        public long EstNetPerIcDayMinor;
        public int TotalIcDays;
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

    public sealed class RefitCashflowStep
    {
        public string OrderToken = string.Empty;
        public string Description = string.Empty;
        public string Kind = string.Empty;
        public string Tier = string.Empty;
        public string TierLabel = string.Empty;
        public long JobCostMinor;
        public int Minutes;
        public long CumulativeCostMinor;
        public long CashAfterMinor;
        public bool FundedByCash;
        public bool BlockedByPart;
        public string MissingPartNotice = string.Empty;
        public string SingleOrderCommand = string.Empty;
    }

    public sealed class RefitCashflowSequencePlan
    {
        public string HullRef = "ship";
        public List<RefitCashflowStep> Steps { get; } = new List<RefitCashflowStep>();
        public int TotalJobCount;
        public int AffordableJobCount;
        public int BlockedByPartCount;
        public int UnaffordableJobCount;
        public long TotalSequenceCostMinor;
        public long AffordableBatchCostMinor;
        public long CashMinor;
        public long RemainingCashAfterAffordableMinor;
        public long TotalShortfallMinor;
        public string FirstLiquidityBreakJob = string.Empty;
        public string Status = "no_quotes";
        public string StatusLabel = "No Quoted Repairs";
        public string AdvisoryNote = string.Empty;
        public string InspectBayCommand = "+bay ship";
        public string MaxAffordableOrderCommand = string.Empty;
    }

    // Wave PK: Bay Workshop Tariff Multiplier Auditor & Order-Book Depth VWAP Slippage Calculator DTOs

    public sealed class WorkshopTariffAuditPlan
    {
        public string HullRef = "ship";
        public int StructuralPointsMissing;
        public int DestroyedSectionsCount;
        public int DamagedComponentsCount;
        public int DestroyedComponentsCount;
        public int MissingAmmoRounds;
        public long BaselineTariffMinor;
        public long MinBandMinor;
        public long MaxBandMinor;
        public int EstBaselineIcMinutes;
        public long? ActualQuotedLaborMinor;
        public int? ImpliedMultiplierPermille;
        public string ImpliedMultiplierLabel = "1.00x est";
        public string Verdict = "undamaged";
        public string VerdictLabel = "No Repair Needed";
        public string AdvisoryNote = string.Empty;
        public string InspectBayCommand = "+bay ship";
        public string AltWorkshopPlanCommand = string.Empty;
    }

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
}
