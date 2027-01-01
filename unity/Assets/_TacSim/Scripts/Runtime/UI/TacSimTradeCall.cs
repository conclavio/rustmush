using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>What the quest has to say over the views of the Exchange. The order is that in which it is asked.</summary>
    internal enum TacSimTradeCallCase
    {
        /// <summary>Goods for it are for sale here, or nobody says where.</summary>
        Buy,
        /// <summary>They are in a shop of this port whose rows were not read.</summary>
        AnotherShop,
        /// <summary>This port trades them, but not on the board that was read.</summary>
        AnotherRoom,
        /// <summary>The server counts this purchase or this sale at another port.</summary>
        AnotherPort,
        /// <summary>All of it is aboard, and it is sold at another port.</summary>
        Haul,
        /// <summary>It is sold here.</summary>
        Sell,
        /// <summary>The refit wants an empty hold.</summary>
        EmptyHold,
        /// <summary>The hold is empty for it.</summary>
        Refit,
        /// <summary>Provisions or fuel for the flight to a landing site.</summary>
        Restock,
        RecoverRig,
        /// <summary>Its next step is an order at the works.</summary>
        Works,
        /// <summary>All of its steps are met, and the server has yet to record them, which can need the room of the quest.</summary>
        Record,
        TurnIn,
        /// <summary>It goes on at a port, and nothing else is to be said. Only over the sailing plan.</summary>
        GoesOn
    }

    /// <summary>
    /// What the open quest says over the Exchange: one thing at a time, and at most one act. The tracker stands behind the terminal, so nothing else
    /// on the screen says it. All of it comes from typed facts, and never from the words of the quest.
    /// </summary>
    internal sealed class TacSimTradeCall
    {
        private const string Between = " · ";

        public TacSimTradeCallCase Case;
        /// <summary>The name of the quest, and what it wants. Plain text.</summary>
        public string Title = string.Empty, Words = string.Empty;
        /// <summary>What is in the way of it, whole and in the words that the tracker has too, or nothing.</summary>
        public string Trouble = string.Empty;
        /// <summary>The one act, or null.</summary>
        public TacSimAct Act;
        /// <summary>The goods that it wants bought here now, or null. The line of the ship is marked for them.</summary>
        public QuestTradeNeed? Wants;
        /// <summary>The port that <see cref="Act"/> sails to, or that it would sail to if the ship could. Null when it goes on here.</summary>
        internal string SailsTo;
        /// <summary>That flight is what the quest wants now, and it is picked on the page that is open.</summary>
        internal bool IsTheFlight;
        /// <summary>The words say how long something still takes.</summary>
        public bool CountsDown;
        /// <summary>It is done at the port of the board, and "here" in the words is that port.</summary>
        private bool _isHere;
        /// <summary>The words without what must not be done at the port of the board, or null when they say nothing of that.</summary>
        private string _wordsElsewhere;

        /// <summary>The words as they are true on a card of <paramref name="port"/>. The band stands at the port of the board, and that card can be of another one.</summary>
        internal string WordsAt(TacSimHudController hud, string port)
        {
            string board = hud.PortOfTheBoard;
            if (port == board || board.Length == 0) return Words;
            return _isHere ? $"At {PortName(board)}: {Words}" : _wordsElsewhere ?? Words;
        }

        /// <summary>The list of the runs has none of these goods, so there it would say nothing.</summary>
        private bool IsAboutTheBoard => Case == TacSimTradeCallCase.Buy || Case == TacSimTradeCallCase.AnotherShop || Case == TacSimTradeCallCase.Sell || Case == TacSimTradeCallCase.Restock;

        /// <summary>A person, a desk or the works of this port is where it goes on.</summary>
        private bool IsDoneAshore => Case == TacSimTradeCallCase.TurnIn || Case == TacSimTradeCallCase.Record || Case == TacSimTradeCallCase.Works || Case == TacSimTradeCallCase.GoesOn;

        /// <returns>Null when no quest has anything to say here.</returns>
        internal static TacSimTradeCall Of(TacSimHudController hud, TacSimTradeView view)
        {
            var trade = hud.Trade;
            var journal = hud.QuestJournal;
            if (trade == null || journal == null) return null;
            var call = hud.TryResolveShopNeed(out var need, out var all) ? OfNeed(hud, need, all, view)
                : OfTracked(hud, journal.GetTrackedActiveQuest(), view) ?? TurnIn(hud, journal.FindSecondaryReadyTurnInQuest());
            return call != null && view == TacSimTradeView.Spreads && call.IsAboutTheBoard ? null : call;
        }

        // ---- On the sailing plan ------------------------------------------------------------------------------

        /// <summary>
        /// The same over the pages of the sailing plan. What can be done only on the board of the Exchange leads there, and from aboard it leads
        /// ashore first. Where the flight that the quest wants is picked already, the button that leaves is the one to press, so there is none here.
        /// </summary>
        internal static TacSimTradeCall OnSailing(TacSimHudController hud, TacSimSailingPage page)
        {
            var trade = hud.Trade;
            if (trade == null || hud.QuestJournal == null) return null;
            var call = Of(hud, TacSimTradeView.ForSale) ?? GoesOn(hud);
            if (call == null) return null;
            string id = LeadToTheBoard(hud, call);
            if (id == "call:sail" && page == TacSimSailingPage.Departure && call.SailsTo == hud.SailTo) (call.Act, call.IsTheFlight) = (null, true);
            return call;
        }

        /// <summary>Over another window than the Exchange: what is done on its board leads there, and what is done ashore leads out of the ship first.</summary>
        /// <returns>The id of the act that the call had before.</returns>
        private static string LeadToTheBoard(TacSimHudController hud, TacSimTradeCall call)
        {
            string id = call.Act?.Id;
            bool isAboard = hud.Trade.AboardDockedPortHint.Length > 0, isOfTheBoard = id == "call:lot" || id == "call:hold" || id == "call:shop";
            // Goods that are still to be bought at this port. On the board the amount is at hand, and here it is not.
            bool buysHere = call.Act == null && call._isHere && call.Wants != null && hud.PortOfTheBoard.Length > 0;
            if (isOfTheBoard || buysHere)
                call.Act = isAboard ? StepAshore(hud) : Local("exchange", "Open the Exchange", ToTheBoard(hud, id == "call:lot" ? null : call.Act?.Local));
            else if (call.Act == null && isAboard && call._isHere && call.IsDoneAshore) call.Act = StepAshore(hud);
            return id;
        }

        // ---- At the works -------------------------------------------------------------------------------------

        /// <summary>
        /// The same over the sections of the works. What the quest wants there is done with the act of the order itself, or opens the quote that it
        /// wants, and books nothing. The refit has its button on its own card, so there is none here beside it.
        /// </summary>
        internal static TacSimTradeCall OnWorks(TacSimHudController hud, TacSimWorksSection section, List<TacSimWorksOrder> open)
        {
            if (hud.Trade == null || hud.QuestJournal == null) return null;
            var call = Of(hud, TacSimTradeView.ForSale) ?? GoesOn(hud);
            if (call == null) return null;
            if (call.Case == TacSimTradeCallCase.Works) call.Act = ActAtTheWorks(hud, section, open, call);
            else if (call.Case == TacSimTradeCallCase.Refit) call.Act = section == TacSimWorksSection.CoopYard ? null : call.Act;
            else LeadToTheBoard(hud, call);
            // It is done outside of the window.
            if (call.Act?.Command == TacSimRecoverRig.Command) call.Act.After = hud.CloseTradeTerminal;
            return call;
        }

        private static TacSimAct ActAtTheWorks(TacSimHudController hud, TacSimWorksSection section, List<TacSimWorksOrder> open, TacSimTradeCall call)
        {
            var journal = hud.QuestJournal;
            var step = journal.WorksStepNow;
            // At another port it is the flight, and there is nothing to do while the works is busy.
            if (call.SailsTo != null) return call.Act;
            if (step == null || TacSimQuestProgress.IsWorksBusy(step) || journal.CollectsLater(step)) return null;
            if (hud.Works.State.Place.Where == TacSimWorksWhere.Aboard) return StepAshore(hud);
            if (step.Progress?.Stage == "order")
            {
                if (BooksForTheQuest(hud, section)) return null;
                int runs = Math.Max(1, step.Progress.Left);
                return Local("quote", $"Quote {runs} {(runs == 1 ? "run" : "runs")}", () => QuoteForTheQuest(hud, step));
            }
            bool collects = step.Progress?.Stage == "collect";
            var order = TacSimWorksOrders.OfTheQuest(open, one => collects ? one.Collect : one.Deliver);
            var act = collects ? order?.Collect : order?.Deliver;
            // Why it cannot be done stands under the order.
            if (act?.IsOn != true) return null;
            if (!TacSimWorksWords.IsOfRecipes(section) && section != TacSimWorksSection.Orders) return Local("orders", "Show the order", () => hud.OpenWorks(TacSimWorksSection.Orders));
            act = act.Copy();
            act.Kind = TacSimKitKind.Quest;
            if (!collects && order.Brings != null) act.Label = $"Deliver {order.Brings}";
            return act;
        }

        /// <summary>The quote of what the quest wants, for the player: an order for an organization does not count for it.</summary>
        private static void QuoteForTheQuest(TacSimHudController hud, MushQuestCheckpoint step)
        {
            hud.Works.State.For = null;
            hud.OpenWorks(hud.Works.State.SectionOf(step.Objective.Recipe), step.Objective.Recipe);
            if (hud.Works.State.Runs < step.Progress.Left) hud.Works.State.Ask(step.Objective.Recipe, step.Progress.Left);
        }

        /// <summary>
        /// Whether the quote that stands in this section is the one that the quest waits for, with all its runs. Then `Book` is the next step of the quest,
        /// and the band has no button beside it.
        /// </summary>
        internal static bool BooksForTheQuest(TacSimHudController hud, TacSimWorksSection section)
        {
            var (state, step) = (hud.Works.State, hud.QuestJournal?.WorksStepNow);
            if (step?.Progress?.Stage != "order" || step.Objective.Market != hud.PortOfTheBoard || state.Asked != step.Objective.Recipe || state.For != null) return false;
            return section == state.SectionOf(state.Asked) && state.Runs >= Math.Min(Math.Max(1, step.Progress.Left), state.MostRunsOf(state.Asked));
        }

        /// <summary>Opens the board, and there what the act would do on it. An amount is not picked: the player has not seen the board yet.</summary>
        private static Action ToTheBoard(TacSimHudController hud, Action then) => () =>
        {
            hud.SwitchTradeTerminalTab(TradeTerminalTab.Exchange);
            if (then != null) then();
            else hud.ShowFor(TacSimTradeView.ForSale);
        };

        /// <summary>None where nobody can step ashore now.</summary>
        private static TacSimAct StepAshore(TacSimHudController hud) =>
            hud.NoWayAshore != null ? null : new TacSimAct { Id = "call:ashore", Label = "Step ashore", Kind = TacSimKitKind.Way, Command = "+ship/leave" };

        /// <summary>A quest that trades nothing, and only goes on at a port or a landing site.</summary>
        private static TacSimTradeCall GoesOn(TacSimHudController hud)
        {
            if (!hud.TryResolveSailingQuestDestination(out var to)) return null;
            var journal = hud.QuestJournal;
            bool isHere = to.PortId == hud.PortOfTheBoard;
            string entry = journal.GetTrackedActiveQuest()?.NextRoomEntry;
            string prep = !isHere && journal.TryGetActiveSurfaceMiningStatus(out var mining) && !mining.MineDone ? journal.PrepLine(mining) : string.Empty;
            return new TacSimTradeCall
            {
                Case = TacSimTradeCallCase.GoesOn, Title = to.QuestTitle ?? string.Empty, _isHere = isHere, SailsTo = isHere ? null : to.PortId,
                Words = isHere ? "the quest goes on here" : $"the quest goes on at {to.PortLabel}{(string.IsNullOrEmpty(prep) ? string.Empty : Between + prep)}",
                Act = isHere ? ShowTheWay(hud, entry) : SailTo(hud, to.PortId),
            };
        }

        // ---- What it trades -----------------------------------------------------------------------------------

        private static TacSimTradeCall OfNeed(TacSimHudController hud, QuestTradeNeed need, List<QuestTradeNeed> all, TacSimTradeView view)
        {
            var trade = hud.Trade;
            var objective = need.Step?.Objective;
            if (hud.TryResolveExchangeHaulDestination(need, out var to)) return Haul(hud, need, all, to);
            if (need.CountsElsewhere(trade)) return AtAnotherPort(hud, need, objective.Market, need.WantsBuy);
            string from = objective?.Kind == "trade" ? objective.Origin : objective?.Market;
            // A part of the load that is at the port of its sale is sold before the rest is bought.
            bool sellsPart = need.WantsSell && Aboard(need, trade) > 0 && !need.IsSoldElsewhere(trade) && objective?.SalePort == hud.PortOfTheBoard;
            if (need.IsBoughtElsewhere(trade) && !sellsPart) return AtAnotherPort(hud, need, from, buys: true);
            // At sea there is no board, and what is still to be bought has its port all the same.
            if (trade.HasActiveVoyage && hud.PortOfTheBoard.Length == 0 && need.WantsBuy && (!need.WantsSell || need.IsBoughtFirst(trade)) && need.StillNeeded(trade) > 0 && !string.IsNullOrEmpty(from))
                return AtAnotherPort(hud, need, from, buys: true);

            var rows = trade.Listings.FindAll(row => need.MatchesListing(row, trade));
            bool isBought = need.WantsBuy && (!need.WantsSell || need.IsBoughtFirst(trade) || TacSimQuestProgress.IsBuying(need.Step) && objective.Origin == hud.PortOfTheBoard || rows.Exists(row => !row.IsWantedBid) || Aboard(need, trade) == 0 && rows.Count == 0);
            if (!isBought)
            {
                // At sea no port is here.
                string port = objective?.SalePort ?? string.Empty;
                bool isHere = port == hud.PortOfTheBoard;
                return port.Length == 0 || isHere && !need.IsSoldElsewhere(trade) ? Sell(hud, need, view)
                    : !isHere && Aboard(need, trade) >= need.TargetQuantity ? Haul(hud, need, all, new QuestDestinationHint(need.QuestTitle, port, PortName(port)))
                    : AtAnotherPort(hud, need, port, buys: false);
            }
            return Buy(hud, need, all, rows, view, string.Empty);
        }

        private static TacSimTradeCall Buy(TacSimHudController hud, QuestTradeNeed need, List<QuestTradeNeed> all, List<MarketListingRow> rows, TacSimTradeView view, string why)
        {
            var trade = hud.Trade;
            int left = need.StillNeeded(trade);
            var call = new TacSimTradeCall { Title = need.QuestTitle, _isHere = true };
            if (left == 0)
            {
                // The goods come aboard before the payment settles, and the step is met only after that.
                call.Words = need.Step?.Progress != null ? $"{NameOf(trade, need.CommoditySlug)}{Between}{TacSimQuestProgress.Count(need.Step)}"
                    : $"{Goods(trade, need.CommoditySlug, need.TargetQuantity)} aboard, the purchase is not recorded yet";
                return call;
            }
            call.Wants = need;
            string buy = $"buy {Goods(trade, need.CommoditySlug, left)}{why}", count = $"{Between}{CountOf(need, trade)}{Also(trade, need, all)}";
            bool onBoard = rows.Exists(row => !row.IsWantedBid);
            if (!onBoard)
            {
                // It can stand on a page that was not read. Then the shop is known, and the rows are not.
                bool byShop = view == TacSimTradeView.ForSale || view == TacSimTradeView.Wanted;
                var row = hud.OfferOf(need);
                if (row != null && trade.ShopNamed(row.Shop) is { } shop && !(byShop && trade.OpenShop != null))
                {
                    call.Case = TacSimTradeCallCase.AnotherShop;
                    call.Words = TacSimShops.QuestLine(trade, row, shop);
                    call.Act = Local("shop", "Open shop", () => hud.OpenShopOfTheQuest(shop.Id));
                    return call;
                }
                if (row == null && trade.ActiveVenue.Length > 0 && trade.Listings.Count > 0 && need.Step != null)
                {
                    // A port with shops trades all of its goods from each of its rooms.
                    if (trade.Shops.Count > 0 && !trade.NextAfterListingId.HasValue)
                    {
                        call.Words = $"{buy}{count}{Between}{(trade.OnlyPersons(need.CommoditySlug, buyers: false).Length > 0 ? "only a person sells it here now, and that does not count for the quest" : "nobody sells it here now")}";
                        return call;
                    }
                    // Of a run the room is where it is sold in the end.
                    string entry = need.ResolveVenueRoomEntry(), port = TacSimQuestJournal.InferStationPortFromRoomEntry(entry);
                    bool isAway = port != null && port != hud.PortOfTheBoard;
                    if (trade.Shops.Count == 0 && !need.WantsSell && need.FormatVenueHint() is { Length: > 0 } room && !(isAway && need.RoomEntry.Length == 0))
                    {
                        if (isAway) return AtAnotherPort(hud, need, port, buys: true);
                        call.Case = TacSimTradeCallCase.AnotherRoom;
                        call.Words = $"{buy} at the {room}{count}";
                        call.Act = ShowTheWay(hud, entry);
                        return call;
                    }
                }
                call.Words = buy + count;
                return call;
            }

            call.Words = buy + count;
            call.Trouble = need.InTheWay(trade, hud.QuestJournal.CargoToKeep());
            // A row over the board leads to the other shop then.
            if (view != TacSimTradeView.InHold && view != TacSimTradeView.Spreads && trade.OpenShop is { } open && !rows.Exists(row => row.Shop == open.Id)) return call;
            int lot = hud.QuestQuantityHere(need);
            long price = rows.Where(row => !row.IsWantedBid && row.Quantity > 0 && row.UnitPriceMinor > 0L).Select(row => row.UnitPriceMinor).DefaultIfEmpty(0L).Min();
            bool isPayable = trade.ShortText(price * lot).Length == 0;
            if (lot > 0 && isPayable)
            {
                // With that lot picked there is nothing more to set.
                if (view != TacSimTradeView.ForSale || hud.Exchange.IsMax || hud.Exchange.Lot != lot)
                    call.Act = Local("lot", $"Set the lot to {TacSimTradeWords.Count(lot)}", hud.SetTheLotOfTheQuest);
                else if (call.Trouble.Length > 0) call.Act = ShowTheHold(hud, view);
            }
            else if (call.Trouble.Length > 0) call.Act = ShowTheHold(hud, view);
            return call;
        }

        private static TacSimTradeCall Sell(TacSimHudController hud, QuestTradeNeed need, TacSimTradeView view)
        {
            var trade = hud.Trade;
            // An older server does not say at which port it is sold, and then the ship can be elsewhere here.
            bool isHere = hud.PortOfTheBoard.Length > 0 && !need.IsSoldElsewhere(trade);
            string sold = need.Step?.Progress is { } progress && progress.Have + progress.Pending > 0 ? Between + TacSimQuestProgress.Count(need.Step) : string.Empty;
            return new TacSimTradeCall
            {
                Case = TacSimTradeCallCase.Sell, Title = need.QuestTitle, _isHere = isHere,
                Words = $"sell {Goods(trade, need.CommoditySlug, need.TargetQuantity)}{(isHere ? " here" : string.Empty)}{Between}{AboardOf(need, trade)}{sold}",
                Act = isHere && Aboard(need, trade) > 0 ? ShowTheHold(hud, view) : null,
            };
        }

        private static TacSimTradeCall AtAnotherPort(TacSimHudController hud, QuestTradeNeed need, string port, bool buys)
        {
            var trade = hud.Trade;
            // The player is there, and the ship is not. What is bought or sold without her does not count. Or she is here and cleared to leave, and then her hold takes nothing
            // and sells nothing. Or only a person buys it here. An older server does not say where goods are bought, and then it is here.
            bool isHere = port == hud.PortOfTheBoard || string.IsNullOrEmpty(port);
            string where = isHere ? $"here{(buys ? trade.OnceInReach : need.WhyNotSoldHere(trade))}" : $"at {PortName(port)}";
            // To sell there she has to have something of it.
            return new TacSimTradeCall
            {
                Case = TacSimTradeCallCase.AnotherPort, Title = need.QuestTitle, _isHere = isHere,
                Words = $"{Goods(trade, need.CommoditySlug, buys ? need.StillNeeded(trade) : need.TargetQuantity)}, {(buys ? "bought" : "sold")} {where}{Between}{(buys ? CountOf(need, trade) : AboardOf(need, trade))}",
                Act = !isHere && (buys || Aboard(need, trade) > 0) ? SailTo(hud, port) : null, SailsTo = isHere ? null : port,
            };
        }

        private static TacSimTradeCall Haul(TacSimHudController hud, QuestTradeNeed need, List<QuestTradeNeed> all, QuestDestinationHint to)
        {
            var trade = hud.Trade;
            string unrecorded = need.IsPurchaseOpenIn(all) ? ", the purchase is not recorded yet" : string.Empty;
            bool isMarket = trade.ActiveVenue.Length > 0;
            string lacks = trade.HasActiveVoyage ? string.Empty : TacSimTradeTrip.LacksFor(trade, to.PortId);
            var supplies = hud.SuppliesOfTheQuest(trade.OpenShop?.Id);
            string aboard = $"{Goods(trade, need.CommoditySlug, need.TargetQuantity)} aboard for {to.PortLabel}{unrecorded}.", flight = lacks.Length > 0 ? $" The flight lacks {lacks}." : string.Empty;
            return new TacSimTradeCall
            {
                Case = TacSimTradeCallCase.Haul, Title = need.QuestTitle,
                Words = $"{aboard}{(isMarket ? " Do not sell it here." : string.Empty)}{flight}", _wordsElsewhere = aboard + flight,
                Act = SailTo(hud, to.PortId), SailsTo = to.PortId, Wants = supplies.Count > 0 ? supplies[0] : (QuestTradeNeed?)null,
            };
        }

        // ---- What else the tracked quest wants ----------------------------------------------------------------

        private static TacSimTradeCall OfTracked(TacSimHudController hud, MushActiveQuest quest, TacSimTradeView view)
        {
            var (trade, journal) = (hud.Trade, hud.QuestJournal);
            if (quest == null) return null;
            if (journal.TryGetRefitHoldReadiness(trade, out var hold)) return ForTheRefit(hud, quest, hold, view);
            if (hud.TryResolveRestock(quest, out var supplies))
            {
                var restock = supplies[0];
                var call = Buy(hud, restock, supplies, trade.Listings.FindAll(row => restock.MatchesListing(row, trade)), view, " before the flight");
                if (call.Case == TacSimTradeCallCase.Buy) call.Case = TacSimTradeCallCase.Restock;
                return call;
            }
            if (journal.IsQuestRigRecoveryRequired(quest))
            {
                string ore = TacSimQuestJournal.TryGetSurfaceMiningStatusForQuest(quest, out var mining) && mining.TargetOreSlug.Length > 0 ? NameOf(trade, mining.TargetOreSlug) : "ore";
                string order = TacSimRecoverRig.Command, busy = hud.RigProgress != null ? hud.RigProgress.WhyNot(order) : null;
                return new TacSimTradeCall
                {
                    Case = TacSimTradeCallCase.RecoverRig, Title = quest.Title, Words = $"the {ore} is still with the rig",
                    Act = new TacSimAct { Id = "call:rig", Label = "Recover rig", Kind = TacSimKitKind.Quest, Command = busy == null ? order : null, Reason = busy, GoesOnce = true },
                };
            }
            if (AtTheWorks(hud, quest) is { } works) return works;
            // The same words as those of a purchase that is not paid yet.
            if (TacSimQuestJournal.AllSoldOf(quest) is { } sold)
                return new TacSimTradeCall { Case = TacSimTradeCallCase.Sell, Title = quest.Title, Words = $"{NameOf(trade, sold.Objective.Commodity)}{Between}{TacSimQuestProgress.Count(sold)}" };
            return Record(hud, quest) ?? TurnIn(hud, quest);
        }

        /// <summary>What to do for an order at the works, in the words of the tracker, with the port of the works when that is another one.</summary>
        private static TacSimTradeCall AtTheWorks(TacSimHudController hud, MushActiveQuest quest)
        {
            var journal = hud.QuestJournal;
            if (TacSimQuestJournal.RecordsNext(quest) || !(journal.WorksStepNow is { } step)) return null;
            string words = journal.WorksWords(step), port = step.Objective.Market;
            words = char.ToLowerInvariant(words[0]) + words.Substring(1);
            bool isBusy = TacSimQuestProgress.IsWorksBusy(step), isAway = port != hud.PortOfTheBoard;
            if (isAway) words = isBusy ? words.Replace("the works", $"the works at {PortName(port)}") : $"{words} at {PortName(port)}";
            return new TacSimTradeCall
            {
                Case = TacSimTradeCallCase.Works, Title = quest.Title, Words = $"{words}{Between}{TacSimQuestProgress.Count(step)}", CountsDown = isBusy, SailsTo = isAway ? port : null,
                // The rule of the tracker for its button.
                Act = isBusy || journal.CollectsLater(step) ? null : isAway ? SailTo(hud, port) : journal.IsAtTheWorks ? Local("works", "Open works", hud.ShowTheWorks) : ShowTheWay(hud, step.RoomEntry),
            };
        }

        /// <summary>
        /// What was done is only met. The server records it in the room of the quest, or anywhere for a step of the tour, and until then nobody can
        /// turn it in.
        /// </summary>
        private static TacSimTradeCall Record(TacSimHudController hud, MushActiveQuest quest)
        {
            if (quest.CanFinishNow || quest.ReadyToFinish || !TacSimQuestJournal.RecordsNext(quest)) return null;
            bool isHere = quest.CanCheckNow;
            string port = isHere ? null : TacSimQuestJournal.InferStationPortFromRoomEntry(quest.NextRoomEntry);
            bool isAway = port != null && port != hud.PortOfTheBoard;
            string where = isHere ? " here" : string.IsNullOrEmpty(quest.NextRoomName) ? string.Empty : $" at the {quest.NextRoomName}{(isAway ? $", {PortName(port)}" : string.Empty)}";
            return new TacSimTradeCall
            {
                Case = TacSimTradeCallCase.Record, Title = quest.Title, _isHere = isHere, SailsTo = isAway ? port : null, Words = $"done, and still to be recorded{where}",
                // The page of the quest has the press that does it.
                Act = isHere ? Local("verify", "Verify", () => hud.OpenQuestPage(quest)) : isAway ? SailTo(hud, port) : ShowTheWay(hud, quest.NextRoomEntry),
            };
        }

        private static TacSimTradeCall ForTheRefit(TacSimHudController hud, MushActiveQuest quest, QuestRefitHoldReadiness hold, TacSimTradeView view)
        {
            var trade = hud.Trade;
            // What nobody has said is no empty hold.
            bool isKnown = trade.HasAuthoritativeStowage && trade.KnowsHoldMass || trade.CargoLots.Count > 0;
            if (isKnown && hold.Ready)
                return new TacSimTradeCall
                {
                    Case = TacSimTradeCallCase.Refit, Title = quest.Title, Words = "the hold is empty. The Co-op's yard says whether it refits the ship now.",
                    Act = Local("yard", "Show the Co-op yard", hud.JumpFromExchangeToRefitYard),
                };
            string left = trade.KnowsHoldMass ? $"{Between}{TacSimTradeWords.Thousands(trade.HoldMassKg)} t left" : string.Empty;
            var stays = TacSimHoldStays.Of(trade, hud.QuestJournal.CargoToKeep()).GroupBy(one => one.Why, one => NameOf(trade, one.Lot.GoodId, one.Lot.Label)).Select(same => $"{string.Join(", ", same)}: {same.Key}").ToList();
            return new TacSimTradeCall
            {
                Case = TacSimTradeCallCase.EmptyHold, Title = quest.Title,
                Words = $"empty the hold first{left}{(stays.Count > 0 ? $"{Between}\"Sell all\" leaves {string.Join("; ", stays)}" : string.Empty)}",
                Act = ShowTheHold(hud, view),
            };
        }

        private static TacSimTradeCall TurnIn(TacSimHudController hud, MushActiveQuest quest)
        {
            if (quest == null || !quest.CanFinishNow && !quest.ReadyToFinish) return null;
            bool isHere = quest.CanFinishNow || quest.TurnInHere;
            string port = isHere ? null : TacSimQuestJournal.InferStationPortFromRoomEntry(quest.NextRoomEntry);
            bool isAway = port != null && port != hud.PortOfTheBoard;
            string room = string.IsNullOrEmpty(quest.NextRoomName) ? string.Empty : quest.NextRoomName;
            string where = string.IsNullOrEmpty(quest.TurnInName) ? room.Length > 0 ? $" at the {room}" : isHere ? " here" : string.Empty
                : $" to {quest.TurnInName}{(room.Length > 0 ? $", {room}" : isHere ? " here" : string.Empty)}";
            return new TacSimTradeCall
            {
                Case = TacSimTradeCallCase.TurnIn, Title = quest.Title, _isHere = isHere, SailsTo = isAway ? port : null, Words = $"ready to turn in{where}{(isAway ? $", {PortName(port)}" : string.Empty)}",
                // It opens the page of the quest, where the closing words and the last press are.
                Act = isHere ? new TacSimAct { Id = "call:turn-in", Label = "Turn in", Kind = TacSimKitKind.Quest, Local = () => hud.OpenQuestPage(quest) }
                    : isAway ? SailTo(hud, port)
                    : ShowTheWay(hud, quest.NextRoomEntry),
            };
        }

        // ---- The acts -----------------------------------------------------------------------------------------

        private static TacSimAct Local(string id, string label, Action does) => new TacSimAct { Id = $"call:{id}", Label = label, Kind = TacSimKitKind.Way, Local = does };

        /// <summary>None where the hold stands already, and none for an empty one.</summary>
        private static TacSimAct ShowTheHold(TacSimHudController hud, TacSimTradeView view) =>
            view == TacSimTradeView.InHold || hud.Trade.CargoLots.Count == 0 ? null : Local("hold", "Show what is aboard", () => hud.ShowFor(TacSimTradeView.InHold));

        private static TacSimAct SailTo(TacSimHudController hud, string port) => hud.CanPlanTo(port) ? Local("sail", $"Sail to {PortName(port)}", () => hud.PlanTripTo(port)) : null;

        /// <summary>None in the room itself, none for a room at another port, and none where nobody can step ashore.</summary>
        private static TacSimAct ShowTheWay(TacSimHudController hud, string entry) =>
            hud.QuestJournal.LeadsTo(entry) ? Local("way", "Show the way", () => hud.ShowTheWayTo(entry)) : null;

        // ---- The words ----------------------------------------------------------------------------------------

        /// <summary>"metal ore" of "metal ore, run-of-mine", as the board has it.</summary>
        private static string NameOf(TacSimTradeAndShipState trade, string good, string label = null) => TacSimShops.ShortLabel(TacSimTradeWords.NameOf(trade, good, label, isAsset: false));

        private static string UnitOf(TacSimTradeAndShipState trade, string good) => trade.FindGoodByNameOrCode(good)?.LedgerUnit;

        private static string Goods(TacSimTradeAndShipState trade, string good, int amount) => TacSimTradeWords.Goods(amount, UnitOf(trade, good), NameOf(trade, good));

        private static int Aboard(QuestTradeNeed need, TacSimTradeAndShipState trade) => need.Aboard(trade);

        /// <summary>`0 of 5 t bought` as the server counts it, else what the client sees aboard.</summary>
        private static string CountOf(QuestTradeNeed need, TacSimTradeAndShipState trade) =>
            need.Step?.Progress != null ? TacSimQuestProgress.Count(need.Step) : AboardOf(need, trade);

        private static string AboardOf(QuestTradeNeed need, TacSimTradeAndShipState trade)
        {
            int aboard = Aboard(need, trade);
            string unit = UnitOf(trade, need.CommoditySlug);
            return aboard >= need.TargetQuantity ? $"{TacSimTradeWords.Amount(aboard, unit)} aboard" : $"{TacSimTradeWords.Count(aboard)} of {TacSimTradeWords.Amount(need.TargetQuantity, unit)} aboard";
        }

        /// <summary>` · also 10 crew-days of provisions`: what else of this quest is still to be bought at this port.</summary>
        private static string Also(TacSimTradeAndShipState trade, QuestTradeNeed need, List<QuestTradeNeed> all)
        {
            var more = (all ?? new List<QuestTradeNeed>()).Where(one => one.WantsBuy && !one.WantsSell && one.CommoditySlug != need.CommoditySlug && !one.CountsElsewhere(trade) && one.StillNeeded(trade) > 0)
                .Select(one => Goods(trade, one.CommoditySlug, one.StillNeeded(trade))).ToList();
            return more.Count == 0 ? string.Empty : $"{Between}also {string.Join(" and ", more)}";
        }

        private static string PortName(string port) => TacSimTradeAndShipState.FormatArrivalPortDisplayName(port);
    }
}
