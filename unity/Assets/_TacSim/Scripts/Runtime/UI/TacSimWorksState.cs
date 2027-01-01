using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using static TacSim.UI.TacSimBayDesk;

namespace TacSim.UI
{
    /// <summary>Where the player is for the works, by the answer of the works itself.</summary>
    internal enum TacSimWorksWhere
    {
        Loading, NoAnswer,
        /// <summary>The server refused, and <see cref="TacSimWorksPlace.Words"/> is its line.</summary>
        Refused,
        /// <summary>At a port. Whether it has a works and a yard is another question.</summary>
        Here,
        /// <summary>Aboard a ship that lies at this port: the works takes its orders in the port.</summary>
        Aboard,
        /// <summary>On a pad, under way, or at no place that has a port.</summary>
        Nowhere
    }

    internal readonly struct TacSimWorksPlace
    {
        internal readonly TacSimWorksWhere Where;
        /// <summary>The venue word of the port, such as `ceres`. Empty but for <see cref="TacSimWorksWhere.Here"/>.</summary>
        internal readonly string Port;
        /// <summary>The name of the port, also aboard.</summary>
        internal readonly string Name;
        /// <summary>Why there is no answer, in the words of the server or of the connection.</summary>
        internal readonly string Words;

        internal TacSimWorksPlace(TacSimWorksWhere where, string port = null, string name = null, string words = null) => (Where, Port, Name, Words) = (where, port ?? string.Empty, name ?? string.Empty, words);
    }

    /// <summary>An organization that the player can book an order for, by the server's own gate.</summary>
    internal readonly struct TacSimWorksHouse
    {
        internal readonly string Id, Name;
        /// <summary>Why it may not order now, or null when it may.</summary>
        internal readonly string Refused;
        /// <summary>The booking fee that would be held: 0 for a house that orders at its own works. Null while it may not order.</summary>
        internal readonly long? HeldMinor;

        internal TacSimWorksHouse(string id, string name, string refused, long? heldMinor) => (Id, Name, Refused, HeldMinor) = (id, name, refused, heldMinor);
    }

    /// <summary>
    /// What the works and the yard say to the player, for every part of the tab that shows some of it: the port, its two fronts, its recipes, the orders,
    /// and the quote that the player asked for. It reads the feeds and draws nothing. An answer of another port than the one where the player is now is
    /// no answer: the recipes of one port never stand at the next one.
    /// </summary>
    internal sealed class TacSimWorksState
    {
        /// <summary>A typed amount is asked for so long after the last key.</summary>
        internal const float TypedWait = 0.3f;
        /// <summary>After an act the works is asked once more: the first answer can be older than what the act did.</summary>
        internal const float AgainAfter = 3f;
        /// <summary>So long after a booking the order is waited for. The first list of the orders can be older than the booking.</summary>
        internal const float BookingWait = 8f;
        /// <summary>The id of the act that books the quote for the player, or for the organization that they picked. An order out of a treasury is `fund:` with its number.</summary>
        internal const string BookId = "book", FundId = "fund:";
        private const string Feed = "port.industry", Facilities = "facilities", Recipes = "recipes", OrdersSection = "orders";
        internal const string DidNotSayWhether = "The server did not say whether you can.";

        private readonly Func<TacSimTradeAndShipState> _trade;
        private readonly Func<MushQuestCheckpoint> _step;
        // One request for both, since neither has a parameter. The finished orders make the orders one of their own.
        private readonly PortFeedPane _port = new PortFeedPane(Feed, Facilities, Recipes);
        private readonly PortFeedPane _orders = new PortFeedPane(Feed, OrdersSection);
        private readonly PortFeedPane _quote = new PortFeedPane(Feed, Recipes);
        // A pane compares its parameters by reference, so they are made once.
        private static readonly JsonNode EveryOrder = TacSimWorksDesk.EveryOrder();
        private readonly Dictionary<string, string> _phaseThen = new Dictionary<string, string>();
        private PortFeedStore _feeds;
        private bool _isShown;
        private JsonNode _asks;
        private string _venue;
        private JsonNode _facilitiesThen, _recipesThen, _ordersThen;
        private PortSectionView _readFacilities, _readRecipes, _readOrders, _readQuote, _lastQuote;
        private JsonNode _ordersFrame;
        private float _ordersAt, _askAt = float.MaxValue, _againAt = float.MaxValue;
        private bool _picksRuns;
        /// <summary>House is the name of the organization whose treasury pays, or null: then the player books it.</summary>
        private (string Recipe, List<string> Before, string By, string House, float Until)? _booking;
        /// <summary>How many runs the quest still wanted when the last booking went out.</summary>
        private int? _leftThen;
        private readonly Action _changed;
        private string _for;
        private Dictionary<TacSimWorksSection, List<TacSimWorksRecipe>> _bySection;

