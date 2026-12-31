using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.Surface;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public readonly struct QuestTradeNeed
    {
        public readonly string QuestTitle;
        public readonly string CheckpointTitle;
        public readonly string CommoditySlug;
        public readonly int TargetQuantity;
        public readonly bool WantsBuy;
        public readonly bool WantsSell;
        public readonly string RoomEntry;
        public readonly string RoomName;
        /// <summary>The step that asks for it, or null for a need that no step names.</summary>
        internal readonly MushQuestCheckpoint Step;

        public QuestTradeNeed(
            string questTitle,
            string checkpointTitle,
            string commoditySlug,
            int targetQuantity,
            bool wantsBuy,
            bool wantsSell,
            string roomEntry = null,
            string roomName = null,
            MushQuestCheckpoint step = null)
        {
            Step = step;
            QuestTitle = questTitle ?? string.Empty;
            CheckpointTitle = checkpointTitle ?? string.Empty;
            CommoditySlug = commoditySlug ?? string.Empty;
            TargetQuantity = Mathf.Max(1, targetQuantity);
            WantsBuy = wantsBuy;
            WantsSell = wantsSell;
            RoomEntry = roomEntry ?? string.Empty;
            RoomName = roomName ?? string.Empty;
        }

        /// <summary>
        /// Whether the server has yet to record the purchase of this good, for which there is a step of its own among the open
        /// ones. Until then the goods aboard never look like a step that is done.
        /// </summary>
        public bool IsPurchaseOpenIn(List<QuestTradeNeed> open)
        {
            string good = CommoditySlug;
            return open.Exists(need => need.WantsBuy && !need.WantsSell && need.CommoditySlug == good);
        }

        /// <summary>How much is left to buy, for purchases add up. Of a need that only sells, all of it.</summary>
        public int StillNeeded(TacSimTradeAndShipState trade) =>
            !WantsBuy ? TargetQuantity : Step?.Progress?.Left ?? Mathf.Max(0, TargetQuantity - trade.GetHoldCommodityQuantity(CommoditySlug));

        /// <summary>
        /// How much of this good is aboard and counts for the step. Of a run whose purchase is open the server says how much it
        /// counts: goods that were bought before the quest was accepted are aboard, and it is no use to sell them.
        /// </summary>
        public int Aboard(TacSimTradeAndShipState trade)
        {
            int held = trade?.GetHoldCommodityQuantity(CommoditySlug) ?? 0;
            return TacSimQuestProgress.IsBuying(Step) ? Mathf.Min(held, Step.Progress.Need - Step.Progress.Left) : held;
        }

        /// <summary>Whether this run has nothing to sell yet: its goods are to be bought first, at the port where it begins.</summary>
        public bool IsBoughtFirst(TacSimTradeAndShipState trade) => TacSimQuestProgress.IsBuying(Step) && Aboard(trade) == 0;

        /// <summary>Whether this is a purchase or a sale that the server counts at one port only, and the board here is of another.</summary>
        public bool CountsElsewhere(TacSimTradeAndShipState trade)
        {
            string kind = Step?.Objective?.Kind, here = trade?.ActiveVenue ?? string.Empty;
            return (kind == "market_purchase" || kind == "market_sale") && Step.Objective.Market.Length > 0 && here.Length > 0 && here != Step.Objective.Market;
        }

        /// <summary>Whether goods are still to be bought, and at another port than this one.</summary>
        public bool IsBoughtElsewhere(TacSimTradeAndShipState trade)
        {
            if (WantsBuy && CountsElsewhere(trade)) return true;
            if (!TacSimQuestProgress.IsBuying(Step) || Step.Progress.Left == 0 || string.IsNullOrEmpty(Step.Objective.Origin)) return false;
            string here = trade?.PlanningPort ?? string.Empty;
            return here.Length > 0 && here != Step.Objective.Origin;
        }

        /// <summary>
        /// Whether the desk of a room is where this is traded, as far as the room of its step says. Goods for another port are bought
        /// at any desk of the port where the run begins, and sold at none. Aboard there is no such desk, and a step without a room of
        /// its own does not say.
        /// </summary>
        public bool IsTradedIn(string roomEntry, TacSimTradeAndShipState trade)
        {
            if (CountsElsewhere(trade)) return false;
            string here = TacSimQuestJournal.InferStationPortFromRoomEntry(roomEntry);
            if (here == null || RoomEntry.Length == 0) return true;
            if (roomEntry == RoomEntry && !IsBoughtFirst(trade)) return true;
            string origin = Step?.Objective?.Origin;
            return WantsBuy && (string.IsNullOrEmpty(origin) ? here != TacSimQuestJournal.InferStationPortFromRoomEntry(RoomEntry) : here == origin);
        }

        /// <summary>
        /// What is in the way of buying the rest, and what the player can sell here to clear it:
        /// `No room: 25 t more to buy, 0 t free. Sell 51 t of metal ore here first (70.00cr/t).` Nothing when it can be bought. Plain text.
        /// </summary>
        public string InTheWay(TacSimTradeAndShipState trade)
        {
            // What the server counts at another port is not to be bought here.
            if (CountsElsewhere(trade)) return string.Empty;
            var need = this;
            var asks = trade.Listings.Where(row => need.MatchesListing(row, trade) && !row.IsWantedBid && row.Quantity > 0 && row.UnitPriceMinor > 0L).ToList();
            // A run that is sold as well as bought is bought where the goods are for sale. Elsewhere its rest is on the way or sold.
            if (!WantsBuy || (WantsSell && asks.Count == 0)) return string.Empty;
            int left = StillNeeded(trade);
            if (left == 0) return string.Empty;
            string unit = trade.FindGoodByNameOrCode(CommoditySlug)?.LedgerUnit;
            int? room = trade.RoomFor(CommoditySlug);
            long price = asks.Count > 0
                ? asks.Min(row => row.UnitPriceMinor)
                : trade.GetBulletinQuotesForGood(CommoditySlug)?.Find(quote => quote.IsCurrentPort)?.BestAskMinor ?? 0L;
            string shortBy = trade.ShortText(price * left);
            string line = room < left ? $"No room: {TacSimFeedWords.Amount(left, unit)} more to buy, {TacSimFeedWords.Amount(room.Value, unit)} free.{(shortBy.Length > 0 ? $" {shortBy}." : string.Empty)}"
                : shortBy.Length > 0 ? $"{shortBy}: {TacSimFeedWords.Amount(left, unit)} more to buy."
                : string.Empty;
            if (line.Length == 0) return line;
            string want = CommoditySlug;
            var sale = trade.CargoLots
                .Where(lot => lot.BidHere != null && lot.SellableQuantity > 0 && NormalizeGoodSlug(lot.GoodId) != want)
                .OrderByDescending(lot => lot.TotalMassKg).FirstOrDefault();
            if (sale == null) return line;
            string its = TacSimFeedWords.UnitWord(sale.Unit);
            // `metal ore, run-of-mine` is metal ore.
            return $"{line} Sell {TacSimFeedWords.Amount(Mathf.Min(sale.SellableQuantity, sale.BidHere.Quantity), sale.Unit)} of {sale.Label.Split(',')[0]} here first ({TacSimFeedWords.Rate(sale.BidHere.UnitPriceText, its)}).";
        }

        public string FormatVenueHint()
        {
            if (!string.IsNullOrWhiteSpace(RoomName)) return RoomName.Trim();
            string e = (RoomEntry ?? string.Empty).Trim().ToLowerInvariant();
            switch (e)
            {
                case "room.c08_chandlery":
                case "room.c06_chandlery":
                    return "Co-op Chandlery";
                case "room.c07_exchange":
                    return "Exchange Hall";
                case "room.c05_registry":
                    return "Registry & Co-op Desk";
                case "room.p07_receiving":
                    return "Receiving Counter";
                case "room.p08_exchange":
                    return "Materials Exchange";
                case "room.p09_commissary":
                    return "Yard Commissary";
                case "room.p11_service":
                    return "Service Counter";
            }
            if (string.Equals(CommoditySlug, "provisions", StringComparison.OrdinalIgnoreCase))
                return "Co-op Chandlery";
            if (string.Equals(CommoditySlug, "propellant", StringComparison.OrdinalIgnoreCase))
                return "Exchange Hall";
            return string.Empty;
        }

        public string ResolveVenueRoomEntry()
        {
            if (!string.IsNullOrWhiteSpace(RoomEntry)) return RoomEntry.Trim();
            if (string.Equals(CommoditySlug, "provisions", StringComparison.OrdinalIgnoreCase))
                return "room.c08_chandlery";
            if (string.Equals(CommoditySlug, "propellant", StringComparison.OrdinalIgnoreCase))
                return "room.c07_exchange";
            return string.Empty;
        }

        public bool MatchesListing(MarketListingRow row, TacSimTradeAndShipState trade)
        {
            if (row == null || string.IsNullOrEmpty(CommoditySlug) || CountsElsewhere(trade)) return false;
            bool sideMatch = row.IsWantedBid ? WantsSell && !IsBoughtFirst(trade) : WantsBuy && !IsBoughtElsewhere(trade);
            if (!sideMatch) return false;

            string code = NormalizeGoodSlug(row.GoodCode);
            if (!string.IsNullOrEmpty(code) && string.Equals(code, CommoditySlug, StringComparison.OrdinalIgnoreCase))
                return true;

            string item = NormalizeGoodSlug(row.ItemName);
            return !string.IsNullOrEmpty(item) && string.Equals(item, CommoditySlug, StringComparison.OrdinalIgnoreCase);
        }

        public static string NormalizeGoodSlug(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim().ToLowerInvariant();
            int colon = s.LastIndexOf(':');
            if (colon >= 0 && colon < s.Length - 1)
                s = s.Substring(colon + 1);
            s = s.Replace('-', '_').Replace(' ', '_');
            while (s.Contains("__", StringComparison.Ordinal))
                s = s.Replace("__", "_");
            return s;
        }
    }

    public readonly struct QuestSurfaceMiningStatus
    {
        public readonly string QuestTitle;
        public readonly string TargetOreSlug;
        public readonly string RecommendedFamily;
        public readonly bool HasScanStep;
        public readonly bool ScanDone;
        public readonly bool HasSoundStep;
        public readonly bool SoundDone;
        public readonly bool HasMineStep;
        public readonly bool MineDone;
        /// <summary>The ore is mined and a rig is known to be out. Not where the quest can be finished, or its last
        /// steps verified beside the person who takes it in. A step verified elsewhere does not lift this.</summary>
        public readonly bool RecoverRig;
        public readonly string NextStepText;
        /// <summary>The landing site of the quest.</summary>
        public readonly string Site;

        public QuestSurfaceMiningStatus(
            string questTitle,
            string targetOreSlug,
            string recommendedFamily,
            bool hasScanStep,
            bool scanDone,
            bool hasSoundStep,
            bool soundDone,
            bool hasMineStep,
            bool mineDone,
            string nextStepText,
            bool? recoverRig = null,
            string site = null)
        {
            Site = site ?? string.Empty;
            QuestTitle = questTitle ?? string.Empty;
            TargetOreSlug = targetOreSlug ?? string.Empty;
            RecommendedFamily = recommendedFamily ?? "carbon";
            HasScanStep = hasScanStep;
            ScanDone = scanDone;
            HasSoundStep = hasSoundStep;
            SoundDone = soundDone;
            HasMineStep = hasMineStep;
            MineDone = mineDone;
            RecoverRig = recoverRig ?? mineDone;
            NextStepText = nextStepText ?? string.Empty;
        }

        public string FormatPrepHintLine()
        {
            if (!ScanDone)
                return "Prep: +license  |  +tv/lease  |  +chart/ground";
            if (!MineDone)
                return $"Prep: +chart/ground  |  Recover: {TacSimRecoverRig.Command}";
            if (!RecoverRig)
                return NextStepText;
            return $"Recover: {TacSimRecoverRig.Command} (unload {TargetOreSlug} into hold)";
        }
    }

    public readonly struct QuestRefitHoldReadiness
    {
        public readonly bool CargoEmpty;
        public readonly int CargoTonnes;
        public readonly int ProvisionsDays;
        public readonly int PropellantTonnes;
        public readonly bool Ready;

        public QuestRefitHoldReadiness(bool cargoEmpty, int cargoTonnes, int provisionsDays, int propellantTonnes)
        {
            CargoEmpty = cargoEmpty;
            CargoTonnes = Mathf.Max(0, cargoTonnes);
            ProvisionsDays = Mathf.Max(0, provisionsDays);
            PropellantTonnes = Mathf.Max(0, propellantTonnes);
            Ready = cargoEmpty;
        }

        /// <summary>The one reading of the hold for a refit. The tank and the stores stay aboard.</summary>
        public static QuestRefitHoldReadiness Of(TacSimTradeAndShipState trade)
        {
            bool hasCargoLots = false;
            foreach (var lot in trade.CargoLots)
                hasCargoLots |= lot != null && lot.Quantity > 0;
            return new QuestRefitHoldReadiness(
                trade.HoldMassKg <= 0L && trade.HoldMassTonnes <= 0 && !hasCargoLots,
                trade.HoldMassTonnes,
                trade.StoresCrewDays,
                trade.TankTonnes);
        }
    }

    public readonly struct QuestSailingPreflightReadiness
    {
        public readonly int PropellantTonnes;
        public readonly bool PropellantOk;
        public readonly int ProvisionsDays;
        public readonly bool ProvisionsOk;
        public readonly bool CargoRequired;
        public readonly bool CargoNeedsBuy;
        public readonly string CargoLabel;
        public readonly int CargoQty;
        public readonly int CargoTarget;
        public readonly bool CargoOk;
        /// <summary>What the server says of the voyage. Plain text.</summary>
        public readonly TacSimPassage Passage;
        /// <summary>`[CARGO MISSING]`, or the tag of the passage.</summary>
        public readonly string Tag;
        /// <summary>Nothing is known to be missing. Whether she can leave is the passage's to say.</summary>
        public readonly bool Stocked;

        public QuestSailingPreflightReadiness(
            TacSimPassage passage,
            int propellantTonnes,
            int provisionsDays,
            bool cargoRequired,
            string cargoLabel,
            int cargoQty,
            int cargoTarget,
            bool cargoNeedsBuy = false)
        {
            Passage = passage;
            PropellantTonnes = passage.TankT ?? Mathf.Max(0, propellantTonnes);
            PropellantOk = passage.TankShortT.HasValue ? passage.TankShortT == 0 : PropellantTonnes > 0;
            ProvisionsDays = passage.StoresDays ?? Mathf.Max(0, provisionsDays);
            ProvisionsOk = passage.StoresShortDays.HasValue ? passage.StoresShortDays == 0 : ProvisionsDays > 0;
            CargoRequired = cargoRequired;
            CargoNeedsBuy = cargoRequired && cargoNeedsBuy;
            CargoLabel = cargoLabel ?? string.Empty;
            CargoQty = Mathf.Max(0, cargoQty);
            CargoTarget = Mathf.Max(0, cargoTarget);
            CargoOk = !cargoRequired || CargoQty >= Mathf.Max(1, CargoTarget);
            Tag = CargoOk ? passage.Tag : TacSimQuestJournal.CargoMissing;
            Stocked = PropellantOk && ProvisionsOk && CargoOk;
        }

        public string FormatInlineSummary()
        {
            string supplies = Passage.Supplies.Length > 0 ? Passage.Supplies : $"Fuel {PropellantTonnes} t · Provisions {ProvisionsDays} d";
            string cargo = $"{(CargoOk ? string.Empty : "✗ ")}{CargoLabel} {CargoQty}/{CargoTarget}";
            string load = !CargoRequired ? supplies : CargoOk ? $"{supplies} · {cargo}" : MissingWords(cargo, Passage);
            string time = Passage.Time.Length > 0 ? $" · {Passage.Time}" : string.Empty;
            return $"{Tag} {load}{time}{(Passage.Why.Length > 0 ? $" {Passage.Why}" : string.Empty)}";
        }

        /// <summary>What stands behind `[CARGO MISSING]`: the cargo, and of the fuel and the stores only what is missing too.</summary>
        internal static string MissingWords(string cargo, TacSimPassage passage) =>
            passage.Missing.Length > 0 ? $"{cargo} · {passage.Missing}" : cargo;
    }

    public readonly struct QuestDestinationHint
    {
        public readonly string QuestTitle;
        public readonly string PortId;
        public readonly string PortLabel;

        public QuestDestinationHint(string questTitle, string portId, string portLabel)
        {
            QuestTitle = questTitle ?? string.Empty;
            PortId = portId ?? string.Empty;
            PortLabel = portLabel ?? string.Empty;
        }
    }

    public enum GuidedTourStepStatus
    {
        Completed = 0,
        Active = 1,
        Available = 2,
        Upcoming = 3
    }

    public readonly struct GuidedTourRoadmapStep
    {
        public readonly int Step;
        public readonly string Key;
        public readonly string ShortLabel;
        public readonly string GiverLabel;
        public readonly string GiverRoomEntry;
        public readonly string GiverRoomName;
        public readonly string LocationLabel;
        public readonly GuidedTourStepStatus Status;
        public readonly bool ReadyToTurnIn;

        public GuidedTourRoadmapStep(
            int step,
            string key,
            string shortLabel,
            string giverLabel,
            string giverRoomEntry,
            string giverRoomName,
            string locationLabel,
            GuidedTourStepStatus status,
            bool readyToTurnIn)
        {
            Step = step;
            Key = key ?? string.Empty;
            ShortLabel = shortLabel ?? string.Empty;
            GiverLabel = giverLabel ?? string.Empty;
            GiverRoomEntry = giverRoomEntry ?? string.Empty;
            GiverRoomName = giverRoomName ?? string.Empty;
            LocationLabel = locationLabel ?? string.Empty;
            Status = status;
            ReadyToTurnIn = readyToTurnIn;
        }
    }

    /// <summary>
    /// WoW-style Quest System for Unity:
    /// 1. Interactive NPC Quest Dialog Modal (narrative, itemized requirements/objectives, rewards,
    ///    and 1-click Accept / Verify / Complete / Abandon / Wayfinder buttons).
    /// 2. Full `[J]` Quest Journal with Active / Available Here / Completed tabs powered by the live
    ///    `"tacsim.quests"` panel feed.
    /// 3. Collapsible right-edge HUD Quest Tracker Card auto-tracking active server quests (or manual pins).
    /// Powered 100% by live verified `mushd` verbs (`+quest`, `+quest/accept`, `+quest/check`,
    /// `+quest/finish`, `+quest/abandon`).
    /// </summary>
    public sealed partial class TacSimQuestJournal : MonoBehaviour
    {
        public event Action<string> OnCommandRequested;
        /// <summary>The journal wants its feed again.</summary>
        public event Action OnRefreshRequested;
        public event Action<string> OnPrefillCommandRequested;
        public event Action<string> OnWayfinderRoomRequested;
        public event Action OnQuestsPanelUpdated;
        /// <summary>
        /// Fires on genuine server state transitions after initial hydration:
        /// kind is "accepted", "checkpoint", "ready" (ready to turn in), "completed",
        /// or "abandoned", paired with the quest or checkpoint title.
        /// </summary>
        public event Action<string, string> OnQuestMilestoneReached;

        private const string QuestsTitle = "QUESTS & FAVORS";
        internal const string CargoMissing = "[CARGO MISSING]";

        private Font _font;
        private int _selectedQuestIndex;
        /// <summary>The second press of ABANDON and DECLINE, in the journal and in the talk window.</summary>
        private readonly TacSimSecondPress _twice = new TacSimSecondPress();
        private bool _hasHydratedPanel;
        private TacSimTradeAndShipState _boundTradeState;
        private SpaceFlightController _boundSpaceStage;

        public void BindSpaceStage(SpaceFlightController space)
        {
            _boundSpaceStage = space;
            if (LatestPanel != null)
            {
                SyncStructuredTrackerCard();
                RefreshJournalBody();
                if (IsQuestDialogOpen)
                    RefreshQuestDialogUi();
            }
        }

        private readonly TacSimRigBoard _ownRigs = new TacSimRigBoard();
        private TacSimRigBoard Rigs => _boundTradeState?.Rigs ?? _ownRigs;
        private SurfaceMiningController _surface;

        public void BindSurface(SurfaceMiningController surface)
        {
            if (_surface != null) _surface.OnSurfaceTelemetryChanged -= TellPadAct;
            _surface = surface;
            if (_surface != null) _surface.OnSurfaceTelemetryChanged += TellPadAct;
        }

        /// <summary>Reads a rig from a `tv.status` frame. The server sends one each time that a rig changes.</summary>
        public void ObserveRigStatus(JsonNode frame)
        {
            if (frame == null || !frame.IsObject || !frame["rig"]["slot"].IsNumber) return;
            Rigs.ReadStatus(frame["rig"]);
            ShowRigs();
        }

        /// <summary>Reads from a `site.map` frame, which the server sent at <paramref name="sentMs"/>, what each rig does.</summary>
        public void ObserveSiteRigs(JsonNode frame, long sentMs)
        {
            if (!frame["site"].IsObject) return;
            Rigs.ReadMap(frame["site"], sentMs);
            ShowRigs();
        }

        /// <summary>The rigs of a room frame, or null when the room does not say, and the ship of that room.</summary>
        public void ObserveRoomRigs(IReadOnlyList<(int Slot, string State)> rigs, string hull = "")
        {
            Rigs.ReadRoom(rigs, hull);
            ShowRigs();
        }

        private void ShowRigs()
        {
            TacSimRecoverRig.Slot = Rigs.ToRecover?.Slot;
            MarkRigOut(LatestPanel);
            SyncStructuredTrackerCard();
            TellPadAct();
        }

        /// <summary>This button brings the rig home when the quest wants that, and waits while the rig is at work.</summary>
        private void WatchRecover(Button button, Func<MushActiveQuest> quest)
        {
            var rigs = GetComponent<TacSimRigProgress>();
            if (rigs != null) rigs.Watch(button, () => quest() is { } one && QuestNeedsRigRecovery(one) ? TacSimRecoverRig.Command : string.Empty);
        }

        /// <summary>The act on the pad that every window has drawn.</summary>
        private string _padActTold = string.Empty;

        /// <summary>Has every window drawn again when the act on the pad is another one: a rig, a map or a landing can change it.</summary>
        private void TellPadAct()
        {
            string now = TryGetPadAct(out var act) ? $"{act.Step} {act.Command}" : string.Empty;
            if (now == _padActTold) return;
            _padActTold = now;
            SyncStructuredTrackerCard();
            OnQuestsPanelUpdated?.Invoke();
        }

        private void MarkRigOut(MushQuestsPanel panel)
        {
            if (panel == null) return;
            foreach (var q in panel.Active)
                if (q != null) q.RigOut = Rigs.ToRecover != null;
        }

        /// <summary>
        /// What the mining quest asks for on a landing pad (<see cref="TacSimPadRule"/>). True on a pad with such a quest, and
        /// the act has no command while a rig is at work, and no words either while nobody has said which rigs there are.
        /// </summary>
        public bool TryGetPadAct(MushActiveQuest quest, out TacSimPadAct act)
        {
            act = default;
            if (_boundTradeState == null || !_boundTradeState.IsOnPad || !TryGetSurfaceMiningStatusForQuest(quest, out var mining) || !mining.HasMineStep) return false;
            act = !Rigs.IsKnown
                ? new TacSimPadAct(TacSimPadStep.Wait, string.Empty, string.Empty)
                : TacSimPadRule.Next(mining, Rigs, _surface != null ? _surface.QuestReadings() : null,
                    TacSimPassages.Command(_boundTradeState, "+ship/plan", HomeOf(quest)));
            return true;
        }

        /// <summary>The same of the tracked quest, or else of the first one that is about a site.</summary>
        public bool TryGetPadAct(out TacSimPadAct act)
        {
            act = default;
            if (LatestPanel == null) return false;
            if (TryGetPadAct(GetTrackedActiveQuest(), out act)) return true;
            foreach (var quest in LatestPanel.Active)
                if (TryGetPadAct(quest, out act)) return true;
            return false;
        }

        /// <summary>What comes next, for a window with a line for it.</summary>
        public string PrepLine(QuestSurfaceMiningStatus mining) => TryGetPadAct(out var act) ? act.Words : mining.FormatPrepHintLine();

        private static string HomeOf(MushActiveQuest quest) =>
            InferStationPortFromRoomEntry(quest.Checkpoints.Select(cp => cp.RoomEntry).LastOrDefault(room => !string.IsNullOrEmpty(room))) ?? "ceres";

        /// <summary>
        /// The landing site of a mining quest: the first one that its steps name, done or not. A quest that was accepted before
        /// the steps named one goes to the Commons.
        /// </summary>
        private static string MiningSiteOf(MushActiveQuest quest)
        {
            const string plan = "+ship/plan ";
            foreach (var cp in quest.Checkpoints)
            {
                string text = (cp.Instructions ?? string.Empty).ToLowerInvariant();
                for (int at = text.IndexOf(plan, StringComparison.Ordinal); at >= 0; at = text.IndexOf(plan, at + 1, StringComparison.Ordinal))
                {
                    string word = new string(text.Substring(at + plan.Length).TakeWhile(char.IsLetter).ToArray());
                    if (TacSimReference.SiteIds.Contains(word)) return word;
                }
            }
            return "commons";
        }

        /// <summary>The first step that is not met.</summary>
        private static MushQuestCheckpoint NextStepOf(MushActiveQuest quest) => quest.Checkpoints.Find(cp => !cp.Checked && !cp.LiveReady);

        /// <summary>Whether a quest waits for this kind of step, whichever comes first, or whether the tracked one does.</summary>
        public bool Wants(string objective, bool tracked = false) =>
            LatestPanel != null && LatestPanel.Active.Exists(quest => (!tracked || quest == GetTrackedActiveQuest()) && quest.Checkpoints.Exists(cp => !cp.Checked && !cp.LiveReady && cp.Objective?.Kind == objective));

        /// <summary>Opens the window with the two buttons for the license and the lease. Each of them asks for a second press.</summary>
        public const string OpenFitOut = "ui:open_fitout";
        private const string OpenTrade = "ui:open_exchange", OpenCoop = "ui:open_coop_enrol";

        /// <summary>
        /// The next step is done in a window of the desk where the player stands: what the button that opens it says, and its
        /// command. A license can be bought anywhere.
        /// </summary>
        private bool DeskHere(MushActiveQuest quest, out string label, out string command)
        {
            var step = NextStepOf(quest);
            string kind = step?.Objective?.Kind;
            (label, command) = kind == TacSimQuestProgress.WorksStep ? ("Open works", TacSimQuestProgress.OpenWorks)
                : kind == CoopStep ? ("Enroll a ship", OpenCoop)
                : (kind == LicenseStep ? "Buy license" : "Lease rig", OpenFitOut);
            if (kind == LicenseStep) return true;
            if (kind == RigStep || kind == CoopStep || kind == TacSimQuestProgress.WorksStep) return IsRoomOf(step, _shownRoomEntry);
            (label, command) = ("Sell here", OpenTrade);
            return TryGetSaleHere(quest, out var sale) && sale.Progress != null && IsRoomOf(sale, _shownRoomEntry);
        }

        /// <summary>Whether a step is a run whose goods are to be bought first. The server names the rooms where they are sold after that.</summary>
        private bool IsBoughtFirst(MushQuestCheckpoint step) =>
            TryExtractTradeNeedFromCheckpoint(string.Empty, step, out var need) && need.IsBoughtFirst(_boundTradeState);

        /// <summary>Whether a step can be done in this room now.</summary>
        private bool IsRoomOf(MushQuestCheckpoint step, string roomEntry) =>
            !string.IsNullOrEmpty(roomEntry) && !IsBoughtFirst(step) && (roomEntry == step.RoomEntry || step.AlsoRooms.Contains(roomEntry) || (roomEntry == _shownRoomEntry && IsAlsoHere(step)));

        /// <summary>Whether the player stands in one of the other rooms of a step. The server names them by their id.</summary>
        private bool IsAlsoHere(MushQuestCheckpoint step) =>
            _shownRoomEntry.Length > 0 && !IsBoughtFirst(step) && (step.AlsoRooms.Contains(_shownRoomId) || step.AlsoRooms.Contains(_shownRoomEntry));

        /// <summary>The room that a step leads to: the one where the player stands when it is done there too, and else the server's.</summary>
        private string RoomOf(MushQuestCheckpoint step, string roomEntry) =>
            step != null && IsAlsoHere(step) ? _shownRoomEntry : roomEntry ?? string.Empty;

        /// <summary>Goods are sold for a step of this quest, and their payment is on its way. Until it has come no way leads elsewhere.</summary>
        private static bool IsSaleSettling(MushActiveQuest quest) => OpenSteps(quest).Any(TacSimQuestProgress.IsSaleSettling);

        private static IEnumerable<MushQuestCheckpoint> OpenSteps(MushActiveQuest quest) => quest.Checkpoints.Where(cp => !cp.Checked && !cp.LiveReady);

        /// <summary>The open steps whose goods can be traded for now. What follows an order at the works is made there first.</summary>
        private static IEnumerable<MushQuestCheckpoint> StepsToTradeFor(MushActiveQuest quest) => OpenSteps(quest).TakeWhile(cp => !TacSimQuestProgress.IsWorks(cp));

        /// <summary>Where the server leads for this quest, or nothing while there is nothing to go for.</summary>
        private string WayOf(MushActiveQuest quest) =>
            IsSaleSettling(quest) ? string.Empty : RoomOf(NextStepOf(quest), quest.NextRoomEntry);

        /// <summary>Whether the desk of this room trades what the tracked quest wants now. Another quest has no mark there.</summary>
        public bool TradesIn(TacSimTradeAndShipState trade, string roomEntry) =>
            TryResolveContextualTradeNeed(trade, out var need, out _) && need.QuestTitle == GetTrackedActiveQuest()?.Title &&
            (need.IsTradedIn(roomEntry, trade) || (need.Step != null && IsRoomOf(need.Step, roomEntry)));

        /// <summary>Whether the tracked quest has something to do at the works, and it can be done in this room.</summary>
        public bool WantsWorksIn(string roomEntry)
        {
            var step = TrackedWorksStep;
            return step != null && step.Progress?.Stage != "working" && IsRoomOf(step, roomEntry);
        }

        /// <summary>The next step of the tracked quest when it waits for an order at the works, or null.</summary>
        internal MushQuestCheckpoint TrackedWorksStep
        {
            get
            {
                var tracked = GetTrackedActiveQuest();
                var step = tracked != null ? NextStepOf(tracked) : null;
                return TacSimQuestProgress.IsWorks(step) ? step : null;
            }
        }

        /// <summary>A rig or the works is at work, and the card says how long that still takes.</summary>
        private bool _countsDown;
        private float _nextCountAt;

        public const string LicenseStep = "prospecting_license";
        public const string RigStep = "rig_aboard";

        /// <summary>The next step of the tracked quest is the license or the rig.</summary>
        private static bool IsFitOut(MushQuestCheckpoint step) => step?.Objective?.Kind == LicenseStep || step?.Objective?.Kind == RigStep;

        /// <summary>The tracked quest still wants the license or the rig.</summary>
        public bool WantsFitOut => Wants(LicenseStep, tracked: true) || Wants(RigStep, tracked: true);

        /// <summary>
        /// The person whom the quest leads to in this room, by name: who takes it in, who fits the ship out for it, or who gives the
        /// next step of the tour. Null when the way there is for something else, such as goods, and for a step to
        /// meet somebody: the server does not say whom, and it is met by coming into their room.
        /// </summary>
        public string PersonToSeeIn(string roomEntry)
        {
            var quest = GetTrackedActiveQuest();
            if (quest == null) return TryGetNextGuidedOffer(out var offer) && offer.GiverRoomEntry == roomEntry ? offer.GiverLabel : null;
            if (ResolveObjectiveRoomEntry(quest) != roomEntry) return null;
            var step = NextStepOf(quest);
            return step == null || quest.ReadyToFinish || quest.CanFinishNow || IsFitOut(step) ? quest.TurnInName : null;
        }

        private bool IsAboardHullWrecked => _boundSpaceStage != null && _boundSpaceStage.IsHullWrecked;
        private bool IsAboardDockingActive => _boundSpaceStage != null && _boundSpaceStage.IsDockingActive;
        private bool IsAboardUnderWay => _boundTradeState != null && _boundTradeState.HasActiveVoyage;
        private bool IsAboardAshoreBlocked => IsAboardHullWrecked || IsAboardDockingActive || IsAboardUnderWay || (_boundTradeState != null && _boundTradeState.IsOnPad);
        private bool IsAboardSailBlocked => IsAboardHullWrecked || IsAboardDockingActive;
        private bool IsAboardShipContext =>
            _boundTradeState != null &&
            (!string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint) ||
             string.IsNullOrEmpty(_boundTradeState.ActiveVenue));

        private bool IsSuggestedCommandBlocked(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return false;
            string c = command.Trim().ToLowerInvariant();
            if (IsAboardSailBlocked &&
                (c.StartsWith("+ship/plan", StringComparison.Ordinal) ||
                 c.StartsWith("+ship/undock", StringComparison.Ordinal) ||
                 c.StartsWith("+ship/order depart", StringComparison.Ordinal)))
                return true;
            if (IsAboardAshoreBlocked &&
                (c == "+ship/leave" ||
                 c.StartsWith("+ship/leave ", StringComparison.Ordinal) ||
                 (IsAboardShipContext && c.StartsWith("+market/", StringComparison.Ordinal))))
                return true;
            if (IsAboardShipContext && IsAboardSailBlocked &&
                (c.StartsWith("+tv/bay", StringComparison.Ordinal) ||
                 c == "sim" ||
                 c.StartsWith("sim ", StringComparison.Ordinal)))
                return true;
            return false;
        }

        private bool IsTrackerRouteSuppressed(string command)
        {
            if (string.IsNullOrEmpty(command)) return true;
            if (IsSuggestedCommandBlocked(command))
                return true;
            if (IsAboardShipContext && (IsAboardDockingActive || IsAboardHullWrecked))
                return true;
            return false;
        }

        public void RefreshForChartUpdate()
        {
            if (LatestPanel == null) return;
            SyncStructuredTrackerCard();
            RefreshJournalBody();
            if (IsQuestDialogOpen) RefreshQuestDialogUi();
        }
        private readonly HashSet<string> _seenActiveKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, (string title, bool allowRestart, string giverName)> _seenActiveMeta = new Dictionary<string, (string, bool, string)>(StringComparer.Ordinal);
        private readonly HashSet<string> _seenRecoverRigKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _seenReadyKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _seenCheckpointKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _seenCompletedKeys = new HashSet<string>(StringComparer.Ordinal);

        public string LastCompletedNextStepHint { get; private set; } = string.Empty;
        public int LastMilestoneStep { get; private set; }
        public void BindTradeState(TacSimTradeAndShipState trade)
        {
            if (_boundTradeState != null)
                _boundTradeState.OnStateChanged -= HandleBoundTradeStateChanged;
            _boundTradeState = trade;
            if (_boundTradeState != null)
                _boundTradeState.OnStateChanged += HandleBoundTradeStateChanged;
            HandleBoundTradeStateChanged();
        }

        private void OnDestroy()
        {
            if (_surface != null) _surface.OnSurfaceTelemetryChanged -= TellPadAct;
            if (_boundTradeState != null)
            {
                _boundTradeState.OnStateChanged -= HandleBoundTradeStateChanged;
                _boundTradeState = null;
            }
        }

        private void HandleBoundTradeStateChanged()
        {
            if (LatestPanel == null) return;
            SyncStructuredTrackerCard();
            TellPadAct();
            RefreshJournalBody();
            if (IsQuestDialogOpen)
                RefreshQuestDialogUi();

            if (!_hasHydratedPanel || _boundTradeState == null || string.IsNullOrEmpty(_boundTradeState.ShipHullId))
                return;

            List<(string title, int step)> deferredReady = null;
            for (int i = 0; i < LatestPanel.Active.Count; i++)
            {
                var a = LatestPanel.Active[i];
                if (a == null || string.IsNullOrEmpty(a.Key)) continue;
                bool needsRec = TryGetQuestHoldReadinessSummary(a, out string holdSum, out _) &&
                                IsRecoverRigFirst(holdSum);
                if (needsRec)
                {
                    _seenRecoverRigKeys.Add(a.Key);
                }
                else
                {
                    _seenRecoverRigKeys.Remove(a.Key);
                    if ((a.ReadyToFinish || a.CanFinishNow) && !_seenReadyKeys.Contains(a.Key))
                    {
                        _seenReadyKeys.Add(a.Key);
                        string readyLabel = !string.IsNullOrEmpty(a.TurnInName)
                            ? (!string.IsNullOrEmpty(a.NextRoomName)
                                ? $"{a.Title} -> {a.TurnInName} ({a.NextRoomName})"
                                : $"{a.Title} -> {a.TurnInName}")
                            : a.Title;
                        deferredReady ??= new List<(string, int)>(2);
                        deferredReady.Add((readyLabel, GuidedStepNumber(a.Key)));
                    }
                }
            }
            if (deferredReady != null)
            {
                for (int i = 0; i < deferredReady.Count; i++)
                {
                    LastMilestoneStep = deferredReady[i].step;
                    OnQuestMilestoneReached?.Invoke("ready", deferredReady[i].title);
                }
            }
        }

        public bool IsOpen => _modalRoot != null && _modalRoot.activeSelf;
        public bool IsQuestDialogOpen => _questDialogRoot != null && _questDialogRoot.activeSelf;
        public bool HasAnyModalOpen => IsOpen || IsQuestDialogOpen;
        public string ActiveQuestSubTab { get; private set; } = "active";
        public MushQuestsPanel LatestPanel { get; private set; }
        /// <summary>From `tacsim.marks`: who has something for the player where they stand.</summary>
        public IReadOnlyList<MushNpcQuestMarker> RoomMarkers { get; private set; } = Array.Empty<MushNpcQuestMarker>();
        private string _marksRoomId = string.Empty;
        private IReadOnlyList<MushNpcQuestMarker> _marks = Array.Empty<MushNpcQuestMarker>();
        /// <summary>The room on screen, or null before the first view.</summary>
        private string _shownRoomId;
        private string _shownRoomEntry = string.Empty;
        public string TrackedQuestKey { get; private set; } = string.Empty;
        public string DialogNpcId { get; private set; } = string.Empty;
        public string DialogQuestKey { get; private set; } = string.Empty;
        public int ActiveQuestCount => LatestPanel?.Active.Count ?? 0;

        /// <summary>
        /// Resolves the highest-urgency quest action available in the player's current room:
        /// gold turn-in (<c>?</c>) first, then gold available offer (<c>!</c>).
        /// </summary>
        public bool TryGetNpcRoomQuestMarker(
            string npcId,
            string npcName,
            out MushNpcQuestMarker bestMarker,
            out int extraCount)
        {
            bestMarker = null;
            extraCount = 0;
            if (RoomMarkers.Count == 0)
                return false;

            string idTrim = (npcId ?? string.Empty).Trim();
            string nameTrim = (npcName ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(idTrim) && string.IsNullOrEmpty(nameTrim))
                return false;

            int bestRank = int.MaxValue;
            int bestGuided = int.MaxValue;
            var distinctKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int maxReportedCount = 0;

            for (int i = 0; i < RoomMarkers.Count; i++)
            {
                var m = RoomMarkers[i];
                if (m == null) continue;
                bool idMatch = !string.IsNullOrEmpty(idTrim) &&
                               string.Equals((m.NpcId ?? string.Empty).Trim(), idTrim, StringComparison.OrdinalIgnoreCase);
                bool nameMatch = !idMatch && !string.IsNullOrEmpty(nameTrim) &&
                                 string.Equals((m.NpcName ?? string.Empty).Trim(), nameTrim, StringComparison.OrdinalIgnoreCase);
                if (!idMatch && !nameMatch) continue;

                string distinctKey = !string.IsNullOrEmpty(m.QuestKey)
                    ? m.QuestKey
                    : $"{m.Marker}:{m.QuestTitle}";
                distinctKeys.Add(distinctKey);
                if (m.QuestCount > maxReportedCount) maxReportedCount = m.QuestCount;

                int rank = MarkerUrgencyRank(m);
                int guidedRank = (GuidedStepNumber(m.QuestKey) > 0 ||
                                  string.Equals(m.Category, "guided", StringComparison.OrdinalIgnoreCase))
                    ? 0
                    : 1;
                if (rank < bestRank || (rank == bestRank && guidedRank < bestGuided))
                {
                    bestRank = rank;
                    bestGuided = guidedRank;
                    bestMarker = m;
                }
            }

            if (bestMarker == null) return false;
            // The server sends one marker per NPC and carries the total in `quest_count`.
            extraCount = Math.Max(0, Math.Max(distinctKeys.Count, maxReportedCount) - 1);
            return true;
        }

        public bool HasActiveStep6RigRecovery(out MushActiveQuest activeQuest)
        {
            activeQuest = null;
            var panel = LatestPanel;
            if (panel == null) return false;
            for (int i = 0; i < panel.Active.Count; i++)
            {
                var q = panel.Active[i];
                if (QuestNeedsRigRecovery(q))
                {
                    activeQuest = q;
                    return true;
                }
            }
            return false;
        }

        public bool TryGetTopRoomQuestAction(
            out string symbol,
            out string npcName,
            out string questTitle,
            out string npcId,
            out string questKey,
            out bool isTurnIn)
        {
            symbol = string.Empty;
            npcName = string.Empty;
            questTitle = string.Empty;
            npcId = string.Empty;
            questKey = string.Empty;
            isTurnIn = false;

            var panel = LatestPanel;
            if (panel == null) return false;

            for (int i = 0; i < RoomMarkers.Count; i++)
            {
                var m = RoomMarkers[i];
                if (string.Equals(m.Marker, "turn_in", StringComparison.OrdinalIgnoreCase))
                {
                    symbol = "?";
                    npcName = m.NpcName ?? string.Empty;
                    questTitle = m.QuestTitle ?? string.Empty;
                    npcId = m.NpcId ?? string.Empty;
                    questKey = m.QuestKey ?? string.Empty;
                    isTurnIn = true;
                    return true;
                }
            }

            for (int i = 0; i < panel.Active.Count; i++)
            {
                var q = panel.Active[i];
                if (q.CanFinishNow && !QuestNeedsRigRecovery(q))
                {
                    symbol = "?";
                    npcName = q.TurnInName ?? string.Empty;
                    questTitle = q.Title ?? string.Empty;
                    npcId = q.TurnInId ?? string.Empty;
                    questKey = q.Key ?? string.Empty;
                    isTurnIn = true;
                    return true;
                }
            }

            for (int i = 0; i < RoomMarkers.Count; i++)
            {
                var m = RoomMarkers[i];
                if (string.Equals(m.Marker, "available", StringComparison.OrdinalIgnoreCase))
                {
                    symbol = "!";
                    npcName = m.NpcName ?? string.Empty;
                    questTitle = m.QuestTitle ?? string.Empty;
                    npcId = m.NpcId ?? string.Empty;
                    questKey = m.QuestKey ?? string.Empty;
                    isTurnIn = false;
                    return true;
                }
            }

            var offer = GetPrioritizedAvailableOffer(panel);
            if (offer != null)
            {
                symbol = "!";
                npcName = offer.GiverName ?? string.Empty;
                questTitle = offer.Title ?? string.Empty;
                npcId = offer.GiverId ?? string.Empty;
                questKey = offer.Key ?? string.Empty;
                isTurnIn = false;
                return true;
            }

            return false;
        }

        public MushAvailableQuest GetPrioritizedAvailableOffer()
        {
            return GetPrioritizedAvailableOffer(LatestPanel);
        }

        private static MushAvailableQuest GetPrioritizedAvailableOffer(MushQuestsPanel panel)
        {
            if (panel == null || panel.Available.Count == 0) return null;
            for (int i = 0; i < panel.Available.Count; i++)
            {
                var av = panel.Available[i];
                if (av != null && IsOfTour(av.Category, av.Key))
                    return av;
            }
            return panel.Available[0];
        }

        /// <summary>
        /// Counts distinct actionable quests (`turn_in` / `available`) currently present in this room
        /// across room markers, ready active turn-ins, and room offers.
        /// </summary>
        public int CountActionableRoomQuests()
        {
            var panel = LatestPanel;
            if (panel == null) return 0;
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < RoomMarkers.Count; i++)
            {
                var m = RoomMarkers[i];
                if (m == null) continue;
                bool isTurnIn = string.Equals(m.Marker, "turn_in", StringComparison.OrdinalIgnoreCase);
                if (isTurnIn ||
                    string.Equals(m.Marker, "available", StringComparison.OrdinalIgnoreCase))
                {
                    keys.Add(!string.IsNullOrEmpty(m.QuestKey) ? m.QuestKey : $"{m.Marker}:{m.NpcId}:{m.QuestTitle}");
                }
            }
            for (int i = 0; i < panel.Active.Count; i++)
            {
                var q = panel.Active[i];
                if (q != null && q.CanFinishNow && !QuestNeedsRigRecovery(q) && !string.IsNullOrEmpty(q.Key))
                    keys.Add(q.Key);
            }
            for (int i = 0; i < panel.Available.Count; i++)
            {
                var av = panel.Available[i];
                if (av != null && !string.IsNullOrEmpty(av.Key))
                    keys.Add(av.Key);
            }
            return keys.Count;
        }
        public int AvailableQuestCount => LatestPanel?.Available.Count ?? 0;
        public int CompletedQuestCount => LatestPanel?.Completed.Count ?? 0;

        public bool HasPinnedObjective => !string.IsNullOrEmpty(PinnedTitle);
        public bool IsJournalPrefillVisible => _qPrefillBtn != null && _qPrefillBtn.gameObject.activeSelf;
        public bool IsJournalWayfinderVisible => _qWayfinderBtn != null && _qWayfinderBtn.gameObject.activeSelf;
        public string JournalPrefillLabelSnapshot => _qPrefillLbl != null ? _qPrefillLbl.text : string.Empty;
        public string JournalPrimaryLabelSnapshot => _qPrimaryLbl != null ? _qPrimaryLbl.text : string.Empty;
        public string GuidedTourProgressSnapshot
        {
            get
            {
                if (!TryGetGuidedTourProgress(out int done, out int total, out int curStep, out bool allDone))
                    return string.Empty;
                var bar = new StringBuilder(total + 2);
                bar.Append('[');
                for (int s = 1; s <= total; s++)
                {
                    if (s <= done) bar.Append('#');
                    else if (!allDone && s == curStep) bar.Append('>');
                    else bar.Append('-');
                }
                bar.Append(']');
                return allDone
                    ? $"CORRIDOR CAPTAIN {bar} {done}/{total}"
                    : $"TOUR {bar} {done}/{total}";
            }
        }

        public string GuidedTourRoadmapSnapshot
        {
            get
            {
                var steps = new List<GuidedTourRoadmapStep>(GuidedTourRoadmapMeta.Length);
                if (!TryGetGuidedTourRoadmap(steps)) return string.Empty;
                var sb = new StringBuilder(192);
                for (int i = 0; i < steps.Count; i++)
                {
                    if (i > 0) sb.Append("  ");
                    var s = steps[i];
                    string badge = s.Status == GuidedTourStepStatus.Completed ? "[✓]"
                        : s.Status == GuidedTourStepStatus.Active ? (s.ReadyToTurnIn ? "[?]" : "[▸]")
                        : s.Status == GuidedTourStepStatus.Available ? "[!]"
                        : "[○]";
                    sb.Append(badge).Append(' ').Append(s.Step).Append(". ").Append(s.ShortLabel);
                }
                return sb.ToString();
            }
        }

        public bool TryGetActiveCoopAction(out string questTitle, out string label, out string command)
        {
            questTitle = string.Empty;
            label = string.Empty;
            command = string.Empty;
            var active = GetTrackedActiveQuest();
            if (active != null &&
                TryGetSuggestedCommand(active, out string sugLbl, out string sugCmd) &&
                sugCmd.StartsWith("+coop/", StringComparison.OrdinalIgnoreCase))
            {
                questTitle = active.Title;
                label = sugLbl;
                command = sugCmd;
                return true;
            }
            return false;
        }

        public bool TryGetRefitHoldReadiness(TacSimTradeAndShipState trade, out QuestRefitHoldReadiness readiness)
        {
            readiness = default;
            if (trade == null) return false;
            if (!TryGetActiveCoopAction(out _, out _, out string cmd) ||
                !cmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            readiness = QuestRefitHoldReadiness.Of(trade);
            return true;
        }

        /// <summary>The color of a departure check: green when the server says that she can leave, and once she is under way.</summary>
        public static string PreflightColorHex(string summary) =>
            summary != null && (summary.StartsWith("[IN TRANSIT]", StringComparison.Ordinal) || summary.StartsWith("[READY TO LEAVE]", StringComparison.Ordinal))
                ? "#55EE99"
                : "#FFD166";

        public bool TryGetSailingPreflightReadiness(TacSimTradeAndShipState trade, out QuestSailingPreflightReadiness readiness)
        {
            readiness = default;
            if (trade == null) return false;
            string curVenue = !string.IsNullOrEmpty(trade.ActiveVenue) ? trade.ActiveVenue : trade.AboardDockedPortHint;
            if (!TryGetActiveDestinationPort(out var dest) && !TryGetNextGuidedOfferDestination(curVenue, out dest)) return false;

            bool cargoRequired = false;
            bool cargoNeedsBuy = false;
            string cargoLabel = string.Empty;
            int cargoQty = 0;
            int cargoTarget = 0;
            QuestTradeNeed need = default;
            if (TryGetActiveTradeNeed(out need) &&
                !string.Equals(need.CommoditySlug, "propellant", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(need.CommoditySlug, "provisions", StringComparison.OrdinalIgnoreCase) &&
                !need.IsBoughtElsewhere(trade))
            {
                cargoRequired = true;
                cargoNeedsBuy = need.WantsBuy;
                cargoLabel = need.CommoditySlug.Replace('_', ' ');
                cargoTarget = Mathf.Max(1, need.TargetQuantity);
                cargoQty = need.Aboard(trade);
            }

            readiness = new QuestSailingPreflightReadiness(
                trade.Passages.To(dest.PortId),
                trade.TankTonnes,
                trade.StoresCrewDays,
                cargoRequired,
                cargoLabel,
                cargoQty,
                cargoTarget,
                cargoNeedsBuy);
            return true;
        }

        public bool NeedsOriginPortProcurement(TacSimTradeAndShipState trade)
        {
            if (trade == null || string.IsNullOrEmpty(trade.ShipHullId)) return false;
            var tracked = GetTrackedActiveQuest();
            if (tracked == null || tracked.ReadyToFinish || tracked.CanFinishNow) return false;
            QuestTradeNeed need = default;
            if (!TryGetFirstTradeNeedForQuest(tracked, out need)) return false;
            if (!need.WantsBuy || need.IsBoughtElsewhere(trade) || TryGetSaleHere(tracked, out _)) return false;
            if (string.Equals(need.CommoditySlug, "propellant", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(need.CommoditySlug, "provisions", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return need.Aboard(trade) < Mathf.Max(1, need.TargetQuantity);
        }

        /// <summary>Whether the ship lies at the port where this step sells its goods, and some that count are aboard.</summary>
        private bool SellsHere(MushQuestCheckpoint step, QuestTradeNeed need)
        {
            var trade = _boundTradeState;
            if (!need.WantsSell || trade == null || !trade.AtBerth || trade.IsOnPad || trade.HasPassage || need.Aboard(trade) <= 0) return false;
            string here = TacSimTradeAndShipState.VenueNamed(trade.ShipDockedPort, out _);
            string sold = !string.IsNullOrEmpty(step.Objective?.SalePort) ? step.Objective.SalePort : InferStationPortFromRoomEntry(step.RoomEntry);
            return here.Length > 0 && here == sold && (trade.ActiveVenue.Length == 0 || TacSimTradeAndShipState.VenueNamed(trade.ActiveVenue, out _) == here);
        }

        /// <summary>
        /// The step of the quest that sells what is aboard at the port where she lies. The purchase before it may still be open: here
        /// it cannot be made up for, and the goods are aboard.
        /// </summary>
        private bool TryGetSaleHere(MushActiveQuest quest, out MushQuestCheckpoint sale)
        {
            sale = null;
            if (quest == null || quest.ReadyToFinish || quest.CanFinishNow) return false;
            string bought = null;
            foreach (var step in quest.Checkpoints.Where(cp => !cp.Checked && !cp.LiveReady))
            {
                if (!TryExtractTradeNeedFromCheckpoint(quest.Title, step, out var need) || (bought != null && need.CommoditySlug != bought)) return false;
                if (SellsHere(step, need))
                {
                    sale = step;
                    return true;
                }
                if (need.WantsSell) return false;
                bought = need.CommoditySlug;
            }
            return false;
        }

        private static bool TryGetFirstTradeNeedForQuest(MushActiveQuest q, out QuestTradeNeed need)
        {
            need = default;
            if (q == null) return false;
            foreach (var cp in StepsToTradeFor(q))
            {
                if (TryExtractTradeNeedFromCheckpoint(q.Title, cp, out need))
                    return true;
            }
            return false;
        }

        public bool TryGetQuestHoldReadinessSummary(MushActiveQuest q, out string summary, out bool ready)
        {
            bool any = TryGetHold(q, out summary, out var said);
            ready = said.IsReady;
            return any;
        }

        /// <summary>What of the goods of a quest is aboard: as one line with a tag, which many places read, and in plain words.</summary>
        private bool TryGetHold(MushActiveQuest q, out string summary, out TacSimQuestReadiness said)
        {
            summary = string.Empty;
            said = default;
            bool ready;
            if (q == null || _boundTradeState == null || string.IsNullOrEmpty(_boundTradeState.ShipHullId))
                return false;

            if (TryGetSuggestedCommand(q, out _, out string sugCmd) &&
                sugCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
            {
                bool hasCargoLots = false;
                for (int i = 0; i < _boundTradeState.CargoLots.Count; i++)
                {
                    if (_boundTradeState.CargoLots[i] != null && _boundTradeState.CargoLots[i].Quantity > 0)
                    {
                        hasCargoLots = true;
                        break;
                    }
                }
                bool cargoEmpty = _boundTradeState.HoldMassTonnes <= 0 && !hasCargoLots;
                int tankT = Mathf.Max(0, _boundTradeState.TankTonnes);
                ready = cargoEmpty;
                string cargoTxt = cargoEmpty ? "Cargo empty" : $"Cargo {_boundTradeState.HoldMassTonnes}t";
                string storesTxt = $"Stores {_boundTradeState.StoresCrewDays}d OK";
                string tag = ready ? "[READY]" : "[REFIT CHECK]";
                summary = $"{tag} {cargoTxt} | {storesTxt} | Tank {tankT}t OK";
                said = new TacSimQuestReadiness(ready ? "The hold is clear for the refit"
                    : $"Clear the hold first{(_boundTradeState.HoldMassTonnes > 0 ? $": {_boundTradeState.HoldMassTonnes} t of cargo aboard" : string.Empty)}", ready);
                return true;
            }

            var qNeeds = new List<QuestTradeNeed>(4);
            foreach (var cp in StepsToTradeFor(q))
            {
                if (TryExtractTradeNeedFromCheckpoint(q.Title, cp, out var extracted))
                    qNeeds.Add(extracted);
            }
            if (qNeeds.Count == 0)
            {
                if (!TryGetSurfaceMiningStatusForQuest(q, out var qm))
                    return false;
                int oreCur = _boundTradeState.GetHoldCommodityQuantity(qm.TargetOreSlug);
                ready = oreCur >= 1;
                string oreLabel = qm.TargetOreSlug.Replace('_', ' ').ToUpperInvariant();
                if (ready)
                {
                    summary = $"[ORE HOLD READY] {oreLabel}: {oreCur}/1 t";
                }
                else if (qm.RecoverRig)
                {
                    summary = $"[RECOVER RIG FIRST] {oreLabel}: {oreCur}/1 t (run {TacSimRecoverRig.Command})";
                }
                else
                {
                    summary = $"[ORE HOLD] {oreLabel}: {oreCur}/1 t";
                }
                string ore = $"{GoodWords(qm.TargetOreSlug)} {oreCur} of 1 t in the hold";
                said = new TacSimQuestReadiness(!ready && qm.RecoverRig ? $"Recover rig first: {ore}" : TacSimFeedWords.Capital(ore), ready, !ready && qm.RecoverRig);
                return true;
            }

            int primaryIdx = 0;
            for (int i = 0; i < qNeeds.Count; i++)
            {
                int curI = qNeeds[i].Aboard(_boundTradeState);
                int tgtI = Mathf.Max(1, qNeeds[i].TargetQuantity);
                if (curI < tgtI)
                {
                    primaryIdx = i;
                    break;
                }
            }

            var need = qNeeds[primaryIdx];
            int current = need.Aboard(_boundTradeState);
            int target = Mathf.Max(1, need.TargetQuantity);
            string unit = string.Equals(need.CommoditySlug, "propellant", StringComparison.OrdinalIgnoreCase)
                ? "t"
                : string.Equals(need.CommoditySlug, "provisions", StringComparison.OrdinalIgnoreCase)
                    ? "d"
                    : "u";
            string label = need.CommoditySlug.Replace('_', ' ').ToUpperInvariant();
            bool unrecorded = current >= target && need.IsPurchaseOpenIn(qNeeds);
            ready = current >= target && !unrecorded;
            string holdTag = ready ? "[HOLD READY]" : unrecorded ? "[ABOARD]" : "[HOLD]";
            var sb = new StringBuilder(96);
            sb.Append($"{holdTag} {label}: {current}/{target} {unit}");
            var aboard = new List<(string Goods, string Where)> { AboardWords(need, qNeeds, current, target) };
            if (qNeeds.Count > 1)
            {
                bool appended = false;
                for (int i = 0; i < qNeeds.Count; i++)
                {
                    var ex = qNeeds[i];
                    // The metals to buy and the metals to deliver are the same load.
                    if (i == primaryIdx || ex.CommoditySlug == qNeeds[primaryIdx].CommoditySlug) continue;
                    int exCur = ex.Aboard(_boundTradeState);
                    int exTgt = Mathf.Max(1, ex.TargetQuantity);
                    string exUnit = string.Equals(ex.CommoditySlug, "propellant", StringComparison.OrdinalIgnoreCase)
                        ? "t"
                        : string.Equals(ex.CommoditySlug, "provisions", StringComparison.OrdinalIgnoreCase)
                            ? "d"
                            : "u";
                    string exLabel = ex.CommoditySlug.Replace('_', ' ').ToUpperInvariant();
                    sb.Append(appended ? ", " : " | ");
                    appended = true;
                    aboard.Add(AboardWords(ex, qNeeds, exCur, exTgt));
                    sb.Append(exCur >= exTgt
                        ? $"{exLabel} {exCur}/{exTgt}{exUnit} OK"
                        : $"{exLabel} {exCur}/{exTgt}{exUnit}");
                }
            }
            summary = sb.ToString();
            // Goods of the same kind of state stand before the words for it.
            var words = aboard.Select((one, at) => at + 1 < aboard.Count && aboard[at + 1].Where == one.Where ? one.Goods : $"{one.Goods} {one.Where}");
            said = new TacSimQuestReadiness(TacSimFeedWords.Capital(string.Join(" · ", words)), ready, isUncounted: unrecorded);
            return true;
        }

        private static string GoodWords(string good) => (good ?? string.Empty).Replace('_', ' ');

        /// <summary>
        /// `metals 12 of 60 t` and `aboard`, in the unit of the good. Of a run the server counts what was bought for it, and more can be aboard.
        /// A whole load whose purchase is still open is no part of anything: it is aboard, and does not count yet.
        /// </summary>
        private static (string Goods, string Where) AboardWords(QuestTradeNeed need, List<QuestTradeNeed> open, int have, int target)
        {
            string Amount(int much) => TacSimFeedWords.Amount(much, TacSimReference.HasGood(need.CommoditySlug) ? TacSimReference.Text("goods", need.CommoditySlug, "unit") : null);
            string good = GoodWords(need.CommoditySlug);
            if (TacSimQuestProgress.IsBuying(need.Step)) return ($"{good} {have} of {Amount(target)}", "bought for this quest");
            return have >= target && need.IsPurchaseOpenIn(open) ? ($"{good} {Amount(have)}", "aboard, the purchase is not recorded yet") : ($"{good} {have} of {Amount(target)}", "aboard");
        }

        /// <summary>What is in the way of the open step, when that is to buy goods, or nothing. Plain text.</summary>
        private string OpenStepIsBlockedBy(MushActiveQuest q)
        {
            var open = q.Checkpoints.Find(cp => !cp.Checked && !cp.LiveReady);
            return _boundTradeState != null && TryExtractTradeNeedFromCheckpoint(q.Title, open, out var need) ? need.InTheWay(_boundTradeState) : string.Empty;
        }

        private bool IsMiningOreStowed(QuestSurfaceMiningStatus status)
        {
            return status.MineDone &&
                   _boundTradeState != null &&
                   !string.IsNullOrEmpty(_boundTradeState.ShipHullId) &&
                   _boundTradeState.GetHoldCommodityQuantity(status.TargetOreSlug) >= 1;
        }

        public bool TryGetQuestPreflightReadinessSummary(MushActiveQuest q, out string summary, out bool stocked)
        {
            bool any = TryGetFlight(q, out summary, out var said);
            stocked = said.IsReady;
            return any;
        }

        /// <summary>Whether the ship can fly to where the quest leads: as one line with a tag, which many places read, and in plain words.</summary>
        private bool TryGetFlight(MushActiveQuest q, out string summary, out TacSimQuestReadiness said)
        {
            summary = string.Empty;
            said = default;
            bool stocked;
            if (q == null || _boundTradeState == null || string.IsNullOrEmpty(_boundTradeState.ShipHullId))
                return false;
            if (TryGetSurfaceMiningStatusForQuest(q, out var pm) && pm.MineDone &&
                _boundTradeState.GetHoldCommodityQuantity(pm.TargetOreSlug) < 1)
                return false;
            if (!TryGetDestinationPortForQuest(q, out var dest) || string.IsNullOrEmpty(dest.PortLabel))
                return false;
            bool isSurfaceMining = TryGetSurfaceMiningStatusForQuest(q, out _);
            bool wantsSell = TryGetFirstTradeNeedForQuest(q, out var destNeed) && destNeed.WantsSell;
            // Nobody has to fly to the port where they are, to sell there or to turn the quest in.
            bool allMet = q.Checkpoints.All(cp => cp.Checked || cp.LiveReady);
            bool staysHere = allMet || IsSaleSettling(q) || TacSimQuestProgress.IsWorks(NextStepOf(q));
            if ((staysHere || (!isSurfaceMining && wantsSell)) && IsQuestAtDestinationPort(q))
                return false;
            string destLabel = dest.PortLabel;
            string destPortId = dest.PortId;

            int fuelT = Mathf.Max(0, _boundTradeState.TankTonnes);
            int provD = Mathf.Max(0, _boundTradeState.StoresCrewDays);
            // The line names the port that she is bound for, which need not be the quest's.
            if (_boundTradeState.HasPassage)
            {
                stocked = true;
                summary = $"[IN TRANSIT] {_boundTradeState.VoyageLine} | Fuel {fuelT}t | Provisions {provD}d";
                said = new TacSimQuestReadiness($"{_boundTradeState.VoyageLine} · fuel {fuelT} t · provisions {provD} d", true);
                return true;
            }
            var passage = _boundTradeState.Passages.To(destPortId);
            bool cargoOk = true;
            string cargoSeg = string.Empty;
            if (TryGetFirstTradeNeedForQuest(q, out var need) &&
                !string.Equals(need.CommoditySlug, "propellant", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(need.CommoditySlug, "provisions", StringComparison.OrdinalIgnoreCase) &&
                !need.IsBoughtElsewhere(_boundTradeState))
            {
                int target = Mathf.Max(1, need.TargetQuantity);
                int have = need.Aboard(_boundTradeState);
                if (have < target)
                {
                    cargoOk = false;
                    string cargoLabel = need.CommoditySlug.Replace('_', ' ');
                    cargoSeg = $"✗ {cargoLabel} {have}/{target}";
                }
            }

            stocked = cargoOk && IsStocked(passage);
            QuestTradeNeed restockNeed = default;
            if (!stocked) TryGetOriginPortRestockNeed(q, out restockNeed);
            string line = summary = DepartureLine(passage, cargoSeg, destLabel, destPortId, restockNeed);
            // The tag at the start is the one that the line was made with.
            string tag = new[] { CargoMissing, passage.Tag }.FirstOrDefault(one => line.StartsWith(one, StringComparison.Ordinal)) ?? string.Empty;
            said = new TacSimQuestReadiness(line.Substring(tag.Length).TrimStart(), stocked);
            return true;
        }

        public enum NpcQuestQuickActionKind
        {
            None = 0,
            CoopEnroll = 1,
            ExchangeBuy = 2,
            DestSell = 3,
            SailPlan = 4
        }

        public bool IsQuestAtDestinationPort(MushActiveQuest q)
        {
            if (q == null || _boundTradeState == null)
                return false;
            string curVenue = !string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                ? _boundTradeState.ActiveVenue
                : _boundTradeState.AboardDockedPortHint;
            string curPort = NormalizeOriginRestockPort(curVenue);
            if (string.IsNullOrEmpty(curPort))
                return false;
            return TryGetDestinationPortForQuest(q, out var dest) &&
                   !string.IsNullOrEmpty(dest.PortId) &&
                   string.Equals(curPort, dest.PortId, StringComparison.OrdinalIgnoreCase);
        }

        public bool TryGetNpcQuestQuickAction(
            MushActiveQuest q,
            out NpcQuestQuickActionKind kind,
            out string destPortId,
            out string destPortLabel)
        {
            kind = NpcQuestQuickActionKind.None;
            destPortId = string.Empty;
            destPortLabel = string.Empty;
            if (q == null || q.CanFinishNow || q.ReadyToFinish)
                return false;

            if (TryGetSuggestedCommand(q, out _, out string sugCmd) &&
                sugCmd.StartsWith("+coop/enroll", StringComparison.OrdinalIgnoreCase))
            {
                kind = NpcQuestQuickActionKind.CoopEnroll;
                return true;
            }

            if (_boundTradeState == null || string.IsNullOrEmpty(_boundTradeState.ShipHullId))
                return false;

            string curVenue = !string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                ? _boundTradeState.ActiveVenue
                : _boundTradeState.AboardDockedPortHint;
            string curPort = NormalizeOriginRestockPort(curVenue);
            if (string.IsNullOrEmpty(curPort))
                return false;

            bool hasDest = TryGetDestinationPortForQuest(q, out var dest);
            bool atDest = hasDest &&
                          !string.IsNullOrEmpty(dest.PortId) &&
                          string.Equals(curPort, dest.PortId, StringComparison.OrdinalIgnoreCase);

            bool hasHold = TryGetQuestHoldReadinessSummary(q, out string holdSum, out bool holdReady);
            bool hasTradeNeed = TryGetFirstTradeNeedForQuest(q, out var tradeNeed);
            bool isTradeHold = hasHold &&
                               (holdSum.StartsWith("[HOLD]", StringComparison.Ordinal) ||
                                holdSum.StartsWith("[HOLD READY]", StringComparison.Ordinal));
            if (isTradeHold && !holdReady && hasTradeNeed && tradeNeed.WantsBuy && !tradeNeed.IsBoughtElsewhere(_boundTradeState))
            {
                kind = NpcQuestQuickActionKind.ExchangeBuy;
                return true;
            }
            if (isTradeHold && holdReady && hasTradeNeed && tradeNeed.WantsSell && atDest)
            {
                kind = NpcQuestQuickActionKind.DestSell;
                return true;
            }
            if (!IsAboardSailBlocked &&
                !atDest &&
                hasDest &&
                !string.IsNullOrEmpty(dest.PortId) &&
                !string.Equals(dest.PortId, "commons", StringComparison.OrdinalIgnoreCase) &&
                TryGetQuestPreflightReadinessSummary(q, out _, out bool pfStocked) &&
                pfStocked)
            {
                kind = NpcQuestQuickActionKind.SailPlan;
                destPortId = dest.PortId;
                destPortLabel = !string.IsNullOrEmpty(dest.PortLabel) ? dest.PortLabel : dest.PortId;
                return true;
            }
            return false;
        }

        /// <summary>
        /// What the client sees aboard for a step that the server has not recorded. It never has the mark or the green of one that
        /// is done.
        /// </summary>
        public bool TryGetCheckpointLiveBadge(
            MushQuestCheckpoint cp,
            out string badge,
            out string colorHex)
        {
            badge = string.Empty;
            colorHex = "#FFDD55";
            if (cp == null || cp.Checked || cp.LiveReady) return false;
            string count = TacSimQuestProgress.Count(cp);
            if (count.Length > 0)
            {
                // The server counts what is done. Only where to go on is the client's to add.
                bool trades = TryExtractTradeNeedFromCheckpoint(string.Empty, cp, out var counted) && cp.Progress.Pending == 0 && _boundTradeState != null;
                bool isLoaded = trades && cp.Progress.Stage == "sell" && _boundTradeState.GetHoldCommodityQuantity(counted.CommoditySlug) >= counted.TargetQuantity;
                badge = trades && SellsHere(cp, counted) ? $"{count} [SELL HERE]" : isLoaded ? $"{count} [LOADED -> SAIL]" : count;
                return true;
            }
            if (_boundTradeState == null || string.IsNullOrEmpty(_boundTradeState.ShipHullId)) return false;

            string idLow = (cp.Id ?? string.Empty).ToLowerInvariant();
            string titleLow = (cp.Title ?? string.Empty).ToLowerInvariant();
            string instrLow = (cp.Instructions ?? string.Empty).ToLowerInvariant();
            string textLow = $"{idLow} {titleLow} {instrLow}";

            if (idLow.Contains("refit_dray", StringComparison.Ordinal) ||
                textLow.Contains("+coop/refit", StringComparison.Ordinal))
            {
                bool cargoEmpty = _boundTradeState.HoldMassTonnes <= 0;
                if (cargoEmpty && _boundTradeState.CargoLots != null)
                {
                    for (int i = 0; i < _boundTradeState.CargoLots.Count; i++)
                    {
                        if (_boundTradeState.CargoLots[i] != null && _boundTradeState.CargoLots[i].Quantity > 0)
                        {
                            cargoEmpty = false;
                            break;
                        }
                    }
                }
                if (cargoEmpty)
                {
                    badge = "[HOLD CLEAR]";
                }
                else
                {
                    badge = "[CLEAR HOLD]";
                    colorHex = "#FF7777";
                }
                return true;
            }

            if (idLow.StartsWith("mine_", StringComparison.Ordinal) ||
                titleLow.StartsWith("mine ", StringComparison.Ordinal))
            {
                string oreSlug = "carbon_ore";
                if (textLow.Contains("rare_earths", StringComparison.Ordinal) || textLow.Contains("rare earths", StringComparison.Ordinal))
                    oreSlug = "rare_earths";
                else if (textLow.Contains("metals", StringComparison.Ordinal))
                    oreSlug = "metals";
                else if (textLow.Contains("volatiles", StringComparison.Ordinal) || textLow.Contains("water_ice", StringComparison.Ordinal))
                    oreSlug = "volatiles";
                int haveOre = _boundTradeState.GetHoldCommodityQuantity(oreSlug);
                int targetOre = ExtractLeadingPositiveInt(cp.Title);
                if (targetOre <= 0) targetOre = ExtractLeadingPositiveInt(cp.Instructions);
                if (targetOre <= 0) targetOre = 1;
                if (haveOre >= targetOre)
                {
                    badge = "[STOWED]";
                    return true;
                }
                return false;
            }

            if (!TryExtractTradeNeedFromCheckpoint(string.Empty, cp, out var need))
                return false;
            int target = Mathf.Max(1, need.TargetQuantity);
            int have = _boundTradeState.GetHoldCommodityQuantity(need.CommoditySlug);
            string unit = need.CommoditySlug == "propellant"
                ? "t"
                : (need.CommoditySlug == "provisions" ? "d" : "u");
            // The goods come aboard before the payment settles, and the step is met only after that.
            if (have >= target && need.WantsBuy && !need.WantsSell && TacSimMarketBooks.SettlingGoods(_orders.Data).Contains(need.CommoditySlug))
            {
                badge = "Paid, settling...";
                return true;
            }
            bool sellsHere = SellsHere(cp, need);
            if (have >= target || sellsHere)
            {
                badge = sellsHere ? "[SELL HERE]" : need.WantsBuy && need.WantsSell ? "[LOADED -> SAIL]" : "[STOWED]";
                return true;
            }
            if (have > 0)
            {
                badge = $"[{have}/{target}{unit}]";
                return true;
            }
            return false;
        }

        private readonly PortFeedPane _ordersFeed = new PortFeedPane(TacSimMarketBooks.Feed, "my_orders");
        private PortSectionView _orders = PortSectionView.Loading;
        /// <summary>Whether a quest has something to buy that is not recorded yet.</summary>
        private bool _buysForQuest;
        private readonly PortFeedPane _worksFeed = new PortFeedPane(TacSimBayDesk.Feed, "orders");
        private PortSectionView _works = PortSectionView.Loading;
        private float _worksReadAt;
        /// <summary>Whether the next step of a quest is an order at the works.</summary>
        private bool _worksForQuest;

        internal void FollowFeeds(PortFeedStore feeds)
        {
            _ordersFeed.Follow(_buysForQuest, feeds);
            _worksFeed.Follow(_worksForQuest, feeds);
            if (!_countsDown || Time.unscaledTime < _nextCountAt) return;
            _nextCountAt = Time.unscaledTime + 1f;
            SyncStructuredTrackerCard();
            TellPadAct();
        }

        internal void ReadFeeds()
        {
            var view = _ordersFeed.View("my_orders");
            var works = _worksFeed.View("orders");
            if (ReferenceEquals(view, _orders) && ReferenceEquals(works, _works)) return;
            if (!ReferenceEquals(works, _works)) _worksReadAt = Time.unscaledTime;
            (_orders, _works) = (view, works);
            HandleBoundTradeStateChanged();
        }

        /// <summary>What to do now for the open step, when that is an order at the works, or nothing. Plain text.</summary>
        private string WorksWords(MushQuestCheckpoint step) =>
            TacSimQuestProgress.IsWorks(step) ? TacSimQuestProgress.WorksWords(step, TacSimQuestProgress.OrdersFor(step, _works), Time.unscaledTime - _worksReadAt) : string.Empty;

        public static string InferStationPortFromRoomEntry(string roomEntry)
        {
            if (string.IsNullOrWhiteSpace(roomEntry)) return null;
            string low = roomEntry.Trim().ToLowerInvariant();
            if (!low.StartsWith("room.", StringComparison.Ordinal) || low.Length < 7)
                return null;
            char prefix = low[5];
            if (!char.IsDigit(low[6]))
                return null;
            switch (prefix)
            {
                case 'c': return "ceres";
                case 'p': return "stickney";
                case 'l': return "luna";
                case 'd': return "deimos";
                case 't': return "titan";
                default: return null;
            }
        }

        public static string FormatPortDisplayName(string portId)
        {
            if (string.IsNullOrWhiteSpace(portId)) return "Ceres Freeport";
            string trimmed = portId.Trim();
            for (int d = 0; d < KnownDestinations.Length; d++)
            {
                if (string.Equals(KnownDestinations[d].portId, trimmed, StringComparison.OrdinalIgnoreCase))
                    return KnownDestinations[d].portLabel;
            }
            return trimmed;
        }

        public bool NeedsSurfaceExpeditionBoarding()
        {
            var active = GetTrackedActiveQuest();
            if (active == null || active.ReadyToFinish || active.CanFinishNow) return false;
            if (!TryGetSurfaceMiningStatusForQuest(active, out var mining) || mining.MineDone)
                return false;
            if (TryGetOriginPortRestockNeed(active, out _))
                return false;
            return true;
        }

        public bool TryGetActiveShipTargetCompartment(out string targetCompartment)
        {
            return TryGetActiveShipTargetCompartment(null, out targetCompartment, settledPad: false);
        }

        private static readonly string[] CorridorStationPorts = { "ceres", "stickney", "luna", "deimos", "titan" };

        private static string InferOriginPortFromTradeQuest(MushActiveQuest q, string excludeDestPort)
        {
            if (q == null) return null;
            MushQuestCheckpoint cp = null;
            for (int i = 0; i < q.Checkpoints.Count; i++)
            {
                if (!q.Checkpoints[i].Checked && !q.Checkpoints[i].LiveReady)
                {
                    cp = q.Checkpoints[i];
                    break;
                }
            }
            if (cp == null && q.Checkpoints.Count > 0)
                cp = q.Checkpoints[0];
            string textLow = $"{q.Title} {cp?.Title ?? string.Empty} {cp?.Instructions ?? string.Empty} {q.NextStep}".ToLowerInvariant();
            for (int i = 0; i < CorridorStationPorts.Length; i++)
            {
                string port = CorridorStationPorts[i];
                if (!string.IsNullOrEmpty(excludeDestPort) &&
                    string.Equals(port, excludeDestPort, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (textLow.Contains($"at {port}", StringComparison.Ordinal) ||
                    textLow.Contains($"from {port}", StringComparison.Ordinal) ||
                    textLow.Contains($"{port}'s", StringComparison.Ordinal) ||
                    textLow.Contains($"{port} exchange", StringComparison.Ordinal) ||
                    textLow.Contains($"{port} co-op", StringComparison.Ordinal))
                {
                    return port;
                }
            }
            return null;
        }

        public bool TryGetActiveShipTargetCompartment(string dockedPortSlug, out string targetCompartment, bool settledPad = false)
        {
            targetCompartment = string.Empty;
            var active = GetTrackedActiveQuest();
            if (active != null && IsSaleSettling(active)) return false;
            if (TryGetPadAct(active, out var padAct))
            {
                targetCompartment = padAct.AtHelm ? "bridge" : "bay";
                return true;
            }
            QuestSurfaceMiningStatus mining = default;
            bool hasMining = active != null && TryGetSurfaceMiningStatusForQuest(active, out mining);
            string dockedStation = settledPad ? null : dockedPortSlug;
            if (!string.IsNullOrWhiteSpace(dockedStation))
            {
                string dockedTrim = dockedStation.Trim();
                bool miningBlocking = hasMining && !mining.MineDone;
                if (active != null &&
                    (!miningBlocking || active.ReadyToFinish || active.CanFinishNow))
                {
                    string targetPort = null;
                    if (!TryGetPortToBuyAt(active, out _) && TryGetMinimapObjective(out string objRoom, out _, out _))
                    {
                        targetPort = InferStationPortFromRoomEntry(objRoom);
                        if (!string.IsNullOrEmpty(targetPort) &&
                            string.Equals(targetPort, dockedTrim, StringComparison.OrdinalIgnoreCase))
                        {
                            targetCompartment = "airlock";
                            return true;
                        }
                    }
                    if (!active.ReadyToFinish &&
                        !active.CanFinishNow &&
                        _boundTradeState != null &&
                        !string.IsNullOrEmpty(_boundTradeState.ShipHullId) &&
                        NeedsOriginPortProcurement(_boundTradeState))
                    {
                        string originPort = InferOriginPortFromTradeQuest(active, targetPort);
                        bool atOrigin = !string.IsNullOrEmpty(originPort)
                            ? string.Equals(originPort, dockedTrim, StringComparison.OrdinalIgnoreCase)
                            : !string.Equals(targetPort, dockedTrim, StringComparison.OrdinalIgnoreCase);
                        if (atOrigin)
                        {
                            targetCompartment = "airlock";
                            return true;
                        }
                    }
                    if (!active.ReadyToFinish &&
                        !active.CanFinishNow &&
                        _boundTradeState != null &&
                        !string.IsNullOrEmpty(_boundTradeState.ShipHullId) &&
                        TryGetOriginPortRestockNeed(active, out _, dockedTrim))
                    {
                        targetCompartment = "airlock";
                        return true;
                    }
                }
            }
            if (hasMining)
            {
                if (!mining.MineDone)
                {
                    if (!string.IsNullOrWhiteSpace(dockedStation) &&
                        _boundTradeState != null &&
                        !string.IsNullOrEmpty(_boundTradeState.ShipHullId) &&
                        TryGetOriginPortRestockNeed(active, out _, dockedStation.Trim()))
                    {
                        targetCompartment = "airlock";
                        return true;
                    }
                    targetCompartment = !string.IsNullOrWhiteSpace(dockedStation) ? "bridge" : "bay";
                    return true;
                }
                if (_boundTradeState != null &&
                    !string.IsNullOrEmpty(_boundTradeState.ShipHullId) &&
                    !IsMiningOreStowed(mining))
                {
                    targetCompartment = "bay";
                    return true;
                }
                targetCompartment = "bridge";
                return true;
            }
            if (active != null && TryGetDestinationPortForQuest(active, out _))
            {
                targetCompartment = "bridge";
                return true;
            }
            if (active == null && TryGetNextGuidedOffer(out var nextOffer))
            {
                string nextPort = InferStationPortFromRoomEntry(nextOffer.GiverRoomEntry);
                if (!string.IsNullOrWhiteSpace(dockedStation) &&
                    !string.IsNullOrEmpty(nextPort) &&
                    string.Equals(nextPort, dockedStation.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    targetCompartment = "airlock";
                    return true;
                }
                if (!string.IsNullOrWhiteSpace(dockedStation) &&
                    _boundTradeState != null &&
                    !string.IsNullOrEmpty(_boundTradeState.ShipHullId) &&
                    TryGetOriginPortRestockNeed(null, out _, dockedStation.Trim()))
                {
                    targetCompartment = "airlock";
                    return true;
                }
                targetCompartment = "bridge";
                return true;
            }
            return false;
        }
        public string PinnedCategory { get; private set; } = string.Empty;
        public string PinnedTitle { get; private set; } = string.Empty;
        public string PinnedDetail { get; private set; } = string.Empty;

        /// <param name="panels">The side panels of the HUD. A journal that stands alone gets a set of its own.</param>
        /// <param name="whyNot">Why nothing can be sent now, or null.</param>
        internal void BuildUi(Transform hudRoot, Font sharedFont, TacSimSidePanels panels = null, Func<string> whyNot = null)
        {
            _font = sharedFont != null ? sharedFont : TacSimFonts.Base;
            Panels = panels ?? new TacSimSidePanels();
            _whyNot = whyNot;

            BuildPinnedTrackerCard(hudRoot);
            BuildJournalModal(hudRoot);
            BuildNpcQuestDialogModal(hudRoot);
        }

        /// <summary>A `tacsim.marks` frame: the marks over the people in one room.</summary>
        public void ApplyMarks(string roomId, IReadOnlyList<MushNpcQuestMarker> marks)
        {
            _marksRoomId = roomId ?? string.Empty;
            _marks = marks ?? Array.Empty<MushNpcQuestMarker>();
            ShowMarks();
            SyncStructuredTrackerCard();
            OnQuestsPanelUpdated?.Invoke();
        }

        /// <param name="roomEntry">Its entry in the pack, as the steps of a quest name it.</param>
        public void ObserveRoom(string roomId, string roomEntry = null)
        {
            _shownRoomId = roomId ?? string.Empty;
            _shownRoomEntry = roomEntry ?? string.Empty;
            ShowMarks();
            // How far the room of the quest is, and which desk is here, are another now.
            SyncStructuredTrackerCard();
        }

        /// <summary>
        /// The marks of the last frame while its room is on screen, and none otherwise. The server does not send them
        /// again after a look at another room.
        /// </summary>
        private void ShowMarks() =>
            RoomMarkers = _shownRoomId == null || _shownRoomId == _marksRoomId ? _marks : Array.Empty<MushNpcQuestMarker>();

        private static bool IsOfTour(string category, string key) =>
            string.Equals(category, "guided", StringComparison.OrdinalIgnoreCase) || GuidedStepNumber(key) > 0;

        /// <summary>
        /// No step of the tour is under way, and the next one is offered here or further off. It comes before an optional quest that
        /// is open, unless the player picked that one.
        /// </summary>
        private bool _tourStepWaits;
        private bool _trackedByHand;
        /// <summary>On a landing pad there is only the work of the quest that brought her there.</summary>
        private bool TourLeads => _tourStepWaits && (_boundTradeState == null || !_boundTradeState.IsOnPad);
        private bool HasOtherToTrack => LatestPanel != null && LatestPanel.Active.Count + (_tourStepWaits ? 1 : 0) > 1;

        /// <summary>The player picked this quest, or with an empty key none.</summary>
        private void TrackByHand(string questKey)
        {
            TrackedQuestKey = questKey ?? string.Empty;
            _trackedByHand = TrackedQuestKey.Length > 0;
        }

        private static string PickDefaultTrackedKey(List<MushActiveQuest> active) =>
            (active.Find(quest => IsOfTour(quest.Category, quest.Key)) ?? active.FirstOrDefault())?.Key ?? string.Empty;

        /// <summary>The quest that the tracker, the way and the gold buttons go by. Null while the next step of the tour waits.</summary>
        public MushActiveQuest GetTrackedActiveQuest()
        {
            if (LatestPanel == null) return null;
            var found = FindActiveByKey(TrackedQuestKey);
            return found != null || TourLeads ? found : FindActiveByKey(PickDefaultTrackedKey(LatestPanel.Active));
        }

        /// <summary>
        /// Finds the highest-priority non-tracked active quest that can be turned in right here
        /// in the current room (`CanFinishNow && !string.IsNullOrEmpty(FinishCmd)`), excluding any
        /// post-mine quest still awaiting surface rig recovery.
        /// </summary>
        public MushActiveQuest FindSecondaryReadyTurnInQuest()
        {
            if (LatestPanel == null) return null;
            var tracked = GetTrackedActiveQuest();
            string trackedKey = tracked?.Key ?? string.Empty;
            for (int i = 0; i < LatestPanel.Active.Count; i++)
            {
                var q = LatestPanel.Active[i];
                if (q == null || string.Equals(q.Key, trackedKey, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (q.CanFinishNow && !string.IsNullOrEmpty(q.FinishCmd) && !IsQuestRigRecoveryRequired(q))
                    return q;
            }
            return null;
        }

        private static readonly (string slug, string[] patterns)[] KnownTradeCommodities =
        {
            ("industrial_parts", new[] { "industrial_parts", "industrial parts" }),
            ("carbon_ore", new[] { "carbon_ore", "carbon ore" }),
            ("structural_alloys", new[] { "structural_alloys", "structural alloys" }),
            ("rare_earths", new[] { "rare_earths", "rare earths" }),
            ("water_ice", new[] { "water_ice", "water ice" }),
            ("provisions", new[] { "provisions" }),
            ("propellant", new[] { "propellant" }),
            ("volatiles", new[] { "volatiles" }),
            ("silicates", new[] { "silicates" }),
            ("metals", new[] { "metals" }),
        };

        public List<QuestTradeNeed> GetActiveTradeNeeds()
        {
            var result = new List<QuestTradeNeed>(4);
            if (LatestPanel == null || LatestPanel.Active.Count == 0) return result;

            var ordered = new List<MushActiveQuest>(LatestPanel.Active.Count);
            var tracked = GetTrackedActiveQuest();
            // The next step of the tour has no use for what an optional quest buys.
            if (tracked == null) return result;
            ordered.Add(tracked);
            for (int i = 0; i < LatestPanel.Active.Count; i++)
            {
                if (LatestPanel.Active[i] != tracked)
                    ordered.Add(LatestPanel.Active[i]);
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int qIdx = 0; qIdx < ordered.Count; qIdx++)
            {
                var q = ordered[qIdx];
                foreach (var cp in StepsToTradeFor(q))
                {
                    if (!TryExtractTradeNeedFromCheckpoint(q.Title, cp, out var extracted))
                        continue;
                    string key = $"{extracted.CommoditySlug}|{(extracted.WantsBuy ? 1 : 0)}|{(extracted.WantsSell ? 1 : 0)}";
                    if (seen.Add(key))
                        result.Add(extracted);
                }
                if (result.Count > 0)
                    return result;
            }
            return result;
        }

        /// <summary>
        /// Extracts the next active trade commodity need (commodity slug, target lot quantity, buy/sell side)
        /// from the tracked (or first matching) active quest so the Visual Commodity Exchange can highlight
        /// matching listings and provide a 1-click "SET QUEST QTY" button.
        /// </summary>
        public bool TryGetActiveTradeNeed(out QuestTradeNeed need)
        {
            var list = GetActiveTradeNeeds();
            if (list.Count > 0)
            {
                need = list[0];
                return true;
            }
            need = default;
            return false;
        }

        /// <summary>
        /// Contextually resolves the most relevant Exchange trade need for live ship stowage and venue listings:
        /// - Advances past buy-only items already satisfied in live stowage and prefers an unsatisfied
        ///   item actually listed on the current venue's book.
        /// - Narrows dual buy+sell delivery runs to SELL-only once required cargo is loaded.
        /// </summary>
        /// <param name="shop">A good that this shop of the port trades goes before the others.</param>
        public bool TryResolveContextualTradeNeed(TacSimTradeAndShipState trade, out QuestTradeNeed need, out List<QuestTradeNeed> allNeeds, string shop = null)
        {
            allNeeds = GetActiveTradeNeeds();
            need = default;
            if (allNeeds.Count == 0) return false;

            var pool = new List<QuestTradeNeed>(allNeeds.Count);
            for (int i = 0; i < allNeeds.Count; i++)
            {
                var n = allNeeds[i];
                bool buySatisfied = trade != null &&
                                    n.WantsBuy &&
                                    !n.WantsSell &&
                                    n.StillNeeded(trade) == 0;
                if (!buySatisfied)
                    pool.Add(n);
            }
            if (pool.Count == 0)
                pool.AddRange(allNeeds);

            QuestTradeNeed picked = pool[0];
            if (trade != null && trade.Listings.Count > 0)
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    bool onBook = false;
                    for (int j = 0; j < trade.Listings.Count; j++)
                    {
                        if (pool[i].MatchesListing(trade.Listings[j], trade))
                        {
                            onBook = true;
                            break;
                        }
                    }
                    if (onBook)
                    {
                        picked = pool[i];
                        break;
                    }
                }
                int ofShop = shop == null ? -1 : pool.FindIndex(one => trade.Listings.Exists(row => row.Shop == shop && one.MatchesListing(row, trade)));
                if (ofShop >= 0) picked = pool[ofShop];
            }

            if (trade != null &&
                picked.WantsBuy &&
                picked.WantsSell &&
                picked.Aboard(trade) >= Mathf.Max(1, picked.TargetQuantity))
            {
                picked = new QuestTradeNeed(
                    picked.QuestTitle,
                    picked.CheckpointTitle,
                    picked.CommoditySlug,
                    picked.TargetQuantity,
                    wantsBuy: false,
                    wantsSell: true,
                    roomEntry: picked.RoomEntry,
                    roomName: picked.RoomName,
                    step: picked.Step);
            }

            need = picked;
            return true;
        }

        private static bool TryExtractTradeNeedFromCheckpoint(string questTitle, MushQuestCheckpoint cp, out QuestTradeNeed need)
        {
            need = default;
            if (cp == null) return false;
            if (cp.Objective != null)
            {
                bool hauls = cp.Objective.Kind == "trade";
                bool buys = (hauls && cp.Progress?.Stage != "sell") || cp.Objective.Kind == "market_purchase";
                bool sells = hauls || cp.Objective.Kind == "market_sale";
                if (!buys && !sells) return false;
                // Of a sale that the server counts only the rest is wanted, and nothing while the payment for that is on its way.
                int wanted = buys ? cp.Objective.Quantity : cp.Progress?.Left ?? cp.Objective.Quantity;
                if (wanted == 0) return false;
                need = new QuestTradeNeed(questTitle, cp.Title, cp.Objective.Commodity, wanted, buys, sells, cp.RoomEntry, cp.RoomName, cp);
                return true;
            }
            string idLow = (cp.Id ?? string.Empty).ToLowerInvariant();
            string titleLow = (cp.Title ?? string.Empty).ToLowerInvariant();
            string instrLow = (cp.Instructions ?? string.Empty).ToLowerInvariant();
            string primary = $"{idLow} {titleLow}";

            // Do not treat surface mining extraction checkpoints ("Mine 1t carbon_ore") as exchange trade rows
            if (idLow.StartsWith("mine_", StringComparison.Ordinal) ||
                idLow.StartsWith("scan_", StringComparison.Ordinal) ||
                idLow.StartsWith("sound_", StringComparison.Ordinal) ||
                titleLow.StartsWith("mine ", StringComparison.Ordinal))
            {
                return false;
            }

            string matchedSlug = null;
            for (int i = 0; i < KnownTradeCommodities.Length; i++)
            {
                var patterns = KnownTradeCommodities[i].patterns;
                for (int p = 0; p < patterns.Length; p++)
                {
                    if (primary.Contains(patterns[p], StringComparison.Ordinal))
                    {
                        matchedSlug = KnownTradeCommodities[i].slug;
                        break;
                    }
                }
                if (matchedSlug != null) break;
            }
            if (matchedSlug == null)
            {
                for (int i = 0; i < KnownTradeCommodities.Length; i++)
                {
                    var patterns = KnownTradeCommodities[i].patterns;
                    for (int p = 0; p < patterns.Length; p++)
                    {
                        if (instrLow.Contains(patterns[p], StringComparison.Ordinal))
                        {
                            matchedSlug = KnownTradeCommodities[i].slug;
                            break;
                        }
                    }
                    if (matchedSlug != null) break;
                }
            }
            if (string.IsNullOrEmpty(matchedSlug)) return false;

            bool wantsBuy = idLow.StartsWith("buy_", StringComparison.Ordinal) ||
                            idLow.StartsWith("deliver_", StringComparison.Ordinal) ||
                            idLow.StartsWith("return_", StringComparison.Ordinal) ||
                            titleLow.Contains("buy ", StringComparison.Ordinal) ||
                            titleLow.Contains("haul ", StringComparison.Ordinal) ||
                            instrLow.Contains("buy ", StringComparison.Ordinal);
            bool wantsSell = idLow.StartsWith("sell_", StringComparison.Ordinal) ||
                             idLow.StartsWith("deliver_", StringComparison.Ordinal) ||
                             idLow.StartsWith("return_", StringComparison.Ordinal) ||
                             titleLow.Contains("sell ", StringComparison.Ordinal) ||
                             titleLow.Contains("deliver ", StringComparison.Ordinal) ||
                             titleLow.Contains("haul ", StringComparison.Ordinal) ||
                             instrLow.Contains("+market/sell", StringComparison.Ordinal);

            if (!wantsBuy && !wantsSell) return false;

            int qty = ExtractLeadingPositiveInt(cp.Title);
            if (qty <= 0) qty = ExtractLeadingPositiveInt(cp.Instructions);
            if (qty <= 0) qty = 1;

            need = new QuestTradeNeed(questTitle, cp.Title, matchedSlug, qty, wantsBuy, wantsSell, cp.RoomEntry, cp.RoomName, cp);
            return true;
        }

        private static int ExtractLeadingPositiveInt(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (!char.IsDigit(text[i])) continue;
                int val = 0;
                int j = i;
                while (j < text.Length && char.IsDigit(text[j]) && val < 10000)
                {
                    val = val * 10 + (text[j] - '0');
                    j++;
                }
                if (val > 0) return val;
            }
            return 0;
        }

        /// <summary>
        /// Extracts live Scan / Sound / Mine checkpoint progress for any active surface prospecting quest
        /// so the Surface Quarry HUD and Planetary Ground Chart can render a guided mining checklist.
        /// </summary>
        public bool TryGetActiveSurfaceMiningStatus(out QuestSurfaceMiningStatus status)
        {
            status = default;
            if (LatestPanel == null || LatestPanel.Active.Count == 0) return false;

            var ordered = new List<MushActiveQuest>(LatestPanel.Active.Count);
            var tracked = GetTrackedActiveQuest();
            if (tracked != null) ordered.Add(tracked);
            for (int i = 0; i < LatestPanel.Active.Count; i++)
            {
                if (LatestPanel.Active[i] != tracked)
                    ordered.Add(LatestPanel.Active[i]);
            }

            for (int qIdx = 0; qIdx < ordered.Count; qIdx++)
            {
                if (TryGetSurfaceMiningStatusForQuest(ordered[qIdx], out status))
                    return true;
            }
            return false;
        }

        public static bool TryGetSurfaceMiningStatusForQuest(MushActiveQuest q, out QuestSurfaceMiningStatus status)
        {
            status = default;
            if (q == null) return false;
            bool hasScan = false, scanDone = false;
            bool hasSound = false, soundDone = false;
            bool hasMine = false, mineDone = false;
            string oreSlug = string.Empty;

            for (int cIdx = 0; cIdx < q.Checkpoints.Count; cIdx++)
            {
                var cp = q.Checkpoints[cIdx];
                string idLow = (cp.Id ?? string.Empty).ToLowerInvariant();
                string textLow = $"{idLow} {(cp.Title ?? string.Empty).ToLowerInvariant()} {(cp.Instructions ?? string.Empty).ToLowerInvariant()}";
                bool done = cp.Checked || cp.LiveReady;

                if (cp.Objective != null)
                {
                    bool survey = cp.Objective.Kind == "survey";
                    if (survey && cp.Objective.Mode == "scan") (hasScan, scanDone) = (true, done);
                    else if (survey && cp.Objective.Mode == "sound") (hasSound, soundDone) = (true, done);
                    else if (cp.Objective.Kind == "surface_mine") (hasMine, mineDone, oreSlug) = (true, done, cp.Objective.Commodity);
                }
                else if (idLow.Contains("scan", StringComparison.Ordinal) || textLow.Contains("surface scan", StringComparison.Ordinal) || textLow.Contains("scan go", StringComparison.Ordinal))
                {
                    hasScan = true;
                    scanDone = done;
                }
                else if (idLow.Contains("sound", StringComparison.Ordinal) || textLow.Contains("sound a detected", StringComparison.Ordinal) || textLow.Contains("sound go", StringComparison.Ordinal))
                {
                    hasSound = true;
                    soundDone = done;
                }
                else if (idLow.StartsWith("mine_", StringComparison.Ordinal) || textLow.Contains("mine at least", StringComparison.Ordinal) || textLow.Contains("mine go", StringComparison.Ordinal))
                {
                    hasMine = true;
                    mineDone = done;
                    if (textLow.Contains("carbon_ore", StringComparison.Ordinal) || textLow.Contains("carbon ore", StringComparison.Ordinal))
                        oreSlug = "carbon_ore";
                    else if (textLow.Contains("rare_earths", StringComparison.Ordinal) || textLow.Contains("rare earths", StringComparison.Ordinal))
                        oreSlug = "rare_earths";
                    else if (textLow.Contains("volatiles", StringComparison.Ordinal) || textLow.Contains("water_ice", StringComparison.Ordinal))
                        oreSlug = "volatiles";
                    else if (textLow.Contains("metals", StringComparison.Ordinal))
                        oreSlug = "metals";
                }
            }

            if (hasScan || hasSound || hasMine)
            {
                if (string.IsNullOrEmpty(oreSlug)) oreSlug = "carbon_ore";
                string family = oreSlug == "carbon_ore" ? "carbon"
                              : oreSlug == "rare_earths" ? "strategic"
                              : oreSlug == "metals" ? "metals"
                              : "volatiles";
                status = new QuestSurfaceMiningStatus(
                    q.Title,
                    oreSlug,
                    family,
                    hasScan,
                    scanDone,
                    hasSound,
                    soundDone,
                    hasMine,
                    mineDone,
                    q.NextStep,
                    mineDone && !q.CanFinishNow && !(q.CanCheckNow && q.TurnInHere) && q.RigOut,
                    MiningSiteOf(q));
                return true;
            }
            return false;
        }

        private static readonly (string portId, string portLabel, string[] patterns)[] KnownDestinations =
        {
            ("stickney", "Stickney Yards", new[] { "+ship/plan stickney", "+ship/order depart stickney", "stickney yards", "stickney" }),
            ("ceres", "Ceres Freeport", new[] { "+ship/plan ceres", "+ship/order depart ceres", "ceres freeport", "back to ceres", "return to ceres" }),
            ("luna", "Aitken Highport", new[] { "+ship/plan luna", "+ship/order depart luna", "aitken highport" }),
            ("deimos", "Voltaire Anchorage", new[] { "+ship/plan deimos", "+ship/order depart deimos", "voltaire anchorage" }),
            ("titan", "Ligeia Terminal", new[] { "+ship/plan titan", "+ship/order depart titan", "ligeia terminal" }),
            ("isidis", "Isidis Concession", new[] { "+ship/plan isidis", "+ship/order depart isidis", "isidis concession" }),
            ("commons", "Freeport Commons", new[] { "+ship/plan commons", "freeport commons" }),
            ("ahuna", "Ahuna Flank", new[] { "+ship/plan ahuna", "ahuna flank" }),
            ("occator", "Occator Rim", new[] { "+ship/plan occator", "occator rim" }),
            ("kerwan", "Kerwan Floor", new[] { "+ship/plan kerwan", "kerwan floor" }),
            ("juling", "Juling Shadow", new[] { "+ship/plan juling", "juling shadow" }),
            ("urvara", "Urvara Reach", new[] { "+ship/plan urvara", "urvara reach" }),
            ("rheasilvia", "Rheasilvia Commons", new[] { "+ship/plan rheasilvia", "rheasilvia commons" }),
        };

        /// <summary>
        /// Extracts an active quest's corridor destination port (for Solar Orrery &amp; Sailing Plan guidance).
        /// </summary>
        public bool TryGetActiveDestinationPort(out QuestDestinationHint hint)
        {
            hint = default;
            if (LatestPanel == null || LatestPanel.Active.Count == 0) return false;

            var ordered = new List<MushActiveQuest>(LatestPanel.Active.Count);
            var tracked = GetTrackedActiveQuest();
            // The next step of the tour is not where an optional quest goes.
            if (tracked == null) return false;
            ordered.Add(tracked);
            for (int i = 0; i < LatestPanel.Active.Count; i++)
            {
                if (LatestPanel.Active[i] != tracked)
                    ordered.Add(LatestPanel.Active[i]);
            }

            for (int qIdx = 0; qIdx < ordered.Count; qIdx++)
            {
                if (TryGetDestinationPortForQuest(ordered[qIdx], out hint))
                    return true;
            }
            return false;
        }

        /// <summary>The port where the goods of the next step are to be bought first, when the ship lies at another one and has none to sell there.</summary>
        private bool TryGetPortToBuyAt(MushActiveQuest q, out string port)
        {
            var next = NextStepOf(q);
            port = next?.Objective?.Origin;
            return TryExtractTradeNeedFromCheckpoint(string.Empty, next, out var need) && need.IsBoughtElsewhere(_boundTradeState) && !SellsHere(next, need);
        }

        private bool TryGetDestinationPortForQuest(MushActiveQuest q, out QuestDestinationHint hint)
        {
            hint = default;
            if (q == null) return false;
            bool surveys = TryGetSurfaceMiningStatusForQuest(q, out var mining);
            bool mines = surveys && mining.HasMineStep;
            string site = surveys && !mining.MineDone && NextStepOf(q) != null ? mining.Site : string.Empty;
            // On her way and on the pad there is nowhere to sail: the ore is where she is, or where she is bound.
            if (site.Length > 0 && _boundTradeState != null &&
                (_boundTradeState.IsOnPad || _boundTradeState.IsAwayOrCleared ||
                 IsSurfaceLandingPadPort(_boundTradeState.ActiveVenue.Length > 0 ? _boundTradeState.ActiveVenue : _boundTradeState.AboardDockedPortHint)))
                return false;
            if (mines && site.Length > 0)
            {
                hint = new QuestDestinationHint(q.Title, site, TacSimReference.PortName(site));
                return true;
            }
            // The text of such a step also names where its goods can come from, so its port is the server's.
            var next = NextStepOf(q)?.Objective;
            string market = next?.Kind == TacSimQuestProgress.WorksStep ? next.Market : next?.Kind == "market_sale" ? next.SalePort : TryGetPortToBuyAt(q, out string origin) ? origin : string.Empty;
            var port = Array.Find(KnownDestinations, known => known.portId == market);
            if (port.portId != null)
            {
                hint = new QuestDestinationHint(q.Title, port.portId, port.portLabel);
                return true;
            }
            string[] cmdPrefixes = { "+ship/plan ", "+ship/order depart ", "+ship/undock " };
            bool hasPendingCp = false;
            // An introduction names ports that nobody has to sail to. Only the rig's site is named there alone.
            string introduction = surveys ? q.Introduction : string.Empty;
            for (int cIdx = mines ? q.Checkpoints.Count : 0; cIdx < q.Checkpoints.Count; cIdx++)
            {
                var cp = q.Checkpoints[cIdx];
                if (cp.Checked || cp.LiveReady) continue;
                hasPendingCp = true;

                string combined = $"{cp.Instructions} {cp.Title} {q.NextStep} {introduction}".ToLowerInvariant();
                for (int pIdx = 0; pIdx < cmdPrefixes.Length; pIdx++)
                {
                    int pos = combined.IndexOf(cmdPrefixes[pIdx], StringComparison.Ordinal);
                    if (pos < 0) continue;
                    int start = pos + cmdPrefixes[pIdx].Length;
                    int end = start;
                    while (end < combined.Length && (char.IsLetterOrDigit(combined[end]) || combined[end] == '_'))
                        end++;
                    if (end > start)
                    {
                        string word = combined.Substring(start, end - start);
                        for (int d = 0; d < KnownDestinations.Length; d++)
                        {
                            if (string.Equals(KnownDestinations[d].portId, word, StringComparison.OrdinalIgnoreCase))
                            {
                                hint = new QuestDestinationHint(q.Title, KnownDestinations[d].portId, KnownDestinations[d].portLabel);
                                return true;
                            }
                        }
                    }
                }

                for (int d = 0; d < KnownDestinations.Length; d++)
                {
                    var pats = KnownDestinations[d].patterns;
                    for (int k = 0; k < pats.Length; k++)
                    {
                        if (combined.Contains(pats[k], StringComparison.Ordinal))
                        {
                            hint = new QuestDestinationHint(q.Title, KnownDestinations[d].portId, KnownDestinations[d].portLabel);
                            return true;
                        }
                    }
                }
            }

            if (site.Length > 0)
            {
                hint = new QuestDestinationHint(q.Title, site, TacSimReference.PortName(site));
                return true;
            }

            // Once all objectives are satisfied (e.g. the ore is mined, on a surface landing pad),
            // fall back to the turn-in room's station port so the Space HUD, Solar Orrery, and
            // Sailing Plan guide the pilot home unless they are already at the turn-in room.
            if (!q.CanFinishNow && !q.TurnInHere && (q.ReadyToFinish || (!hasPendingCp && q.Checkpoints.Count > 0)))
            {
                string roomEntry = q.NextRoomEntry;
                if (string.IsNullOrEmpty(roomEntry))
                {
                    for (int cIdx = q.Checkpoints.Count - 1; cIdx >= 0; cIdx--)
                    {
                        if (!string.IsNullOrEmpty(q.Checkpoints[cIdx].RoomEntry))
                        {
                            roomEntry = q.Checkpoints[cIdx].RoomEntry;
                            break;
                        }
                    }
                }
                string turnInPort = InferStationPortFromRoomEntry(roomEntry);
                if (!string.IsNullOrEmpty(turnInPort))
                {
                    for (int d = 0; d < KnownDestinations.Length; d++)
                    {
                        if (string.Equals(KnownDestinations[d].portId, turnInPort, StringComparison.OrdinalIgnoreCase))
                        {
                            hint = new QuestDestinationHint(q.Title, KnownDestinations[d].portId, KnownDestinations[d].portLabel);
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Resolves a corridor destination hint for the between-steps Next Guided Offer when the
        /// pilot is viewing the Solar System Map from a different station/body than the next giver's port.
        /// </summary>
        public bool TryGetNextGuidedOfferDestination(string currentPortOrBody, out QuestDestinationHint hint)
        {
            hint = default;
            if (!TryGetNextGuidedOffer(out var next))
                return false;
            string portSlug = InferStationPortFromRoomEntry(next.GiverRoomEntry);
            if (string.IsNullOrEmpty(portSlug))
                return false;
            for (int d = 0; d < KnownDestinations.Length; d++)
            {
                if (!string.Equals(KnownDestinations[d].portId, portSlug, StringComparison.OrdinalIgnoreCase))
                    continue;
                string pid = KnownDestinations[d].portId;
                string plabel = KnownDestinations[d].portLabel;
                if (!string.IsNullOrWhiteSpace(currentPortOrBody))
                {
                    string curLow = currentPortOrBody.Trim().ToLowerInvariant();
                    string lblLow = plabel.ToLowerInvariant();
                    if (curLow == pid || curLow.Contains(pid, StringComparison.Ordinal) || curLow.Contains(lblLow, StringComparison.Ordinal))
                        return false;
                }
                hint = new QuestDestinationHint(
                    $"Next Guided ({StepOf(next.Step)}): {next.ShortLabel} — {next.GiverLabel}",
                    pid,
                    plabel);
                return true;
            }
            return false;
        }

        public bool TryGetRefitHoldClearingRoom(MushActiveQuest active, out string roomEntry)
        {
            roomEntry = string.Empty;
            if (active == null || active.ReadyToFinish || active.CanFinishNow) return false;
            if (_boundTradeState == null || string.IsNullOrEmpty(_boundTradeState.ShipHullId)) return false;
            if (!TryGetSuggestedCommand(active, out _, out string sugCmd) ||
                !sugCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            bool hasCargoLots = false;
            for (int i = 0; i < _boundTradeState.CargoLots.Count; i++)
            {
                if (_boundTradeState.CargoLots[i] != null && _boundTradeState.CargoLots[i].Quantity > 0)
                {
                    hasCargoLots = true;
                    break;
                }
            }
            if (_boundTradeState.HoldMassTonnes > 0 || hasCargoLots)
            {
                roomEntry = "room.c07_exchange";
                return true;
            }
            return false;
        }

        public static bool IsSurfaceLandingPadPort(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string low = raw.Trim().ToLowerInvariant();
            return low.IndexOf("commons", StringComparison.Ordinal) >= 0
                || low.IndexOf("ahuna", StringComparison.Ordinal) >= 0
                || low.IndexOf("occator", StringComparison.Ordinal) >= 0
                || low.IndexOf("kerwan", StringComparison.Ordinal) >= 0
                || low.IndexOf("juling", StringComparison.Ordinal) >= 0
                || low.IndexOf("urvara", StringComparison.Ordinal) >= 0
                || low.IndexOf("rheasilvia", StringComparison.Ordinal) >= 0
                || low.IndexOf("flank", StringComparison.Ordinal) >= 0
                || low.IndexOf("rim", StringComparison.Ordinal) >= 0;
        }

        private static string NormalizeOriginRestockPort(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw) || IsSurfaceLandingPadPort(raw)) return string.Empty;
            string low = raw.Trim().ToLowerInvariant();
            if (low.IndexOf("stickney", StringComparison.Ordinal) >= 0 || string.Equals(low, "phobos", StringComparison.Ordinal))
                return "stickney";
            if (low.IndexOf("ceres", StringComparison.Ordinal) >= 0 || low.IndexOf("freeport", StringComparison.Ordinal) >= 0)
                return "ceres";
            return string.Empty;
        }

        /// <summary>
        /// When the tracked cross-port quest (a haul, once its required cargo is stowed) is at an
        /// origin port with empty provisions or propellant, resolves the canonical local restock desk (`room.c08_chandlery` / `room.c07_exchange`
        /// at Ceres, `room.p09_commissary` / `room.p08_exchange` at Stickney). Never fires at the destination port.
        /// </summary>
        public bool TryGetNextGuidedOfferPreflightSummary(
            string currentPortOrBody,
            out string summary,
            out bool stocked)
        {
            summary = string.Empty;
            stocked = false;
            if (ActiveQuestCount > 0 ||
                _boundTradeState == null ||
                string.IsNullOrEmpty(_boundTradeState.ShipHullId))
            {
                return false;
            }
            string curPort = !string.IsNullOrWhiteSpace(currentPortOrBody)
                ? currentPortOrBody
                : (!string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                    ? _boundTradeState.ActiveVenue
                    : _boundTradeState.AboardDockedPortHint);
            if (!TryGetNextGuidedOfferDestination(curPort, out var dest) || string.IsNullOrEmpty(dest.PortLabel))
                return false;

            var passage = _boundTradeState.Passages.To(dest.PortId);
            stocked = IsStocked(passage);
            QuestTradeNeed restockNeed = default;
            if (!stocked) TryGetOriginPortRestockNeed(null, out restockNeed, curPort);
            summary = DepartureLine(passage, string.Empty, dest.PortLabel, dest.PortId, restockNeed);
            return true;
        }

        /// <summary>Whether nothing is known to be missing. Whether she can leave is the server's to say.</summary>
        private bool IsStocked(TacSimPassage passage) =>
            (passage.TankShortT ?? (_boundTradeState.TankTonnes > 0 ? 0 : 1)) == 0 && (passage.StoresShortDays ?? (_boundTradeState.StoresCrewDays > 0 ? 0 : 1)) == 0;

        /// <summary>
        /// What a card says of a departure: the server's verdict for the ship as she is, what the voyage takes with what is short,
        /// and why she cannot leave. Plain text.
        /// </summary>
        private string DepartureLine(TacSimPassage passage, string cargo, string destLabel, string destPortId, QuestTradeNeed restock)
        {
            string desk = string.IsNullOrEmpty(restock.RoomName) ? string.Empty
                : !string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint) ? $"Step ashore (+ship/leave) → {restock.RoomName}"
                : $"Restock {restock.CommoditySlug} at {restock.RoomName}";
            return DepartureLine(_boundTradeState, passage, cargo, destLabel, destPortId, desk);
        }

        private static string DepartureLine(TacSimTradeAndShipState trade, TacSimPassage passage, string cargo, string destLabel, string destPortId, string desk)
        {
            string supplies = passage.Supplies.Length > 0
                ? passage.Supplies
                : $"Fuel {Mathf.Max(0, trade.TankTonnes)} t · Provisions {Mathf.Max(0, trade.StoresCrewDays)} d";
            // She may be bound for another port than this card is about, so the card names only hers.
            if (trade.HasPassage) return $"{passage.Tag} {supplies} · {passage.Why}";
            string rig = trade.RigWarning(destPortId);
            var parts = new List<string> { cargo.Length > 0 ? $"{CargoMissing} {QuestSailingPreflightReadiness.MissingWords(cargo, passage)} → {destLabel}" : $"{passage.Tag} {supplies} → {destLabel}" };
            if (passage.Time.Length > 0) parts.Add(passage.Time);
            if (trade.TryEstimateDestinationCargoPayout(destPortId, out var payout)) parts.Add($"Cargo ~{payout.EstimatedGrossMinor / 100}cr");
            if (desk.Length > 0) parts.Add(desk);
            return string.Join(" · ", parts) + (passage.Why.Length > 0 ? $" {passage.Why}" : string.Empty) + (rig.Length > 0 ? $" {rig}" : string.Empty);
        }

        /// <summary>The same of the voyage to <paramref name="port"/>, or nothing without a port. Plain text.</summary>
        internal static string DepartureLine(TacSimTradeAndShipState trade, string port, TacSimPassage passage = null)
        {
            if (string.IsNullOrEmpty(port)) return string.Empty;
            passage ??= trade.Passages.To(port);
            string name = passage.ToName.Length > 0 ? passage.ToName : TacSimTradeAndShipState.FormatArrivalPortDisplayName(port);
            return DepartureLine(trade, passage, string.Empty, name, port, string.Empty);
        }

        /// <summary>The same in its color. Rich text.</summary>
        internal static string DepartureMarkup(TacSimTradeAndShipState trade, string port, TacSimPassage passage = null)
        {
            string line = DepartureLine(trade, port, passage);
            if (line.Length == 0) return string.Empty;
            return $"<color={PreflightColorHex(line)}>{MushProtocol.EscapeUnityRichText(line)}</color>";
        }

        public bool TryGetOriginPortRestockNeed(
            MushActiveQuest active,
            out QuestTradeNeed restockNeed,
            string currentPortOverride = null)
        {
            restockNeed = default;
            if (_boundTradeState == null || string.IsNullOrEmpty(_boundTradeState.ShipHullId) || IsAboardAshoreBlocked) return false;

            string rawPort = !string.IsNullOrWhiteSpace(currentPortOverride)
                ? currentPortOverride
                : (!string.IsNullOrWhiteSpace(_boundTradeState.ActiveVenue)
                    ? _boundTradeState.ActiveVenue
                    : _boundTradeState.AboardDockedPortHint);
            string portSlug = NormalizeOriginRestockPort(rawPort);
            if (string.IsNullOrEmpty(portSlug)) return false;

            bool isStickney = string.Equals(portSlug, "stickney", StringComparison.Ordinal);

            if (active == null)
            {
                if (GetTrackedActiveQuest() != null || !TryGetNextGuidedOfferDestination(portSlug, out var nextDest))
                    return false;
                // What the voyage is short of is bought first.
                var offered = _boundTradeState.Passages.To(nextDest.PortId);
                if (_boundTradeState.StoresCrewDays <= 0 || offered.StoresShortDays > 0)
                {
                    restockNeed = new QuestTradeNeed(
                        nextDest.QuestTitle,
                        "Stock provisions before undocking",
                        "provisions",
                        Mathf.Max(10, offered.StoresNeededDays ?? 0),
                        wantsBuy: true,
                        wantsSell: false,
                        roomEntry: isStickney ? "room.p09_commissary" : "room.c08_chandlery",
                        roomName: isStickney ? "Yard Commissary" : "Co-op Chandlery");
                    return true;
                }
                if (_boundTradeState.TankTonnes <= 0 || offered.TankShortT > 0)
                {
                    restockNeed = new QuestTradeNeed(
                        nextDest.QuestTitle,
                        "Stock propellant before undocking",
                        "propellant",
                        Mathf.Max(5, _boundTradeState.FuelForVoyage(offered) ?? 0),
                        wantsBuy: true,
                        wantsSell: false,
                        roomEntry: isStickney ? "room.p08_exchange" : "room.c07_exchange",
                        roomName: isStickney ? "Materials Exchange" : "Exchange Hall");
                    return true;
                }
                return false;
            }

            if (active.ReadyToFinish || active.CanFinishNow) return false;
            bool isPreMineExpedition = TryGetSurfaceMiningStatusForQuest(active, out var miningStatus);
            if (isPreMineExpedition && miningStatus.MineDone) return false;

            string bound = TryGetDestinationPortForQuest(active, out var dest) ? dest.PortId : string.Empty;
            if (string.IsNullOrEmpty(bound) || string.Equals(bound, portSlug, StringComparison.OrdinalIgnoreCase)) return false;

            // Require any non-consumable trade cargo (metals, industrial_parts, carbon_ore) to be loaded first.
            foreach (var cp in StepsToTradeFor(active))
            {
                if (TryExtractTradeNeedFromCheckpoint(active.Title, cp, out var need) &&
                    !string.Equals(need.CommoditySlug, "propellant", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(need.CommoditySlug, "provisions", StringComparison.OrdinalIgnoreCase))
                {
                    if (need.Aboard(_boundTradeState) < Mathf.Max(1, need.TargetQuantity) && !need.IsBoughtElsewhere(_boundTradeState))
                        return false;
                    break;
                }
            }

            var passage = _boundTradeState.Passages.To(bound);
            if (_boundTradeState.StoresCrewDays <= 0 || passage.StoresShortDays > 0)
            {
                restockNeed = new QuestTradeNeed(
                    active.Title,
                    "Stock provisions before undocking",
                    "provisions",
                    Mathf.Max(10, passage.StoresNeededDays ?? 0),
                    wantsBuy: true,
                    wantsSell: false,
                    roomEntry: isStickney ? "room.p09_commissary" : "room.c08_chandlery",
                    roomName: isStickney ? "Yard Commissary" : "Co-op Chandlery");
                return true;
            }
            if (_boundTradeState.TankTonnes <= 0 || passage.TankShortT > 0)
            {
                restockNeed = new QuestTradeNeed(
                    active.Title,
                    "Stock propellant before undocking",
                    "propellant",
                    Mathf.Max(5, _boundTradeState.FuelForVoyage(passage) ?? 0),
                    wantsBuy: true,
                    wantsSell: false,
                    roomEntry: isStickney ? "room.p08_exchange" : "room.c07_exchange",
                    roomName: isStickney ? "Materials Exchange" : "Exchange Hall");
                return true;
            }
            return false;
        }

        public bool TryGetStowageObjectiveRoom(MushActiveQuest active, out string roomEntry)
        {
            if (TryGetRefitHoldClearingRoom(active, out roomEntry))
                return true;
            roomEntry = string.Empty;
            if (active == null || active.ReadyToFinish || active.CanFinishNow) return false;
            if (_boundTradeState == null || string.IsNullOrEmpty(_boundTradeState.ShipHullId)) return false;
            if (TryGetSaleHere(active, out var sale) && !string.IsNullOrEmpty(sale.RoomEntry))
            {
                roomEntry = RoomOf(sale, sale.RoomEntry);
                return true;
            }

            var needs = new List<QuestTradeNeed>(4);
            foreach (var cp in StepsToTradeFor(active))
            {
                if (TryExtractTradeNeedFromCheckpoint(active.Title, cp, out var extracted))
                    needs.Add(extracted);
            }
            // What comes first is done first: a license is no purchase, and the server names the room of the next step.
            bool allBuyOnly = needs.Count > 0 && TryExtractTradeNeedFromCheckpoint(active.Title, NextStepOf(active), out _);
            for (int i = 0; i < needs.Count; i++)
            {
                if (!needs[i].WantsBuy || needs[i].WantsSell)
                {
                    allBuyOnly = false;
                    break;
                }
            }
            if (allBuyOnly)
            {
                for (int i = 0; i < needs.Count; i++)
                {
                    if (needs[i].StillNeeded(_boundTradeState) > 0)
                    {
                        string target = needs[i].ResolveVenueRoomEntry();
                        if (!string.IsNullOrEmpty(target))
                        {
                            roomEntry = target;
                            return true;
                        }
                        return false;
                    }
                }
                if (string.Equals(active.Key, StoresStepKey, StringComparison.Ordinal))
                {
                    roomEntry = "room.c05_registry";
                    return true;
                }
                return false;
            }

            if (TryGetOriginPortRestockNeed(active, out var restockNeed) &&
                !string.IsNullOrEmpty(restockNeed.RoomEntry))
            {
                roomEntry = restockNeed.RoomEntry;
                return true;
            }
            return false;
        }

        public bool TryGetMinimapObjective(out string roomEntry, out bool isTurnIn, out bool currentRoomHasOffer)
        {
            roomEntry = string.Empty;
            isTurnIn = false;
            currentRoomHasOffer = false;
            if (LatestPanel == null) return false;

            currentRoomHasOffer = LatestPanel.Available.Count > 0;
            var active = GetTrackedActiveQuest();
            if (active != null)
            {
                if (IsSaleSettling(active)) return currentRoomHasOffer;
                isTurnIn = !QuestNeedsRigRecovery(active) && (active.ReadyToFinish || active.CanFinishNow);
                if (!isTurnIn && TryGetStowageObjectiveRoom(active, out string clearRoom))
                {
                    roomEntry = clearRoom;
                    return true;
                }
                roomEntry = WayOf(active);
                if (string.IsNullOrEmpty(roomEntry))
                {
                    for (int i = 0; i < active.Checkpoints.Count; i++)
                    {
                        if (!active.Checkpoints[i].Checked && !string.IsNullOrEmpty(active.Checkpoints[i].RoomEntry))
                        {
                            roomEntry = active.Checkpoints[i].RoomEntry;
                            break;
                        }
                    }
                }
                return !string.IsNullOrEmpty(roomEntry) || currentRoomHasOffer;
            }
            if (TryGetNextGuidedOffer(out var nextOffer) && !string.IsNullOrEmpty(nextOffer.GiverRoomEntry))
            {
                if (TryGetOriginPortRestockNeed(null, out var nextRestock) && !string.IsNullOrEmpty(nextRestock.RoomEntry))
                {
                    roomEntry = nextRestock.RoomEntry;
                    isTurnIn = false;
                    return true;
                }
                roomEntry = nextOffer.GiverRoomEntry;
                isTurnIn = false;
                return true;
            }
            return currentRoomHasOffer;
        }

        public bool HasQuestForNpc(string npcId)
        {
            if (LatestPanel == null || string.IsNullOrEmpty(npcId)) return false;
            for (int i = 0; i < RoomMarkers.Count; i++)
            {
                if (RoomMarkers[i].NpcId == npcId && RoomMarkers[i].IsQuestMarker)
                    return true;
            }
            for (int i = 0; i < LatestPanel.Available.Count; i++)
            {
                if (LatestPanel.Available[i].GiverId == npcId) return true;
            }
            for (int i = 0; i < LatestPanel.Active.Count; i++)
            {
                if (LatestPanel.Active[i].TurnInId == npcId || LatestPanel.Active[i].GiverId == npcId)
                    return true;
            }
            return false;
        }

        public void ResetSessionState()
        {
            Rigs.Clear();
            _padActTold = string.Empty;
            _shownRoomEntry = string.Empty;
            _countsDown = false;
            TacSimRecoverRig.Slot = null;
            LatestPanel = null;
            _tourStepWaits = _trackedByHand = false;
            _buysForQuest = _worksForQuest = false;
            RoomMarkers = _marks = Array.Empty<MushNpcQuestMarker>();
            _marksRoomId = string.Empty;
            _shownRoomId = null;
            TrackedQuestKey = string.Empty;
            DialogNpcId = string.Empty;
            DialogQuestKey = string.Empty;
            _twice.Disarm();
            _pendingAutoFinishQuestKey = string.Empty;
            _pendingAutoFinishStepsRemaining = 0;
            _pendingChainNpcId = string.Empty;
            _pendingChainCompletedQuestKey = string.Empty;
            _trackerRouteRoomName = string.Empty;
            _trackerRouteCommand = string.Empty;
            _trackerRouteHops = 0;
            _hasHydratedPanel = false;
            _seenActiveKeys.Clear();
            _seenActiveMeta.Clear();
            _seenRecoverRigKeys.Clear();
            _seenReadyKeys.Clear();
            _seenCheckpointKeys.Clear();
            _autoCheckedCheckpointTokens.Clear();
            _seenCompletedKeys.Clear();
            LastCompletedNextStepHint = string.Empty;
            LastMilestoneStep = 0;
            ForgetTracker();
            CloseQuestDialog();
            SetOpen(false);
            OnQuestsPanelUpdated?.Invoke();
        }

        private bool QuestNeedsRigRecovery(MushActiveQuest active)
        {
            return active != null &&
                   TryGetQuestHoldReadinessSummary(active, out string holdSummary, out _) &&
                   IsRecoverRigFirst(holdSummary);
        }

        public bool IsQuestRigRecoveryRequired(MushActiveQuest active) => QuestNeedsRigRecovery(active);

        public MushActiveQuest FindActiveQuestForNpc(string npcId, string npcName)
        {
            if (LatestPanel == null || LatestPanel.Active == null || LatestPanel.Active.Count == 0)
                return null;
            string trimId = (npcId ?? string.Empty).Trim();
            string trimName = (npcName ?? string.Empty).Trim();
            MushActiveQuest fallback = null;
            for (int i = 0; i < LatestPanel.Active.Count; i++)
            {
                var a = LatestPanel.Active[i];
                if (a == null) continue;
                bool idMatch = !string.IsNullOrEmpty(trimId) &&
                               (string.Equals(a.TurnInId, trimId, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(a.GiverId, trimId, StringComparison.OrdinalIgnoreCase));
                bool nameMatch = !string.IsNullOrEmpty(trimName) &&
                                 (string.Equals((a.TurnInName ?? string.Empty).Trim(), trimName, StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals((a.GiverName ?? string.Empty).Trim(), trimName, StringComparison.OrdinalIgnoreCase));
                if (!idMatch && !nameMatch) continue;
                if (a.CanFinishNow || a.ReadyToFinish) return a;
                if (fallback == null) fallback = a;
            }
            return fallback;
        }
        private static readonly (string key, string shortLabel, string title, string giverLabel, string giverRoomEntry, string giverRoomName, string locationLabel)[] GuidedTourRoadmapMeta =
        {
            ("tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", "Co-op Charter", "First Papers at the Registry", "Maren Halvorsen", "room.c03_arrivals", "Port Watch Arrivals", "Ceres Arrivals -> Registry"),
            ("tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector", "Dray-P Refit", "Refit the Dray for Surface Mining", "Ilse Oduya-Brandt", "room.c05_registry", "Registry & Co-op Desk", "Ceres Registry -> Exchange"),
            (PreflightStepKey, "Pre-flight", "Fit Out for the Surface", "Rosalind Qureshi-Mbeki", "room.c07_exchange", "Exchange Hall", "Ceres Exchange & Chandlery"),
            ("tacsim.quests.guided_onboarding/quest.guide_06_surface_mining", "Surface Mining", "Scan, Sound, and Mine a Landing Site", "Rosalind Qureshi-Mbeki", "room.c07_exchange", "Exchange Hall", "Ceres Surface Landing Site"),
            ("tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore", "Sell Mined Ore", "Deliver Your Mined Ore to Market", "Rosalind Qureshi-Mbeki", "room.c07_exchange", "Exchange Hall", "Ceres Exchange -> Registry"),
            ("tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", "Locker & Tanks", "Fill Up for the Long Haul", "Ilse Oduya-Brandt", "room.c05_registry", "Registry & Co-op Desk", "Ceres Chandlery & Exchange"),
            ("tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", "Metals Haul", "Metals Down the Corridor", "Ilse Oduya-Brandt", "room.c05_registry", "Registry & Co-op Desk", "Ceres -> Stickney Receiving"),
            ("tacsim.quests.guided_onboarding/quest.guide_04_return_haul", "Return Load", "A Return Load for Ceres", "Jonas Achterberg-Nkemelu", "room.p07_receiving", "Receiving Counter", "Stickney -> Ceres Chandlery")
        };

        /// <summary>The step that stocks the locker and the tank.</summary>
        private const string StoresStepKey = "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel";

        /// <summary>The step that fits her out. The server does not offer it to who was past it when it came.</summary>
        private const string PreflightStepKey = "tacsim.quests.guided_onboarding/quest.guide_08_preflight";

        private static readonly string[] GuidedTourKeys = GuidedTourRoadmapMeta.Select(step => step.key).ToArray();

        /// <summary>
        /// The title of a step, as its quest has it. The feed tells the title of a quest only to who is offered it or has it, and between two
        /// steps nobody here offers the next one.
        /// </summary>
        internal static string TourTitleOf(int step) => step > 0 && step <= GuidedTourRoadmapMeta.Length ? GuidedTourRoadmapMeta[step - 1].title : string.Empty;

        /// <summary>How many steps the tour has.</summary>
        public static int TourSteps => GuidedTourKeys.Length;
        /// <summary>`3/8`, or nothing for a quest that is not of the tour.</summary>
        public static string StepOf(int step) => step > 0 ? $"{step}/{TourSteps}" : string.Empty;
        /// <summary>`[Step 3/8]`, or nothing.</summary>
        public static string StepTag(int step) => step > 0 ? $"[Step {StepOf(step)}]" : string.Empty;
        /// <summary>The same behind other words.</summary>
        public static string StepSuffix(int step) => step > 0 ? $" {StepTag(step)}" : string.Empty;

        /// <summary>The steps that are done. Who is past the fit-out has done it, whether they were ever offered it or not.</summary>
        private static HashSet<string> TourStepsDone(MushQuestsPanel panel)
        {
            var done = new HashSet<string>(panel.Completed.Select(quest => quest.Key).Where(key => GuidedStepNumber(key) > 0), StringComparer.Ordinal);
            int fitOut = GuidedStepNumber(PreflightStepKey);
            if (done.Concat(panel.Active.Select(quest => quest.Key)).Any(key => GuidedStepNumber(key) > fitOut)) done.Add(PreflightStepKey);
            return done;
        }

        public bool TryGetGuidedTourRoadmap(List<GuidedTourRoadmapStep> dest)
        {
            if (dest == null) return false;
            dest.Clear();
            if (!TryGetGuidedTourProgress(out _, out _, out _, out _))
                return false;

            var doneSet = TourStepsDone(LatestPanel);

            var activeMap = new Dictionary<string, MushActiveQuest>(StringComparer.Ordinal);
            for (int i = 0; i < LatestPanel.Active.Count; i++)
                activeMap[LatestPanel.Active[i].Key] = LatestPanel.Active[i];

            var availSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < LatestPanel.Available.Count; i++)
                availSet.Add(LatestPanel.Available[i].Key);

            for (int i = 0; i < GuidedTourRoadmapMeta.Length; i++)
            {
                var m = GuidedTourRoadmapMeta[i];
                activeMap.TryGetValue(m.key, out var activeMatch);
                GuidedTourStepStatus status = doneSet.Contains(m.key)
                    ? GuidedTourStepStatus.Completed
                    : activeMatch != null
                        ? GuidedTourStepStatus.Active
                        : availSet.Contains(m.key)
                            ? GuidedTourStepStatus.Available
                            : GuidedTourStepStatus.Upcoming;
                bool needsRigRecovery = activeMatch != null &&
                    TryGetQuestHoldReadinessSummary(activeMatch, out string rmHold, out _) &&
                    IsRecoverRigFirst(rmHold);
                bool ready = activeMatch != null && !needsRigRecovery && (activeMatch.CanFinishNow || activeMatch.ReadyToFinish);
                dest.Add(new GuidedTourRoadmapStep(i + 1, m.key, m.shortLabel, m.giverLabel, m.giverRoomEntry, m.giverRoomName, m.locationLabel, status, ready));
            }
            return true;
        }

        /// <summary>The next step of the tour, when nobody offers it in this room and the player tracks no quest.</summary>
        public bool TryGetNextGuidedOffer(out GuidedTourRoadmapStep nextOffer)
        {
            nextOffer = default;
            return LatestPanel != null && GetTrackedActiveQuest() == null &&
                !LatestPanel.Available.Exists(offer => IsOfTour(offer.Category, offer.Key)) && TryGetUpcomingTourStep(out nextOffer);
        }

        private bool TryGetUpcomingTourStep(out GuidedTourRoadmapStep nextOffer)
        {
            nextOffer = default;
            var steps = new List<GuidedTourRoadmapStep>(GuidedTourRoadmapMeta.Length);
            if (!TryGetGuidedTourRoadmap(steps))
                return false;
            int doneCount = 0;
            for (int i = 0; i < steps.Count; i++)
                if (steps[i].Status == GuidedTourStepStatus.Completed) doneCount++;
            if (doneCount == 0 || doneCount >= steps.Count)
                return false;
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].Status == GuidedTourStepStatus.Upcoming)
                {
                    nextOffer = steps[i];
                    return true;
                }
            }
            return false;
        }

        public bool TryGetFollowingGuidedStepHint(string completedQuestKey, out string nextHint)
        {
            nextHint = string.Empty;
            int stepNo = GuidedStepNumber(completedQuestKey);
            if (stepNo <= 0 || stepNo >= GuidedTourRoadmapMeta.Length || LatestPanel == null)
                return false;

            var nextMeta = GuidedTourRoadmapMeta[stepNo];
            if (TourStepsDone(LatestPanel).Contains(nextMeta.key)) return false;
            for (int i = 0; i < LatestPanel.Active.Count; i++)
            {
                if (string.Equals(LatestPanel.Active[i].Key, nextMeta.key, StringComparison.Ordinal))
                    return false;
            }
            bool offeredHere = false;
            for (int i = 0; i < LatestPanel.Available.Count; i++)
            {
                if (string.Equals(LatestPanel.Available[i].Key, nextMeta.key, StringComparison.Ordinal))
                {
                    offeredHere = true;
                    break;
                }
            }
            int nextStepNo = stepNo + 1;
            nextHint = offeredHere
                ? $"Next ({nextStepNo}/{GuidedTourRoadmapMeta.Length}): Speak with {nextMeta.giverLabel} here"
                : $"Next ({nextStepNo}/{GuidedTourRoadmapMeta.Length}): {nextMeta.giverLabel} in {nextMeta.giverRoomName}";
            return true;
        }

        public static int GuidedStepNumber(string key)
        {
            if (string.IsNullOrEmpty(key)) return 0;
            for (int i = 0; i < GuidedTourKeys.Length; i++)
            {
                if (string.Equals(GuidedTourKeys[i], key, StringComparison.Ordinal))
                    return i + 1;
            }
            return 0;
        }

        /// <summary>
        /// Orders room NPC quest markers by action urgency (`turn_in` -> `available` -> `in_progress`),
        /// tie-breaking Guided Captain's Tour markers ahead of optional side quests at equal urgency.
        /// </summary>
        public static int CompareQuestMarkers(MushNpcQuestMarker a, MushNpcQuestMarker b)
        {
            if (ReferenceEquals(a, b)) return 0;
            if (a == null) return 1;
            if (b == null) return -1;

            int pa = MarkerUrgencyRank(a);
            int pb = MarkerUrgencyRank(b);
            if (pa != pb) return pa.CompareTo(pb);

            int ga = IsGuidedMarker(a) ? 0 : 1;
            int gb = IsGuidedMarker(b) ? 0 : 1;
            if (ga != gb) return ga.CompareTo(gb);

            int sa = GuidedStepNumber(a.QuestKey);
            int sb = GuidedStepNumber(b.QuestKey);
            int ka = sa > 0 ? sa : 999;
            int kb = sb > 0 ? sb : 999;
            return ka.CompareTo(kb);
        }

        private static int MarkerUrgencyRank(MushNpcQuestMarker m)
        {
            if (m == null) return 5;
            if (string.Equals(m.Marker, "turn_in", StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(m.Marker, "available", StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(m.Marker, "in_progress", StringComparison.OrdinalIgnoreCase)) return 2;
            if (string.Equals(m.Marker, "passenger", StringComparison.OrdinalIgnoreCase)) return 3;
            if (string.Equals(m.Marker, "crew_hire", StringComparison.OrdinalIgnoreCase)) return 4;
            return 5;
        }

        private static bool IsGuidedMarker(MushNpcQuestMarker m)
        {
            if (m == null) return false;
            return string.Equals(m.Category, "guided", StringComparison.OrdinalIgnoreCase) ||
                   GuidedStepNumber(m.QuestKey) > 0;
        }

        public bool TryGetGuidedTourProgress(out int completed, out int total, out int currentStep, out bool allDone)
        {
            completed = 0;
            total = GuidedTourKeys.Length;
            currentStep = 0;
            allDone = false;
            if (LatestPanel == null) return false;

            var doneSet = TourStepsDone(LatestPanel);
            int activeStep = 0;
            for (int i = 0; i < LatestPanel.Active.Count; i++)
            {
                int st = GuidedStepNumber(LatestPanel.Active[i].Key);
                if (st > 0) { activeStep = st; break; }
            }
            int availStep = 0;
            for (int i = 0; i < LatestPanel.Available.Count; i++)
            {
                int st = GuidedStepNumber(LatestPanel.Available[i].Key);
                if (st > 0) { availStep = st; break; }
            }
            if (doneSet.Count == 0 && activeStep == 0 && availStep == 0)
                return false;

            completed = doneSet.Count;
            currentStep = activeStep > 0 ? activeStep : availStep;
            allDone = completed >= total;
            return true;
        }

        public bool TryGetSuggestedCommand(MushActiveQuest active, out string label, out string command)
        {
            label = string.Empty;
            command = string.Empty;
            if (TryGetPadAct(active, out var padAct))
            {
                label = padAct.Label;
                command = padAct.Command;
                return command.Length > 0;
            }
            if (active == null || active.CanFinishNow || active.CanCheckNow || active.ReadyToFinish)
                return false;

            MushQuestCheckpoint pending = NextStepOf(active);
            if (pending?.Objective?.Kind == LicenseStep)
            {
                label = "Buy License";
                command = "+license/buy";
                return true;
            }
            if (pending?.Objective?.Kind == RigStep)
            {
                label = "Lease Rig";
                command = "+tv/lease";
                return true;
            }
            if (TacSimQuestProgress.IsWorks(pending) && (_boundTradeState == null || IsQuestAtDestinationPort(active)))
            {
                bool orders = pending.Progress?.Stage == "order";
                label = orders ? "Order at the Works" : "Works Orders";
                command = orders ? $"+works/order {pending.Objective.Recipe} {Math.Max(1, pending.Progress.Left)}" : "+works";
                return true;
            }
            bool surveys = TryGetSurfaceMiningStatusForQuest(active, out var miningStatus);
            if (surveys && miningStatus.HasMineStep && !miningStatus.MineDone)
            {
                // The rig works only on the ground, so away from the pad the flight there comes first.
                if (!TryGetDestinationPortForQuest(active, out var site)) return false;
                label = $"Plan {site.PortLabel}";
                command = TacSimPassages.Command(_boundTradeState, "+ship/plan", site.PortId);
                return true;
            }
            string idLow = (pending?.Id ?? string.Empty).ToLowerInvariant();
            string textLow = $"{idLow} {pending?.Title ?? string.Empty} {pending?.Instructions ?? string.Empty} {active.NextStep ?? string.Empty}".ToLowerInvariant();

            if (textLow.Contains("+coop/refit", StringComparison.Ordinal) || idLow.Contains("refit_dray", StringComparison.Ordinal))
            {
                label = "Refit Dray-P";
                command = "+coop/refit prospector";
                return true;
            }
            if (textLow.Contains("+coop/enroll", StringComparison.Ordinal) || idLow.Contains("enroll_coop", StringComparison.Ordinal))
            {
                label = "Enroll Co-op";
                command = "+coop/enroll ";
                return true;
            }
            if (idLow.Contains("scan", StringComparison.Ordinal) || textLow.Contains("scan go", StringComparison.Ordinal))
            {
                label = "Scan Site";
                command = "+tv/1 scan go";
                return true;
            }
            if (idLow.Contains("sound", StringComparison.Ordinal) || textLow.Contains("sound go", StringComparison.Ordinal))
            {
                label = "Sound Pocket";
                command = "+tv/1 sound go";
                return true;
            }
            if (surveys && miningStatus.RecoverRig)
            {
                label = "Recover Rig";
                command = TacSimRecoverRig.Command;
                return true;
            }
            if (TryGetDestinationPortForQuest(active, out var dest))
            {
                label = $"Plan {dest.PortLabel}";
                command = TacSimPassages.Command(_boundTradeState, "+ship/plan", dest.PortId);
                return true;
            }
            if (textLow.Contains("+market/", StringComparison.Ordinal))
            {
                label = "Market Board";
                command = "+market/list";
                return true;
            }
            return false;
        }

        /// <summary>
        /// Live-stowage-aware suggested command for UI prefill buttons (Quest Dialog, Quest Journal,
        /// and Command Palette):
        /// - Refit with cargo aboard -> Clear Hold (+market/list) until empty.
        /// - Mined ore stowed -> Plan <Return Port> (+ship/plan <port>).
        /// - On a pad -> what the pad rule says.
        /// - A haul: buy+deliver with cargo not yet loaded -> Buy Cargo (+market/list) until loaded.
        /// </summary>
        public bool TryGetStowageAwareSuggestedCommand(MushActiveQuest active, out string label, out string command)
        {
            if (!TryGetStowageAwareSuggestedCommandCore(active, out label, out command))
                return false;
            if (IsSuggestedCommandBlocked(command))
            {
                label = string.Empty;
                command = string.Empty;
                return false;
            }
            return true;
        }

        private bool TryGetStowageAwareSuggestedCommandCore(MushActiveQuest active, out string label, out string command)
        {
            label = string.Empty;
            command = string.Empty;
            if (active == null)
                return false;
            if (TryGetPadAct(active, out _))
                return TryGetSuggestedCommand(active, out label, out command);

            bool hasHull = _boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.ShipHullId);
            if (hasHull &&
                TryGetSurfaceMiningStatusForQuest(active, out var qmGuard) &&
                qmGuard.RecoverRig &&
                _boundTradeState.GetHoldCommodityQuantity(qmGuard.TargetOreSlug) < 1)
            {
                label = "Recover Rig";
                command = TacSimRecoverRig.Command;
                return true;
            }
            if (active.CanFinishNow || active.CanCheckNow || active.ReadyToFinish)
                return false;

            if (!TryGetSuggestedCommand(active, out string baseLbl, out string baseCmd))
                return false;
            if (!hasHull)
            {
                label = baseLbl;
                command = baseCmd;
                return true;
            }

            if (baseCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
            {
                bool cargoEmpty = _boundTradeState.HoldMassTonnes <= 0;
                if (cargoEmpty && _boundTradeState.CargoLots != null)
                {
                    for (int i = 0; i < _boundTradeState.CargoLots.Count; i++)
                    {
                        if (_boundTradeState.CargoLots[i] != null && _boundTradeState.CargoLots[i].Quantity > 0)
                        {
                            cargoEmpty = false;
                            break;
                        }
                    }
                }
                if (!cargoEmpty)
                {
                    label = "Clear Hold (+market/list)";
                    command = "+market/list";
                    return true;
                }
            }

            if (TryGetSurfaceMiningStatusForQuest(active, out var qm) && qm.MineDone)
            {
                if (_boundTradeState.GetHoldCommodityQuantity(qm.TargetOreSlug) >= 1)
                {
                    string portId;
                    string portLabel;
                    if (TryGetDestinationPortForQuest(active, out var destPort))
                    {
                        portId = destPort.PortId;
                        portLabel = destPort.PortLabel;
                    }
                    else
                    {
                        portId = InferStationPortFromRoomEntry(active.NextRoomEntry) ?? "ceres";
                        portLabel = FormatPortDisplayName(portId);
                    }
                    label = $"Plan {portLabel}";
                    command = TacSimPassages.Command(_boundTradeState, "+ship/plan", portId);
                    return true;
                }
            }

            if (TryGetSurfaceMiningStatusForQuest(active, out var preQm) &&
                !preQm.MineDone &&
                TryGetOriginPortRestockNeed(active, out var preRestock))
            {
                label = string.Equals(preRestock.CommoditySlug, "provisions", StringComparison.OrdinalIgnoreCase)
                    ? "Stock Provisions (+market/list)"
                    : "Stock Propellant (+market/list)";
                command = "+market/list";
                return true;
            }

            if (baseCmd.StartsWith("+ship/plan ", StringComparison.OrdinalIgnoreCase))
            {
                string curPort = NormalizeOriginRestockPort(
                    !string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                        ? _boundTradeState.ActiveVenue
                        : _boundTradeState.AboardDockedPortHint);
                bool hasDestPort = TryGetDestinationPortForQuest(active, out var planDest);
                bool atDestPort = hasDestPort &&
                    !string.IsNullOrEmpty(curPort) &&
                    string.Equals(curPort, planDest.PortId, StringComparison.OrdinalIgnoreCase);
                foreach (var cp in StepsToTradeFor(active))
                {
                    if (TryExtractTradeNeedFromCheckpoint(active.Title, cp, out var need) &&
                        need.WantsSell &&
                        !string.Equals(need.CommoditySlug, "propellant", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(need.CommoditySlug, "provisions", StringComparison.OrdinalIgnoreCase))
                    {
                        if (need.Aboard(_boundTradeState) < Mathf.Max(1, need.TargetQuantity))
                        {
                            if (need.WantsBuy && !need.IsBoughtElsewhere(_boundTradeState))
                            {
                                label = "Buy Cargo (+market/list)";
                                command = "+market/list";
                                return true;
                            }
                            if (!atDestPort &&
                                string.Equals(need.CommoditySlug, "carbon_ore", StringComparison.OrdinalIgnoreCase))
                            {
                                label = $"Recover Rig / Load Ore ({TacSimRecoverRig.Command})";
                                command = TacSimRecoverRig.Command;
                                return true;
                            }
                        }
                        break;
                    }
                }
                if (TryGetOriginPortRestockNeed(active, out var restockNeed))
                {
                    label = string.Equals(restockNeed.CommoditySlug, "provisions", StringComparison.OrdinalIgnoreCase)
                        ? "Stock Provisions (+market/list)"
                        : "Stock Propellant (+market/list)";
                    command = "+market/list";
                    return true;
                }
                if (atDestPort)
                {
                    bool wantsSell = TryGetFirstTradeNeedForQuest(active, out var sellNeed) && sellNeed.WantsSell;
                    label = wantsSell ? "Sell Cargo (+market/list)" : "Check Progress (+quest)";
                    command = wantsSell ? "+market/list" : "+quest";
                    return true;
                }
            }

            label = baseLbl;
            command = baseCmd;
            return true;
        }

        private MushActiveQuest FindActiveByKey(string key)
        {
            if (LatestPanel == null || string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < LatestPanel.Active.Count; i++)
                if (LatestPanel.Active[i].Key == key) return LatestPanel.Active[i];
            return null;
        }

        private MushAvailableQuest FindAvailableByKey(string key)
        {
            if (LatestPanel == null || string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < LatestPanel.Available.Count; i++)
                if (LatestPanel.Available[i].Key == key) return LatestPanel.Available[i];
            return null;
        }

        private GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
            var img = go.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg);
            return go;
        }

        private Text CreateText(Transform parent, string content, int size, FontStyle style, TextAnchor align, Color color)
        {
            var t = TacSimFonts.CreateText(parent, "Text", _font, content, size, style, align, color);
            t.supportRichText = false;
            t.raycastTarget = false;
            return t;
        }

        private Button CreateButton(Transform parent, string label, Color bg, Action onClick)
        {
            return CreateLabeledButton(parent, label, bg, onClick, out _);
        }

        private Button CreateLabeledButton(Transform parent, string label, Color bg, Action onClick, out Text labelTxt)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: false);
            btn.onClick.AddListener(() => onClick?.Invoke());
            labelTxt = CreateText(go.transform, label, 11, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(labelTxt.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f));
            return btn;
        }

        private Button CreateSmallButton(Transform parent, string label, Color bg, Action onClick, out Text labelTxt)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: false);
            btn.onClick.AddListener(() => onClick?.Invoke());
            labelTxt = CreateText(go.transform, label, 10, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(labelTxt.rectTransform, Vector2.zero, Vector2.one, new Vector2(2f, 1f), new Vector2(-2f, -1f));
            return btn;
        }

        private static void SetRect(RectTransform rt, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = oMin;
            rt.offsetMax = oMax;
        }
    }
}
