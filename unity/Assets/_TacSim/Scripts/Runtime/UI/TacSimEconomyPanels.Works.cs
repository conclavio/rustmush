using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The works, the yard, the fitting shop and the register on the Industry tab (doc 53 unit CL.36). What their lines say is
    /// in <see cref="TacSimWorksDesk"/> and <see cref="TacSimCoreDesk"/>, and here is what they ask for and what a press does.
    /// The twins are `WorksDesk.svelte` and `CoreDesk.svelte`.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private readonly PortFeedPane _frontsFeed = new PortFeedPane(TacSimBayDesk.Feed, "facilities");
        private readonly PortFeedPane _ordersFeed = new PortFeedPane(TacSimBayDesk.Feed, "orders");
        private readonly PortFeedPane _recipeFeed = new PortFeedPane(TacSimBayDesk.Feed, "recipes");
        private readonly PortFeedPane _coreFeed = new PortFeedPane(TacSimBayDesk.Feed, "core_shop");
        private readonly PortFeedPane _registerFeed = new PortFeedPane("port.operations", "end_user");
        private static readonly JsonNode EveryOrder = TacSimWorksDesk.EveryOrder();
        private readonly TacSimSentWords _sentOrder = new TacSimSentWords((_, _) => new List<string>());
        private readonly TacSimSentWords _sentCore = new TacSimSentWords((_, _) => new List<string>());
        private readonly TacSimSentWords _sentRegister = new TacSimSentWords((_, _) => new List<string>());
        /// <summary>The recipe that the player asks about, and how many runs of it. Null for none.</summary>
        private JsonNode _quoteAsks;
        private bool _coreShopOpen;
        private bool _finishedOpen;
        /// <summary>What the player has written of a private offer of a core.</summary>
        private string _offerCore = string.Empty, _offerBuyer = string.Empty, _offerCredits = string.Empty;

        /// <summary>The run that is on its way is that of COLLECT ALL. No other act on an order goes out until it is over.</summary>
        private bool IsCollecting => _collects &= BatchQueue.IsInFlight;
        private bool _collects;

        private ActDesk OrderActs => new ActDesk { View = () => _ordersFeed.View("orders"), Refresh = RefreshWorks, Sent = _sentOrder };
        private ActDesk CoreActs => new ActDesk { View = () => _coreFeed.View("core_shop"), Refresh = RefreshCoreShop, Sent = _sentCore };
        private ActDesk RegisterActs => new ActDesk { View = () => _registerFeed.View("end_user"), Refresh = RefreshCoreShop, Sent = _sentRegister };

        /// <summary>What the supply card reads: what the open orders lack, null while they were not read.</summary>
        private List<TacSimOrderFacts> OpenOrders => TacSimWorksDesk.FactsOfOrders(_ordersFeed.View("orders").Data);
        /// <summary>What the order takes that the player asks about.</summary>
        private TacSimOrderFacts QuoteTakes => _quoteAsks != null ? TacSimWorksDesk.QuoteFacts(_recipeFeed.View("recipes").Data) : null;

        private void FollowWorks(bool onScreen, PortFeedStore feeds)
        {
            _frontsFeed.Follow(onScreen, feeds);
            _ordersFeed.Follow(onScreen, feeds, EveryOrder);
            _recipeFeed.Follow(onScreen && _quoteAsks != null, feeds, _quoteAsks);
            _coreFeed.Follow(onScreen && _coreShopOpen, feeds);
            _registerFeed.Follow(onScreen && _coreShopOpen, feeds);
        }

        /// <summary>The fronts, and what an order takes, change without a hint.</summary>
        private void RefreshWorks() => _feedsHere?.Refresh(TacSimBayDesk.Feed, "facilities", "orders", "recipes");

        /// <summary>Nobody tells of a change in the register, and whether a Class III core can be ordered hangs on it.</summary>
        private void RefreshCoreShop()
        {
            _feedsHere?.Refresh(TacSimBayDesk.Feed, "core_shop");
            _feedsHere?.Refresh("port.operations", "end_user");
        }

        /// <summary>What the desks can do depends on what is in the hold and on where the player is, and no hint tells of that.</summary>
        public void RefreshIndustryDesks()
        {
            RefreshBay();
            RefreshWorks();
            _feedsHere?.Refresh(TacSimBayDesk.Feed, "core_shop");
        }

        public void SetCoreShopOpen(bool open)
        {
            _coreShopOpen = open;
            FollowWorks(_ordersFeed.IsShown, _feedsHere);
            RebuildIndustryOrderCards(_lastIndustryEchoLines);
        }

        /// <summary>Shows what an order of it takes, with its price. The order is booked there.</summary>
        public void AskQuote(string recipe, int quantity)
        {
            _quoteAsks = TacSimWorksDesk.OfRecipe(recipe, quantity);
            FollowWorks(_ordersFeed.IsShown, _feedsHere);
            RebuildIndustryOrderCards(_lastIndustryEchoLines);
        }

        /// <summary>The Market screen and the Mind Workshop have what the desks of raw replies had.</summary>
        private static void OpenMindTerminal(MindTerminalTab tab)
        {
            var terminal = TacSimMindTerminal.ActiveInstance;
            if (terminal == null) return;
            terminal.SetTerminalOpen(true);
            terminal.SwitchTab(tab);
        }

        private void ForgetWorks()
        {
            _quoteAsks = null;
            _coreShopOpen = false;
            _finishedOpen = false;
            _offerCore = _offerBuyer = _offerCredits = string.Empty;
            _sentOrder.Forget();
            _sentCore.Forget();
            _sentRegister.Forget();
        }

        /// <summary>What the desks and the cards beside them are drawn from.</summary>
        private string WorksDrawnFrom()
        {
            string Of(PortSectionView view) => $"{view.Notice}\n{view.Data?.ToJson()}";
            var orders = _ordersFeed.View("orders");
            var shop = _coreFeed.View("core_shop");
            var register = _registerFeed.View("end_user");
            return string.Join("\n", _ordersFeed.IsShown, _coreShopOpen, _finishedOpen, _quoteAsks?.ToJson(), Of(_frontsFeed.View("facilities")), Of(orders), Of(_recipeFeed.View("recipes")),
                Of(shop), Of(register), _sentOrder.IsOut(orders), _sentCore.IsOut(shop), _sentRegister.IsOut(register));
        }

        private GameObject DeskHead(string title, Action refresh, DeskSheet on = null)
        {
            var head = BayRow(title, new Color(0.10f, 0.22f, 0.34f, 0.96f), 92f, FontStyle.Bold, on: on);
            PlaceBayButton(CreateButton(head.transform, "REFRESH", new Color(0.16f, 0.36f, 0.48f), refresh), -86f, -6f);
            return head;
        }

        private void DrawGroup(TacSimBayGroup group, ActDesk of)
        {
            BayRow(group.Title, new Color(0.10f, 0.20f, 0.30f, 0.95f), style: FontStyle.Bold, on: of.On);
            foreach (var line in group.Lines) DrawBayLine(line, of);
        }

        private void DrawWorksDesk()
        {
            if (!_ordersFeed.IsShown) return;
            DeskHead("[WORKS & YARD]", RefreshWorks);
            var fronts = _frontsFeed.View("facilities");
            if (fronts.Notice != null) BayRow(fronts.Notice, Color.clear);
            if (fronts.Data != null) DrawGroup(TacSimWorksDesk.FrontsOf(fronts.Data, fronts.Frame), OrderActs);
            if (_quoteAsks != null)
            {
                var recipe = _recipeFeed.View("recipes");
                if (recipe.Notice != null) BayRow(recipe.Notice, Color.clear);
                if (recipe.Data != null)
                {
                    var (row, front) = TacSimWorksDesk.QuotedRow(recipe.Data);
                    DrawGroup(TacSimWorksDesk.QuoteOf(row, front, fronts.Data != null ? fronts.Data[front] : JsonNode.Null, ResolveIndustryOrg()), OrderActs);
                }
            }
            var orders = _ordersFeed.View("orders");
            if (orders.Notice != null) BayRow(orders.Notice, Color.clear);
            if (orders.Data == null) return;
            var ready = TacSimWorksDesk.Collects(orders.Data);
            if (ready.Count > 1)
            {
                var all = BayRow($"{ready.Count} orders are ready to collect.", new Color(0.10f, 0.30f, 0.22f, 0.96f), 130f);
                // Each goes out when the server has answered the one before it.
                bool isOut = _sentOrder.IsOut(orders);
                var collect = CreateButton(all.transform, isOut ? "SENT" : $"COLLECT ALL ({ready.Count})", new Color(0.56f, 0.38f, 0.12f), () =>
                {
                    if (_sentOrder.IsOut(_ordersFeed.View("orders")) || WaitsForRun()) return;
                    _collects = true;
                    BatchQueue.Enqueue(ready, command => _emitCommand?.Invoke(command), RefreshWorks, (reason, dropped) =>
                    {
                        ShowConfirmText($"Stopped: {reason} Not sent: {dropped}.");
                        RefreshWorks();
                    });
                    RefreshWorks();
                    _sentOrder.Send(OneBatch(ready), _ordersFeed.View("orders"), () => { });
                    RebuildIndustryOrderCards(_lastIndustryEchoLines);
                });
                collect.interactable = !isOut;
                PlaceBayButton(collect, -126f, -6f);
            }
            var groups = TacSimWorksDesk.OrdersOf(orders.Data);
            foreach (var group in groups.Where(group => _finishedOpen || group.Title != TacSimWorksDesk.Finished)) DrawGroup(group, OrderActs);
            if (!groups.Exists(group => group.Title == TacSimWorksDesk.Finished)) return;
            var done = BayRow(TacSimWorksDesk.Finished, Color.clear, 92f);
            PlaceBayButton(CreateButton(done.transform, _finishedOpen ? "HIDE" : "SHOW", new Color(0.18f, 0.36f, 0.50f), () =>
            {
                _finishedOpen = !_finishedOpen;
                RebuildIndustryOrderCards(_lastIndustryEchoLines);
            }), -86f, -6f);
        }

        private void DrawCoreDesk()
        {
            if (!_coreFeed.IsShown) return;
            DeskHead("[GOVERNED CORE SHOP]", RefreshCoreShop);
            var register = _registerFeed.View("end_user");
            if (register.Notice != null) BayRow(register.Notice, Color.clear);
            if (register.Data != null) DrawGroup(TacSimCoreDesk.RegisterOf(register.Data), RegisterActs);
            var shop = _coreFeed.View("core_shop");
            if (shop.Notice != null) BayRow(shop.Notice, Color.clear);
            if (shop.Data == null) return;
            foreach (var group in TacSimCoreDesk.Of(shop.Data, shop.Frame["now_ic"].IsNumber ? shop.Frame.Long("now_ic") : (long?)null)) DrawGroup(group, CoreActs);

            BayRow("Offer a core to one player", new Color(0.10f, 0.20f, 0.30f, 0.95f), style: FontStyle.Bold);
            DrawForm("CoreOfferComposerCard",
                ("#core, or #ship with hers", _offerCore, typed => _offerCore = typed), ("Buyer", _offerBuyer, typed => _offerBuyer = typed), ("Price (cr)", _offerCredits, typed => _offerCredits = typed));
            DrawBayLine(TacSimCoreDesk.OfferOf(shop.Data, _offerCore, _offerBuyer, _offerCredits), CoreActs);
        }

        /// <summary>Tells of a command of a card that opened a desk here in place of going to the server.</summary>
        internal event Action<string> OpenedInPlaceOf;

        internal string AskedQuoteForTests => _quoteAsks == null ? string.Empty : $"{_quoteAsks.Str("recipe")} x{_quoteAsks.Str("quantity")}";

        internal void WriteCoreOfferForTests(string core, string buyer, string credits)
        {
            (_offerCore, _offerBuyer, _offerCredits) = (core, buyer, credits);
            RebuildIndustryOrderCards(_lastIndustryEchoLines);
        }

        /// <summary>The recipe and the runs of a `+works/quote` that a card of the profit advisor has, or null for another command.</summary>
        internal static (string Recipe, int Quantity)? QuotedIn(string command)
        {
            var asks = Regex.Match(command ?? string.Empty, @"^\+(?:works|yard)/quote (\S+)(?: (\d+))?$");
            return asks.Success ? (asks.Groups[1].Value, asks.Groups[2].Success ? int.Parse(asks.Groups[2].Value) : 1) : ((string, int)?)null;
        }
    }
}