        /// <param name="trade">What is in the hold, and where the player and the ship are.</param>
        /// <param name="step">The step of the tracked quest that waits for the works, or null: `() => hud.QuestJournal.TrackedWorksStep`.</param>
        /// <param name="isOut">Whether the act with this id is still on its way.</param>
        /// <param name="changed">A row has to say something else now, such as what the server has against an act.</param>
        internal TacSimWorksState(Func<TacSimTradeAndShipState> trade, Func<MushQuestCheckpoint> step, Func<string, bool> isOut, Action changed)
        {
            (_trade, _step, _changed) = (trade, step, changed);
            // The desk takes a booking for over with the first list of the orders, and its refusal can come after that.
            Refusals = new TacSimActRefusals(id => isOut(id) || IsBooking(id), changed);
            Refusals.Later(TacSimWorksWords.OrderOfLine);
        }

        /// <summary>What the server says against the acts of the tab, at once and late.</summary>
        internal TacSimActRefusals Refusals { get; }

        // ---- The feeds --------------------------------------------------------------------------------------------------

        /// <summary>In every frame: asks when the tab comes onto the screen, when the player is at another port, and when another quote is wanted.</summary>
        internal void Follow(bool onScreen, PortFeedStore feeds)
        {
            (_isShown, _feeds) = (onScreen, feeds);
            FollowThePort();
            _port.Follow(onScreen, feeds);
            _orders.Follow(onScreen, feeds, EveryOrder);
            if (Time.unscaledTime >= _askAt) AskNow();
            _quote.Follow(onScreen && _asks != null, feeds, _asks);
            if (Time.unscaledTime < _againAt) return;
            _againAt = float.MaxValue;
            if (onScreen) Refresh();
        }

        /// <summary>
        /// No section tells by itself that the player is at another port: they have no number for it. What was held until then is dropped, and a new
        /// answer that is already of this port stays.
        /// </summary>
        private void FollowThePort()
        {
            if (!(_trade() is { KnowsPort: true } trade) || trade.ActiveVenue == _venue) return;
            bool isFirst = _venue == null;
            _venue = trade.ActiveVenue;
            bool IsOfAnother(PortSectionView view) => view.Data != null && (view.Frame["venue"].AsString(null) ?? string.Empty) != _venue;
            var (facilities, recipes, orders) = (_port.View(Facilities), _port.View(Recipes), _orders.View(OrdersSection));
            if (!IsOfAnother(facilities) && !IsOfAnother(recipes) && !IsOfAnother(orders)) return;
            (_facilitiesThen, _recipesThen, _ordersThen) = (IsOfAnother(facilities) ? facilities.Data : null, IsOfAnother(recipes) ? recipes.Data : null, IsOfAnother(orders) ? orders.Data : null);
            _bySection = null;
            if (!isFirst) DropQuote();
            Refresh();
        }

        private static PortSectionView Fresh(PortSectionView view, JsonNode then) => then != null && ReferenceEquals(view.Data, then) ? PortSectionView.Loading : view;
        private PortSectionView FacilitiesView => Fresh(_port.View(Facilities), _facilitiesThen);
        private PortSectionView RecipesView => Fresh(_port.View(Recipes), _recipesThen);

