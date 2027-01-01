using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The rows of a quest on its page: where each step is done, how far it is, what it costs, and the act for it. All goes by the kind of the objective.</summary>
    public sealed partial class TacSimQuestJournal
    {
        /// <summary>The game client around the journal. A journal that stands alone, as in some tests, has none.</summary>
        private TacSimHudController _hud;
        private TacSimHudController Hud => _hud != null ? _hud : _hud = GetComponent<TacSimHudController>();

        /// <summary>Something on the page says how long a thing still takes.</summary>
        private bool _pageCountsDown;

        private PortSectionView LicenseView => _boundTradeState?.Charter.License ?? PortSectionView.Loading;
        private PortSectionView RigsView => Hud != null ? Hud.RigOffers.View("rigs") : PortSectionView.Loading;
        /// <summary>They wait for their section, since a second press of one that is slow would pay again.</summary>
        private readonly TacSimSentWords _licenseOut = new TacSimSentWords((_, _) => new List<string>()), _leaseOut = new TacSimSentWords((_, _) => new List<string>());

        private List<TacSimQuestRow> RowsOf(MushAvailableQuest offer) => StepsOf(offer).Select(step => RowOf(step, offer.Key, isNext: false)).ToList();

        internal List<TacSimQuestRow> RowsOf(MushActiveQuest quest)
        {
            var steps = StepsOf(quest);
            bool rigFirst = QuestNeedsRigRecovery(quest);
            var next = steps.Find(step => step.State == TacSimStepState.Next || step.State == TacSimStepState.Blocked);
            // The ore of a step that is met is still in the rig.
            var dug = rigFirst ? steps.FindLast(step => step.Of.Objective?.Kind == "surface_mine") ?? next ?? steps.LastOrDefault() : null;
            if (dug != null)
            {
                if (dug.State == TacSimStepState.Ready) dug.State = TacSimStepState.Blocked;
            }
            // The rig has to come back first, whatever is asked meanwhile.
            else if (IsChecking(quest) && steps.Find(step => step.State != TacSimStepState.Recorded) is { } checks) checks.State = TacSimStepState.Checking;

            var rows = new List<TacSimQuestRow>();
            foreach (var step in steps)
            {
                bool isNext = step == next;
                var row = RowOf(step, quest.Key, isNext || step == dug);
                row.Count = CountOf(step);
                // What the server found when it recorded the step says more than how to do it.
                if (step.State == TacSimStepState.Recorded && !string.IsNullOrEmpty(step.Of.DetailText)) row.Instructions = step.Of.DetailText;
                if (step.State == TacSimStepState.Open || isNext)
                {
                    row.Act = ActOf(quest, step, isNext);
                    (row.Price, row.PriceUnder) = PriceOf(step);
                    // Only one act of the page is the next one. The rig that has to come back, and a quest that is done, have theirs in the foot.
                    if (row.Act != null && isNext && !rigFirst && !IsReadyToTurnIn(quest)) row.Act.Kind = TacSimKitKind.Quest;
                    if (_check.Is == TacSimQuestCheck.What.Step && _check.Ended == TacSimQuestCheck.End.Refused && row.Act?.Id == _check.Id) row.Refused = _check.Says;
                }
                if (step == dug) (row.Hint, row.IsInTheWay) = ($"{RigFirstWords(quest)}", true);
                else if (isNext) (row.Hint, row.IsInTheWay) = HintOf(quest, step);
                rows.Add(row);
            }
            return rows;
        }

        private TacSimQuestRow RowOf(TacSimQuestStep step, string questKey, bool isNext)
        {
            // A scan or a load of ore is done at a landing site, and the feed does not say at which. The tour has it recorded anywhere, so the room says nothing.
            var (place, note, isWay) = IsPadWork(step) && (step.State == TacSimStepState.Recorded || GuidedStepNumber(questKey) > 0) ? (string.Empty, string.Empty, false) : PlaceOf(step);
            return new TacSimQuestRow
            {
                Id = step.Id, Number = step.Number, State = step.State, Title = step.Title, Instructions = step.Instructions, Count = step.Count,
                Place = place, Note = note, IsWay = isWay, IsOpen = IsUnfolded($"{questKey}/{step.Id}", isNext),
            };
        }

        /// <summary>`Recover rig first. The ore is still in the rig's hopper: carbon ore 0 of 1 t in the hold.`</summary>
        private string RigFirstWords(MushActiveQuest quest)
        {
            string ore = TryGetSurfaceMiningStatusForQuest(quest, out var mining) && _boundTradeState != null
                ? $": {GoodWords(mining.TargetOreSlug)} {_boundTradeState.GetHoldCommodityQuantity(mining.TargetOreSlug)} of 1 t in the hold" : string.Empty;
            return $"Recover rig first. The ore is still in the rig's hopper{ore}.";
        }

        // ---- The place ----------------------------------------------------------------------------------------

        private (string Place, string Note, bool IsWay) PlaceOf(TacSimQuestStep step)
        {
            if (step.Place.Is == TacSimStepPlace.Kind.Anywhere) return ("Anywhere", string.Empty, false);
            if (step.Place.Is == TacSimStepPlace.Kind.None) return (string.Empty, string.Empty, false);
            string entry = step.Place.Entry, name = step.Place.Name.Length > 0 ? step.Place.Name : "Its room";
            var way = WayTo(entry);
            if (way.OtherPort.Length > 0) return (name.Contains(way.OtherPort) ? name : $"{name}, {way.OtherPort}", string.Empty, false);
            // The way to the room where the player stands leads nowhere.
            if (way.IsHere) return (name, "· you are here", false);
            string note = IsAlsoHere(step.Of) ? "· and here" : way.Rooms is int rooms ? $"· {RoomsAway(rooms)} away" : string.Empty;
            return (name, note, LeadsTo(entry));
        }

        /// <summary>Whether a way on foot can begin here: not at another port, and not from a ship that lies at none.</summary>
        internal bool LeadsTo(string entry)
        {
            if (string.IsNullOrEmpty(entry)) return false;
            var way = WayTo(entry);
            return !way.IsHere && way.OtherPort.Length == 0 && !(IsAboardShipContext && IsAboardAshoreBlocked);
        }

        // ---- How far it is ------------------------------------------------------------------------------------

        /// <summary>What the server counts. For goods that only have to be aboard it does not, and then the client says what it sees there.</summary>
        private string CountOf(TacSimQuestStep step)
        {
            if (step.Count.Length > 0 || step.Of.Checked || step.Of.LiveReady) return step.Count;
            if (_boundTradeState == null || string.IsNullOrEmpty(_boundTradeState.ShipHullId)) return string.Empty;
            if (!TryExtractTradeNeedFromCheckpoint(string.Empty, step.Of, out var need) || !need.WantsBuy || need.WantsSell) return string.Empty;
            int have = need.Aboard(_boundTradeState), target = Mathf.Max(1, need.TargetQuantity);
            // The goods come aboard before the payment settles, and the step is met only after that.
            if (have >= target && TacSimMarketBooks.SettlingGoods(_orders.Data).Contains(need.CommoditySlug)) return "Paid, settling...";
            // The title names the good.
            string Amount(int much) => TacSimFeedWords.Amount(much, TacSimReference.HasGood(need.CommoditySlug) ? TacSimReference.Text("goods", need.CommoditySlug, "unit") : null);
            return have >= target ? $"{Amount(have)} aboard, not recorded yet" : $"{have} of {Amount(target)} aboard";
        }

        /// <summary>What to know of the next step now, and whether that is in the way of it. Plain text.</summary>
        private (string Words, bool IsInTheWay) HintOf(MushActiveQuest quest, TacSimQuestStep step)
        {
            if (TacSimQuestProgress.IsWorks(step.Of))
            {
                _pageCountsDown |= step.Of.Progress?.Stage == "working";
                return (WorksWords(step.Of), false);
            }
            if (IsPadWork(step) && TryGetSiteAct(quest, out var pad))
            {
                _pageCountsDown |= pad.Command.Length == 0;
                return (pad.Line, false);
            }
            return (OpenStepIsBlockedBy(quest), true);
        }

        private static bool IsPadWork(TacSimQuestStep step) => step.Of.Objective?.Kind is "survey" or "surface_mine";

        // ---- The act ------------------------------------------------------------------------------------------

        /// <summary>Opens a window of the client, also without a connection. The page gives way to it.</summary>
        private TacSimAct Opens(string id, string label, string command, TacSimKitKind kind = TacSimKitKind.Normal) => new TacSimAct
        {
            Id = id, Label = label, Kind = kind, Local = () =>
            {
                CloseQuestDialog();
                OnCommandRequested?.Invoke(command);
            },
        };

        /// <summary>
        /// The one act that brings a step on: at the desk where the player stands, or else the way there. Null when nothing is known to do,
        /// such as to look around. It goes by the kind of the objective alone, never by the words of the quest.
        /// </summary>
        private TacSimAct ActOf(MushActiveQuest quest, TacSimQuestStep step, bool isNext)
        {
            string id = $"quest:{quest.Key}:{step.Id}", kind = step.Of.Objective?.Kind ?? string.Empty;
            // The server says where the next step goes on. Of a run that is where its goods are sold in the end.
            bool isHere = IsRoomOf(step.Of, _shownRoomEntry) || isNext && _shownRoomEntry.Length > 0 && WayOf(quest) == _shownRoomEntry;
            switch (kind)
            {
                case LicenseStep: return Waits(TacSimPortActs.License(LicenseView, "Buy license"), _licenseOut, LicenseView);
                case RigStep when isHere: return Waits(TacSimPortActs.Lease(RigsView, "Lease rig", Hud != null && Hud.RigTermEnded), _leaseOut, RigsView);
                case CoopStep when isHere: return Opens(id + ":enroll", "Enroll a ship", "ui:open_coop_enrol");
                case "ship_refit" when isHere:
                    return _boundTradeState != null && !QuestRefitHoldReadiness.Of(_boundTradeState).CargoEmpty
                        ? Opens(id + ":clear", "Clear the hold", TacSimShops.OpenHold) : Opens(id + ":yard", "Open yard", "ui:open_yard");
                case "market_purchase" when isHere: return BuysElsewhere(step.Of) ? null : Opens(id + ":shop", "Open shop", OpenTrade);
                // By the goods aboard, as the tracker does, also while the purchase before the sale is still open. At another port no room buys them.
                case "market_sale" when isHere || HasNoneToSell(step.Of):
                case "trade" when isHere || BuysHere(step.Of) || BuysElsewhere(step.Of):
                    return TryGetSaleHere(quest, out var sale) && sale == step.Of ? isHere ? Opens(id + ":sell", "Sell here", TacSimShops.OpenHold) : RouteOf()
                        : BuysHere(step.Of) ? Opens(id + ":shop", "Open shop", OpenTrade) : null;
                case TacSimQuestProgress.WorksStep when isHere:
                    return step.Of.Progress?.Stage == "working" || CollectsLater(step.Of) ? null : Opens(id + ":works", "Open works", TacSimQuestProgress.OpenWorks);
                case "survey":
                case "surface_mine": return isNext && TryGetSiteAct(quest, out var pad) ? PadAct(quest, id, pad) : null;
            }
            return RouteOf();

            TacSimAct RouteOf()
            {
                string to = isNext ? NextPlaceOf(quest) : string.Empty;
                if (to.Length == 0) to = step.Place.Entry;
                return !isHere && step.Place.Is == TacSimStepPlace.Kind.Room && LeadsTo(to) ? ShowsRoute(id + ":route", quest.Key, to, isNext) : null;
            }
        }

        /// <summary>The step sells goods, and the ship has none of them. Its counter is no place to go to before she has. Not while nobody has said what is aboard.</summary>
        private bool HasNoneToSell(MushQuestCheckpoint step) =>
            step?.Objective?.Kind == "market_sale" && _boundTradeState != null && _boundTradeState.ShipHullId.Length > 0 && !TacSimQuestProgress.IsSaleSettling(step) &&
            TryExtractTradeNeedFromCheckpoint(string.Empty, step, out var need) && need.Aboard(_boundTradeState) <= 0;

        /// <summary>The goods of this run are still to be bought, and the player and the ship are in the port where that counts. Every room of it has the board.</summary>
        private bool BuysHere(MushQuestCheckpoint step) => TacSimQuestProgress.IsBuying(step) && step.Progress.Left > 0 && InferStationPortFromRoomEntry(_shownRoomEntry) is { } port && port == step.Objective.Origin && !BuysElsewhere(step);

        /// <summary>They are still to be bought, and at another port than the one where the ship lies.</summary>
        private bool BuysElsewhere(MushQuestCheckpoint step) => TryExtractTradeNeedFromCheckpoint(string.Empty, step, out var need) && need.IsBoughtElsewhere(_boundTradeState);

        private TacSimAct ShowsRoute(string id, string questKey, string entry, bool isNext, TacSimKitKind kind = TacSimKitKind.Normal) =>
            new TacSimAct { Id = id, Label = ShowRoute, Kind = kind, Local = () => ShowRouteTo(questKey, entry, isNext) };

        /// <summary>
        /// The way that the client draws goes by the tracked quest, so a quest in hand is tracked. The page gives way to it.
        /// </summary>
        /// <param name="isNext">The room is where this quest goes on, and not one that the player picked on its page.</param>
        private void ShowRouteTo(string questKey, string entry, bool isNext)
        {
            CloseQuestDialog();
            bool isInHand = FindActiveByKey(questKey) != null;
            if (isInHand && questKey != TrackedQuestKey) TrackQuest(questKey);
            OnWayfinderRoomRequested?.Invoke(entry, isInHand && isNext);
        }

        // ---- The way on -----------------------------------------------------------------------------------------

        /// <summary>
        /// The act of the foot that leads to where the quest goes on, so that a page is never without one: null when the row of the next step
        /// has an act, when that step is done where the player stands, and when there is only to wait. The page says each of these in words.
        /// </summary>
        private TacSimAct WayOn(MushActiveQuest quest)
        {
            string id = $"quest:{quest.Key}";
            var step = NextStepOf(quest);
            if (step != null && RowsOf(quest).Find(one => one.Id == step.Id)?.Act is { Offered: true }) return null;
            // On her way there is nowhere to walk to. The plan has where she goes, and when she is there.
            if (IsAboardShipContext && IsAboardUnderWay) return Opens(id + ":plan", "Open sailing plan", OpenSailing, TacSimKitKind.Way);
            if (TryGetSiteAct(quest, out var pad)) return PadAct(quest, id, pad);

            string to = ResolveObjectiveRoomEntry(quest);
            // Goods come before the counter that takes them: out of the works, or out of the ground.
            if (HasNoneToSell(step))
            {
                bool isMade = IsMadeAtTheWorks(step);
                if (isMade && WayTo(WayOf(quest)).OtherPort.Length == 0) return Opens(id + ":works", "Open works", TacSimQuestProgress.OpenWorks, TacSimKitKind.Way);
                if (!isMade)
                    return !_boundTradeState.IsOnPad || !WayTo(RigBay).IsHere && WayTo(RigBay).Rooms == null ? Opens(id + ":plan", "Open sailing plan", OpenSailing, TacSimKitKind.Way)
                        : WayTo(RigBay).IsHere ? null : ShowsRoute(id + ":bay", quest.Key, RigBay, isNext: false, TacSimKitKind.Way);
            }
            // What is to be bought or cleared at this port comes before the flight, also when that is a flight to where the goods are bought.
            bool toFetch = TryGetStowageObjectiveRoom(quest, out _);
            if (!TryGetPortToBuyAt(quest, out string port) || string.IsNullOrEmpty(port) || toFetch)
            {
                port = string.Empty;
                if (toFetch && WayTo(to).IsHere) return Opens(id + ":shop", "Open shop", OpenTrade, TacSimKitKind.Way);
                // The tracker knows the locks and the gallery on the way there.
                if (quest.Key == TrackedQuestKey && _card?.Main is { } main && (main.Id == "way" && HasRoute || main.Id.StartsWith("way:", StringComparison.Ordinal) || main.Id.StartsWith("sail:", StringComparison.Ordinal)))
                    return Leaves(id, main);
                if (toFetch && LeadsTo(to)) return ShowsRoute(id + ":route", quest.Key, to, isNext: true, TacSimKitKind.Way);
                // A landing site is no room, and the server names the one where its step is recorded. A fare is paid where the passenger wants to go.
                if (step?.Objective?.Kind is "survey" or "surface_mine" or "paid_passage" && !IsQuestAtDestinationPort(quest) && TryGetDestinationPortForQuest(quest, out var bound)) port = bound.PortId;
                else if (WayTo(to).OtherPort.Length > 0) port = InferStationPortFromRoomEntry(to) ?? string.Empty;
            }
            if (port.Length > 0 && port != PortIdHere && _boundTradeState != null && !IsAboardSailBlocked && !IsAboardUnderWay)
                return Leaves(id, SailTo(new QuestDestinationHint(quest.Title, port, FormatPortDisplayName(port))));
            return LeadsTo(to) ? ShowsRoute(id + ":route", quest.Key, to, isNext: true, TacSimKitKind.Way) : null;
        }

        /// <summary>The deck of the ship where the rigs take their orders.</summary>
        private const string RigBay = "bay";

        /// <summary>The same act on the page, which gives way to what it opens.</summary>
        private TacSimAct Leaves(string id, TacSimAct act) => new TacSimAct
        {
            Id = $"{id}:{act.Id}", Label = act.Label, Kind = TacSimKitKind.Way, Command = act.Command, GoesOnce = act.GoesOnce, Local = act.Local == null ? null : () =>
            {
                CloseQuestDialog();
                act.Local();
            },
        };

        /// <summary>
        /// What a quest asks for on a landing pad, also one that only scans and sounds: the rig reads the ground, comes back in, and she flies
        /// home. The other windows have the act of a quest that mines alone (<see cref="TryGetPadAct(MushActiveQuest, out TacSimPadAct)"/>).
        /// </summary>
        private bool TryGetSiteAct(MushActiveQuest quest, out TacSimPadAct act)
        {
            if (TryGetPadAct(quest, out act)) return true;
            if (_boundTradeState == null || !_boundTradeState.IsOnPad || !TryGetSurfaceMiningStatusForQuest(quest, out var survey)) return false;
            // The ore of the ground is all the same to it, so it needs no map.
            act = !Rigs.IsKnown ? new TacSimPadAct(TacSimPadStep.Wait, string.Empty, string.Empty)
                : TacSimPadRule.Next(new QuestSurfaceMiningStatus(quest.Title, null, null, survey.HasScanStep, survey.ScanDone, survey.HasSoundStep, survey.SoundDone, false, survey.IsSiteDone, null),
                    Rigs, null, TacSimPassages.Command(_boundTradeState, "+ship/plan", HomeOf(quest)));
            return true;
        }

        /// <summary>
        /// What the quest on this pad asks for now, for the panel of the helm: the tracked one, or else the first that has something to do here. It also
        /// covers a quest that only scans and sounds.
        /// </summary>
        /// <param name="home">The port to fly home to, or null when no step names one. Then there is no <see cref="TacSimPadStep.FlyHome"/>.</param>
        internal bool TryGetPadStep(out TacSimPadAct act, out string home)
        {
            (act, home) = (default, null);
            if (LatestPanel == null) return false;
            var tracked = GetTrackedActiveQuest();
            foreach (var quest in new[] { tracked }.Concat(LatestPanel.Active.Where(quest => quest != tracked)))
            {
                if (quest == null || !TryGetSiteAct(quest, out var does)) continue;
                string port = HomeToldBy(quest);
                if (does.Step == TacSimPadStep.FlyHome && port == null) continue;
                (act, home) = (does, port);
                return true;
            }
            return false;
        }

        /// <summary>The title and the next step that the card of the tracker is about, also while it is put away. Empty without one.</summary>
        internal (string Title, string Next) OnCard => (_card?.Title ?? string.Empty, _card?.Next ?? string.Empty);

        /// <summary>The next step is done in the room where the player stands, and it has no window: its instructions say how.</summary>
        private bool IsDoneHere(MushQuestCheckpoint step) =>
            step != null && TacSimStepPlace.Of(step).Is == TacSimStepPlace.Kind.Room && IsRoomOf(step, _shownRoomEntry) &&
            step.Objective?.Kind is not ("market_sale" or "market_purchase" or "trade" or TacSimQuestProgress.WorksStep);

        private TacSimAct PadAct(MushActiveQuest quest, string id, TacSimPadAct pad)
        {
            if (pad.Command.Length == 0) return null;
            // The order to fly home is given at the helm.
            if (pad.AtHelm && quest.Key == TrackedQuestKey && !IsTrackerRouteSuppressed(TrackerRouteCommand)) return Opens(id + ":helm", "Go to the helm", TrackerRouteCommand);
            return new TacSimAct { Id = $"{id}:{pad.Step}", Label = pad.Said, Command = pad.Command, GoesOnce = true };
        }

        /// <summary>An act that pays. Its price stands beside it, and it is on its way until its section has been read again.</summary>
        private static TacSimAct Waits(TacSimAct act, TacSimSentWords sent, PortSectionView view)
        {
            sent.Settle(view);
            act.IsOut = sent.IsOut(view);
            // The deed names the price.
            act.Price = act.Total = null;
            return act;
        }

        // ---- What it costs ------------------------------------------------------------------------------------

        private static string Money(long minor) => TacSimKitWords.Credits(minor);

        /// <summary>What an open step costs now, and what of that comes back later. Null while no feed tells it.</summary>
        private (long Minor, long Deposit)? CostOf(TacSimQuestStep step)
        {
            switch (step.Of.Objective?.Kind)
            {
                case LicenseStep:
                    var license = LicenseView.Data;
                    return license != null && license["fee_minor"].IsNumber ? (license.Long("fee_minor"), 0L) : null;
                case RigStep:
                    var lease = TacSimPortActs.Prospector(RigsView);
                    return lease != null && lease["fee_minor"].IsNumber && lease["deposit_minor"].IsNumber ? (lease.Long("fee_minor") + lease.Long("deposit_minor"), lease.Long("deposit_minor")) : null;
                case "market_purchase": return CheapestFor(step.Of) is long minor ? (minor, 0L) : null;
                default: return null;
            }
        }

        /// <summary>The rest of a purchase at the lowest offers of the port where the player stands. Null at another port, and when they are not enough.</summary>
        private long? CheapestFor(MushQuestCheckpoint step)
        {
            var trade = _boundTradeState;
            if (trade == null || trade.ActiveVenue.Length == 0 || trade.ActiveVenue != step.Objective.Market || !TryExtractTradeNeedFromCheckpoint(string.Empty, step, out var need)) return null;
            int left = need.StillNeeded(trade);
            long total = 0L;
            foreach (var row in trade.Listings.Where(row => !row.IsWantedBid && !row.TakesNoPart && !row.QuantityUnknown && row.Quantity > 0 && row.UnitPriceMinor > 0L && need.MatchesListing(row, trade)).OrderBy(row => row.UnitPriceMinor))
            {
                int part = Math.Min(left, row.Quantity);
                total += part * row.UnitPriceMinor;
                left -= part;
                if (left == 0) break;
            }
            return left == 0 && total > 0L ? total : (long?)null;
        }

        private (string Price, string Under) PriceOf(TacSimQuestStep step) => CostOf(step) is not { } cost ? (null, null)
            : (Money(cost.Minor - cost.Deposit), cost.Deposit > 0L ? $"+ {Money(cost.Deposit)} deposit" : null);

        /// <summary>
        /// What the open steps still cost, beside what the player has. Only when each of them that costs something has its price, and there are
        /// two or more: a sum with a hole in it is wrong, and one price stands on its row already.
        /// </summary>
        private List<(string Name, string Value, bool IsFigure, Color? Ink)> StillToPay(MushActiveQuest quest)
        {
            var costs = StepsOf(quest).Where(step => step.State != TacSimStepState.Recorded && step.State != TacSimStepState.Ready)
                .Where(step => step.Of.Objective?.Kind is LicenseStep or RigStep or "market_purchase" or "trade" or "works_order").Select(CostOf).ToList();
            if (costs.Count < 2 || costs.Exists(cost => cost == null)) return null;
            long all = costs.Sum(cost => cost.Value.Minor), deposit = costs.Sum(cost => cost.Value.Deposit);
            var rows = new List<(string, string, bool, Color?)> { (deposit > 0L ? $"In all, {Money(deposit)} of it a deposit that you get back" : "In all, at today's prices", Money(all), true, null) };
            if (_boundTradeState?.KnownCreditsMinor is long has)
                rows.Add(has < all ? ($"Your balance, {Money(all - has)} short", Money(has), true, TacSimPalette.Red) : ("Your balance", Money(has), true, TacSimPalette.Green));
            return rows;
        }
    }
}