        /// <summary>Takes in what the feeds brought.</summary>
        /// <returns>Whether anything of it is new.</returns>
        internal bool Read()
        {
            var (facilities, recipes, orders, quote) = (FacilitiesView, RecipesView, Orders, Quote);
            if (ReferenceEquals(facilities, _readFacilities) && ReferenceEquals(recipes, _readRecipes) && ReferenceEquals(orders, _readOrders) && ReferenceEquals(quote, _readQuote)) return false;
            if (!ReferenceEquals(recipes, _readRecipes)) _bySection = null;
            (_readFacilities, _readRecipes, _readOrders, _readQuote) = (facilities, recipes, orders, quote);
            if (orders.Frame != null && !ReferenceEquals(orders.Frame, _ordersFrame)) (_ordersFrame, _ordersAt) = (orders.Frame, Time.unscaledTime);
            if (quote.Data != null) _lastQuote = quote;
            SettleBooking();
            ForgetWhatChanged();
            KeepTheHouse();
            return true;
        }

        private void Refresh() => _feeds?.Refresh(Feed, Facilities, Recipes, OrdersSection);

        /// <summary>Asks the server again for all of it: after an act, for `Refresh`, and when the hold or the place of the player is another one.</summary>
        internal void AskAgain()
        {
            if (_isShown) Refresh();
        }

        /// <summary>An act of the tab went out: the works is asked now, and once more a little later.</summary>
        internal void Went()
        {
            AskAgain();
            _againAt = Time.unscaledTime + AgainAfter;
        }

        /// <summary>Another character plays.</summary>
        internal void Forget()
        {
            DropQuote();
            (_venue, _facilitiesThen, _recipesThen, _ordersThen) = (null, null, null, null);
            (_readFacilities, _readRecipes, _readOrders, _readQuote) = (null, null, null, null);
            (_bySection, _ordersFrame, _for, _picksRuns, Runs) = (null, null, null, false, 1);
            _againAt = float.MaxValue;
            _phaseThen.Clear();
            Refusals.Forget();
        }

        // ---- The port and its fronts ------------------------------------------------------------------------------------

        internal TacSimWorksPlace Place
        {
            get
            {
                var view = FacilitiesView;
                switch (view.State)
                {
                    case PortSectionState.Loading: return new TacSimWorksPlace(TacSimWorksWhere.Loading);
                    case PortSectionState.NoAnswer: return new TacSimWorksPlace(TacSimWorksWhere.NoAnswer, words: view.Notice);
                    case PortSectionState.Refused: return new TacSimWorksPlace(TacSimWorksWhere.Refused, words: view.Notice);
                    case PortSectionState.NotHere: return new TacSimWorksPlace(TacSimWorksWhere.Nowhere);
                }
                string venue = view.Frame["venue"].AsString(null), aboard = view.Frame["aboard_docked_port_name"].AsString(null);
                if (!string.IsNullOrEmpty(venue)) return new TacSimWorksPlace(TacSimWorksWhere.Here, venue, view.Frame.Str("port_name", venue));
                return string.IsNullOrEmpty(aboard) ? new TacSimWorksPlace(TacSimWorksWhere.Nowhere) : new TacSimWorksPlace(TacSimWorksWhere.Aboard, name: aboard);
            }
        }

        /// <summary>The row of the works or the yard at this port, or null: the port has none, or nobody has said (<see cref="IsKnown"/>).</summary>
        internal JsonNode Front(string front) => FacilitiesView.Data is { } data && data[front] is { IsObject: true } row ? row : null;
        /// <summary>Whether the server has said if the port has this front.</summary>
        internal bool IsKnown(string front) => FacilitiesView.Data is { } data && data.ContainsKey(front);

        /// <summary>Whether this port takes orders of a section: for the heavy yard the yard has to be one.</summary>
        internal bool Has(TacSimWorksSection section) => TacSimWorksWords.FrontOf(section) is { } front && Front(front) is { } row && (section != TacSimWorksSection.HeavyYard || Is(row, "is_heavy_yard", true));

        // ---- The recipes ------------------------------------------------------------------------------------------------

        private Dictionary<TacSimWorksSection, List<TacSimWorksRecipe>> BySection => _bySection ??= Sorted();

        private Dictionary<TacSimWorksSection, List<TacSimWorksRecipe>> Sorted()
        {
            var sections = new Dictionary<TacSimWorksSection, List<TacSimWorksRecipe>>();
            if (!(RecipesView.Data is { } data)) return sections;
            foreach (string front in new[] { TacSimWorksWords.WorksFront, TacSimWorksWords.YardFront })
                foreach (var row in TacSimFeedWords.Rows(data[front]))
                {
                    string id = row.Str("recipe");
                    var outputs = GoodsOf(row["outputs"]);
                    var section = TacSimWorksWords.SectionOf(front, Is(row, "requires_heavy_yard", true), outputs?.FirstOrDefault().Good);
                    if (!sections.TryGetValue(section, out var list)) sections.Add(section, list = new List<TacSimWorksRecipe>());
                    list.Add(new TacSimWorksRecipe
                    {
                        Id = id, Name = TacSimWorksWords.NameOf(id), Front = front, Section = section, Row = row, Inputs = GoodsOf(row["inputs"]), Outputs = outputs,
                        WorkUnits = (int?)Number(row, "work_units"), FeeMinor = Number(row, "fee_minor"), MostRuns = (int?)Number(row, "max_order_qty"),
                    });
                }
            return sections;
        }

        private static IReadOnlyList<TacSimWorksGood> GoodsOf(JsonNode lines) => ListOf(lines)?.Select(line => new TacSimWorksGood(line.Str("good"), line.Str("good_label", line.Str("good")), line.Long("units"))).ToList();

        /// <summary>The recipes of a section at this port, in the order of the feed. Empty while nobody has said them, and where the front is missing (<see cref="TacSimWorksWords.OfReference"/> has those).</summary>
        internal IReadOnlyList<TacSimWorksRecipe> RecipesOf(TacSimWorksSection section) => BySection.TryGetValue(section, out var list) ? list : (IReadOnlyList<TacSimWorksRecipe>)Array.Empty<TacSimWorksRecipe>();

        /// <summary>A recipe of this port by its word, or null.</summary>
        internal TacSimWorksRecipe RecipeOf(string id) => id == null ? null : BySection.Values.SelectMany(list => list).FirstOrDefault(recipe => recipe.Id == id);

        /// <summary>The section of a recipe: where this port has it, and else where the reference puts it. Null for one that nobody knows.</summary>
        internal TacSimWorksSection? SectionOf(string recipe) => RecipeOf(recipe)?.Section ?? TacSimWorksWords.SectionOf(recipe);

        /// <summary>
        /// How many things a section lists, for the sidebar. Null while nobody has said it, where the port lacks the front, and for a section that has
        /// nothing to count: none of these is 0.
        /// </summary>
        internal int? CountOf(TacSimWorksSection section)
        {
            if (section == TacSimWorksSection.Orders) return Orders.Data != null ? (int?)Number(Orders.Frame, "open_contract_count") : null;
            if (!Has(section) || !(RecipesView.Data is { } data) || ListOf(data[TacSimWorksWords.FrontOf(section)]) == null) return null;
            return RecipesOf(section).Count;
        }

        /// <summary>The recipes as the feed has them, for a list that says itself why there are none.</summary>
        internal PortSectionView Catalog => RecipesView;

        // ---- The orders -------------------------------------------------------------------------------------------------

        /// <summary>The orders of the player and of the organizations that they act for, the finished ones too.</summary>
        internal PortSectionView Orders => Fresh(_orders.View(OrdersSection), _ordersThen);
        internal IReadOnlyList<JsonNode> Open => TacSimFeedWords.Rows(Orders.Data).Where(TacSimWorksWords.IsOpen).ToList();
        /// <summary>How much game time has passed since the server sent the orders.</summary>
        internal double PassedIcSecs => Math.Max(0d, Time.unscaledTime - _ordersAt) * TacSimIcRate.Now;

        /// <summary>What the works said late about this order, or null. It stands until the next press on the order, or until its state is another one.</summary>
        internal string LateRefusal(string order) => Refusals.LateOf(order);

        /// <summary>A line of the log. The phase of an order that it names is noted, so that the line goes when that has changed.</summary>
        internal void Hear(in TacSimLogLine line)
        {
            if (line.Source == LogSource.System && TacSimWorksWords.OrderOfLine(line.Plain) is { } order) _phaseThen[order] = PhaseOf(order);
            string refused = Refusals.Hear(line);
            // The words go with the next press anywhere, and the booking is over all the same.
            if (refused == null || _booking?.By != refused) return;
            _booking = null;
            _changed();
        }

        private string PhaseOf(string order) => TacSimFeedWords.Rows(Orders.Data).Find(row => Said(row, "id") == order)?.Str("phase", null);

        private void ForgetWhatChanged()
        {
            if (Orders.Data == null) return;
            foreach (string order in _phaseThen.Keys.ToList())
            {
                string phase = PhaseOf(order);
                if (phase == _phaseThen[order]) continue;
                // It was heard before the order was read.
                if (_phaseThen[order] == null)
                {
                    _phaseThen[order] = phase;
                    continue;
                }
                _phaseThen.Remove(order);
                Refusals.Forget(order);
            }
        }

        /// <summary>An act goes out, by its id such as `order:172:deliver`. Called before its lines are sent.</summary>
        internal void Pressed(string actId, string lines)
        {
            Refusals.Went(actId, lines);
            string[] parts = (actId ?? string.Empty).Split(':');
            if (parts.Length < 3 || parts[0] != "order") return;
            _phaseThen.Remove(parts[1]);
            Refusals.Forget(parts[1]);
        }

        // ---- The quote --------------------------------------------------------------------------------------------------

        /// <summary>The recipe whose quote is open, or null while the player has picked none. Nothing is picked for them.</summary>
        internal string Asked { get; private set; }
        /// <summary>How many runs of it the player wants.</summary>
        internal int Runs { get; private set; } = 1;
        /// <summary>The organization that the order is for, by its id, or null for the player.</summary>
        internal string For
        {
            get => _for;
            set
            {
                string to = string.IsNullOrEmpty(value) ? null : value;
                // An order out of a treasury has the organization in its id.
                if (to != _for) Refusals.Turned(BookId);
                _for = to;
            }
        }

        /// <summary>The order that the last `Book` made, by its number, until the player asks for another quote.</summary>
        internal string BookedOrder { get; private set; }

        /// <summary>
        /// The organization whose treasury was asked for the order, by its name, until the player asks for another quote or the order is there
        /// (<see cref="BookedOrder"/>). The server takes the money at once, and the agent of the organization books the order later. Null while it is on its
        /// way, while the card is for somebody else, and for an order that the player books.
        /// </summary>
        internal string FundedBy => _booking is { House: { } house } booking && booking.By == FundId + _for && !IsBooking(booking.By) ? house : null;

        /// <summary>The quote was ordered, so the card has no button for a second one.</summary>
        internal bool IsOrdered => BookedOrder != null || FundedBy != null;

        /// <summary>The most runs that one order of this recipe takes: what the port says, and else what the reference knows of a hull. 1 while nobody has said it.</summary>
        internal int MostRunsOf(string recipe) => Math.Max(1, RecipeOf(recipe)?.MostRuns ?? 1);

        /// <summary>Opens the quote of a recipe, or of another number of runs of it.</summary>
        /// <param name="runs">What the player picked. Null: what they picked before, as far as this recipe allows it, and else what the quest still wants of it, or 1.</param>
        internal void Ask(string recipe, int? runs = null)
        {
            if (string.IsNullOrEmpty(recipe)) return;
            if (recipe != Asked) _lastQuote = null;
            if (runs != null) _picksRuns = true;
            int asks = Mathf.Clamp(runs ?? (_picksRuns ? Runs : WantedOf(recipe)), 1, MostRunsOf(recipe));
            if (recipe != Asked || asks != Runs) Refusals.Turned(BookId, FundId);
            (Asked, Runs, BookedOrder, _booking) = (recipe, asks, null, null);
            AskNow();
        }

        /// <summary>The player types an amount: the number stands at once, and the server is asked when no more keys come.</summary>
        internal void TypeRuns(int runs)
        {
            if (Asked == null) return;
            _picksRuns = true;
            runs = Mathf.Clamp(runs, 1, MostRunsOf(Asked));
            if (runs != Runs) Refusals.Turned(BookId);
            Runs = runs;
            _askAt = Time.unscaledTime + TypedWait;
        }

        private int WantedOf(string recipe) => _step() is { } step && step.Objective.Recipe == recipe && step.Progress?.Stage == "order" && step.Progress.Left > 0 ? step.Progress.Left : 1;

        private void AskNow()
        {
            _askAt = float.MaxValue;
            if (Asked == null) return;
            if (_asks == null || _asks.Str("recipe") != Asked || _asks.Long("quantity") != Runs) _asks = TacSimWorksDesk.OfRecipe(Asked, Runs);
            _quote.Follow(_isShown, _feeds, _asks);
        }

        /// <summary>Closes the quote.</summary>
        internal void DropQuote()
        {
            (Asked, BookedOrder, _asks, _lastQuote, _booking) = (null, null, null, null, null);
            _askAt = float.MaxValue;
            _quote.Follow(false, _feeds);
        }

        /// <summary>
        /// What the server says to the runs that stand there now. It is out while a typed amount waits, so that no order goes out for figures of another
        /// amount.
        /// </summary>
        internal PortSectionView Quote => _asks == null || _asks.Str("recipe") != Asked || _asks.Long("quantity") != Runs ? PortSectionView.Loading : _quote.View(Recipes);

        /// <summary>The last answer for this recipe, also for other runs of it. While <see cref="Quote"/> is out its figures can stand there as old ones. Null for none.</summary>
        internal PortSectionView LastQuote => Quote.Data != null ? Quote : _lastQuote;

        /// <summary>The row of the asked recipe in an answer, with `quote`, `quote_blocked_text` and `fund`, or null: the port does not make it, or there is no answer.</summary>
        internal JsonNode QuotedRow(PortSectionView view) => view?.Data == null ? null : TacSimWorksDesk.QuotedRow(view.Data).Row;

        /// <summary>The order is being booked: called right after its line went out. When the orders are read again, the new one of this recipe is the one that was made.</summary>
        /// <param name="by">The id of the act.</param>
        /// <param name="house">The name of the organization whose treasury pays, for an order out of one.</param>
        internal void NoteBooking(string by = BookId, string house = null)
        {
            _booking = Asked == null ? ((string, List<string>, string, string, float)?)null : (Asked, Open.Select(order => Said(order, "id")).ToList(), by, house, Time.unscaledTime + BookingWait);
            _leftThen = _step()?.Progress?.Left;
        }

        /// <summary>
        /// Whether a booking is on its way: neither its order nor a refusal has come. The list of the orders that is read first can be older than the
        /// booking, and a second one would book again, so the button stays out until then.
        /// </summary>
        /// <param name="by">The id of the act.</param>
        internal bool IsBooking(string by) => _booking is { } booking && booking.By == by && Time.unscaledTime < booking.Until && Refusals.Of(by) == null;

        // ---- What the quest wants of the quote ----------------------------------------------------------------------------

        /// <summary>The step of the tracked quest that waits for the works, at whichever port, or null. And the same when its port is this one.</summary>
        internal MushQuestCheckpoint Step => _step();
        internal MushQuestCheckpoint StepHere => _step() is { } step && Place.Where == TacSimWorksWhere.Here && step.Objective.Market == Place.Port ? step : null;

        /// <summary>
        /// The quote that stands there is the order that the quest wants next: its recipe, with runs enough or as many as one order takes, for the player.
        /// Then the button that books it is that of the quest, and no other one on the screen is. It holds on after the booking until the quest has counted
        /// that order. When it wants more runs then, they need another quote.
        /// </summary>
        internal bool IsQuoteOfTheQuest => Asked != null && _for == null && StepHere is { Progress: { Stage: "order" } } step && step.Objective.Recipe == Asked &&
            (BookedOrder != null ? step.Progress.Left == _leftThen : Runs >= Math.Min(Math.Max(1, step.Progress.Left), MostRunsOf(Asked)));

        private void SettleBooking()
        {
            if (!(_booking is { } booking) || Orders.Data == null) return;
            // An order out of a treasury is booked by the agent of the organization, and not by the player.
            bool IsOfIt(JsonNode order) => booking.House == null ? Is(order, "is_requester", true) : order["beneficiary"].Str("kind") == "organization" && FundId + Said(order["beneficiary"], "id") == booking.By;
            var made = Open.FirstOrDefault(order => order.Str("recipe") == booking.Recipe && IsOfIt(order) && !booking.Before.Contains(Said(order, "id")));
            if (made == null) return;
            _booking = null;
            if (Asked == booking.Recipe && (booking.House == null || booking.By == FundId + _for)) BookedOrder = Said(made, "id");
        }

        // ---- Whom an order is for -----------------------------------------------------------------------------------------

        /// <summary>The organizations that the player acts for at this front, each with the answer of the order's own gate. Empty for nobody, and while the server has not said it.</summary>
        internal IReadOnlyList<TacSimWorksHouse> OrganizationsAt(string front) => Front(front) is { } row ? TacSimFeedWords.Rows(row["organizations"]).ConvertAll(org =>
        {
            var gate = PortGateButton.From(org, "may_order");
            return new TacSimWorksHouse(Said(org, "organization_id"), org.Str("organization_name"), gate.Interactable ? null : gate.Reason ?? DidNotSayWhether, Number(org, "booking_fee_minor"));
        }) : (IReadOnlyList<TacSimWorksHouse>)Array.Empty<TacSimWorksHouse>();

        /// <summary>The picked organization at this front, or null: the order is for the player, or the server does not list it here.</summary>
        internal TacSimWorksHouse? HouseAt(string front) => _for == null ? null : OrganizationsAt(front).Where(house => house.Id == _for).Select(house => (TacSimWorksHouse?)house).FirstOrDefault();

        /// <summary>A right that is gone takes the pick with it, or the next order would be refused for it.</summary>
        private void KeepTheHouse()
        {
            if (_for == null || Place.Where != TacSimWorksWhere.Here) return;
            if (HouseAt(TacSimWorksWords.WorksFront) == null && HouseAt(TacSimWorksWords.YardFront) == null) For = null;
        }

        // ---- The hold ---------------------------------------------------------------------------------------------------

        /// <summary>
        /// How much of a good the order can have out of the hold of the ship that is docked at this port. What is sold and waits to be handed over is no
        /// longer the player's. Null: no ship of theirs is here.
        /// </summary>
        internal int? InHold(string good)
        {
            if (!(_trade() is { IsShipDockedHere: true } trade)) return null;
            string code = TacSimTradeAndShipState.CanonicalCargoGoodSlug(good);
            bool isPart = TacSimTradeAndShipState.IsPartGood(code);
            return trade.HoldStock.Where(lot => lot != null && TacSimTradeAndShipState.CanonicalCargoGoodSlug(lot.GoodId) == code).Sum(lot => Math.Max(0, (isPart ? lot.Quantity : lot.MovableQuantity) - lot.HandingOverQuantity));
        }

        /// <summary>The room in the hold of the ship that is docked at this port. Null: no ship here, or nobody has said how full it is.</summary>
        internal (long Kg, long L)? FreeHold => _trade() is { IsShipDockedHere: true, KnowsHoldMass: true, KnowsHoldVolume: true } trade
            ? (Math.Max(0L, trade.HoldMassLimitKg - trade.HoldMassKg), Math.Max(0L, trade.HoldVolumeLimitL - trade.HoldVolumeL)) : ((long, long)?)null;
    }
}
