using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// What the sections of the tab Prices &amp; listings know together: the feeds, the good that is picked, and where the player stands. The tab asks once for the
    /// own listings, orders and sales when it opens, since the sidebar counts them, and for the ships. For everything else it asks only while a section that shows it is open.
    /// </summary>
    internal sealed class TacSimPricesState
    {
        internal const string Depth = "order_depth", History = "market_history", Lots = "lots", Assets = "assets", Vaults = "vaults", Hulls = "hulls", FleetFeed = TacSimCampaignFeeds.FleetFeed;
        private const string Good = "good";

        private readonly TacSimDeskTab _tab;
        private readonly PortFeedPane _books = new PortFeedPane(TacSimMarketBooks.Feed, TacSimListingRows.Listings, TacSimListingRows.Orders, TacSimListingRows.Sales);
        /// <summary>The book of every good of the port at once, so that a pick asks for its past prices alone.</summary>
        private readonly PortFeedPane _depth = new PortFeedPane(TacSimMarketBooks.Feed, Depth), _history = new PortFeedPane(TacSimMarketBooks.Feed, History);
        private readonly PortFeedPane _things = new PortFeedPane(TacSimMarketBooks.Feed, Lots, Assets, Vaults);
        private readonly PortFeedPane _fleet = new PortFeedPane(FleetFeed, Hulls);
        /// <summary>When each answer was first seen.</summary>
        private readonly ConditionalWeakTable<JsonNode, object> _readAt = new ConditionalWeakTable<JsonNode, object>();
        private readonly Dictionary<string, (JsonNode Frame, float At)> _askAt = new Dictionary<string, (JsonNode, float)>(StringComparer.Ordinal);
        private JsonNode _asks;
        private string _venue;

        internal TacSimPricesState(TacSimHudController hud, TacSimDeskTab tab)
        {
            (Hud, _tab) = (hud, tab);
            tab.OnFollow += Follow;
            tab.OnAsk += AskAgain;
            tab.OnRoom += RoomChanged;
            tab.OnReset += Reset;
        }

        internal TacSimHudController Hud { get; }
        internal TacSimTradeAndShipState Trade => Hud.Trade;
        internal TacSimActRefusals Refusals => _tab.Refusals;
        internal void Draw() => _tab.Draw();

        // ---- The feeds --------------------------------------------------------------------------------------------------

        private bool Shows(TacSimPricesSection section) => _tab.IsOpen && _tab.OpenSection == section.ToString();
        private PortFeedPane PaneOf(string section) => section == Depth ? _depth : section == History ? _history : section == Hulls ? _fleet : section == Lots || section == Assets || section == Vaults ? _things : _books;
        private PortFeedPane[] Panes => new[] { _books, _depth, _history, _things, _fleet };

        internal PortSectionView View(string section) => PaneOf(section).View(section);
        internal JsonNode Data(string section) => View(section).Data;

        /// <summary>In every frame, also while the tab is closed: then every pane is closed too.</summary>
        private void Follow()
        {
            var feeds = _tab.Feeds;
            bool prices = Shows(TacSimPricesSection.Prices), offer = Shows(TacSimPricesSection.Offer), lots = Shows(TacSimPricesSection.Lots);
            _books.Follow(_tab.IsOpen, feeds);
            _depth.Follow((prices || offer) && !IsAway, feeds);
            _things.Follow(lots || offer, feeds);
            // Where the goods of an order go, and where a hold is.
            _fleet.Follow(_tab.IsOpen, feeds);
            if (prices && Picked == null) PickFirst();
            // A pane compares its parameters by reference, so they are made once for each good.
            if (Picked != null && _asks?.Str(Good) != Picked)
            {
                _asks = JsonNode.NewObject();
                _asks[Good] = JsonNode.FromString(Picked);
            }
            _history.Follow(prices && !IsAway && Picked != null, feeds, _asks);
            if (!_tab.IsOpen) return;
            string venue = Trade?.ActiveVenue ?? string.Empty;
            if (_venue != null && _venue != venue) AskPrices();
            _venue = venue;
            AskWhenOver();
            if (prices && Trade != null && _tab.IsSeen && Hud.WhyNothingGoes == null) LookAtMarket();
        }

        private float _looksAt;

        /// <summary>The bulletin and the chart of the sky get old. All pages ask for them through one.</summary>
        private void LookAtMarket()
        {
            if (Time.unscaledTime < _looksAt) return;
            _looksAt = Time.unscaledTime + 1f;
            Hud.MarketAsk.Look(Trade);
        }

        /// <summary>No hint tells that a listing has run out, or that the price of an order is no longer held.</summary>
        private void AskWhenOver()
        {
            foreach (string section in new[] { TacSimListingRows.Listings, TacSimListingRows.Orders })
            {
                var view = View(section);
                if (view.Frame == null) continue;
                if (!_askAt.TryGetValue(section, out var next) || !ReferenceEquals(next.Frame, view.Frame))
                    _askAt[section] = next = (view.Frame, TacSimMarketBooks.NextTimeIn(view.Data, view.Frame) is { } secs ? Time.unscaledTime + (float)secs : float.MaxValue);
                if (Time.unscaledTime < next.At) continue;
                _askAt[section] = (next.Frame, float.MaxValue);
                _tab.Feeds?.Refresh(TacSimMarketBooks.Feed, section);
            }
        }

        private void AskPrices()
        {
            _depth.Refresh();
            if (_history.IsShown) _history.Refresh();
        }

        private void AskAgain()
        {
            foreach (var pane in Panes)
                if (pane.IsShown) pane.Refresh();
        }

        /// <summary>What lies where the player stands can be sold, and no hint tells of that.</summary>
        private void RoomChanged()
        {
            if (_things.IsShown) _things.Refresh();
        }

        /// <summary>After an act of this tab: its lists, the board, and the money. No hint tells of the board.</summary>
        internal void ActWent()
        {
            AskAgain();
            Hud.AskForTrade();
        }

        private void Reset()
        {
            (Picked, _asks, _venue) = (null, null, null);
            _askAt.Clear();
        }

        /// <summary>How many real seconds ago this answer came.</summary>
        internal double PassedOf(JsonNode frame) => frame == null ? 0d : Math.Max(0d, Time.unscaledTime - (float)_readAt.GetValue(frame, _ => Time.unscaledTime));

        internal (JsonNode Frame, double Passed) ClockOf(string section) => View(section).Frame is { } frame ? (frame, PassedOf(frame)) : (JsonNode.Null, 0d);

        // ---- Where the player is ----------------------------------------------------------------------------------------

        /// <summary>The player stands in no market: then no port tells of its board and its past prices.</summary>
        internal bool IsAway => Trade != null && Trade.KnowsPort && Trade.ActiveVenue.Length == 0;

        /// <summary>The port that the ship lies at while the player is aboard, or empty.</summary>
        private string AboardAt => Trade is { } trade && trade.ActiveVenue.Length == 0 && trade.AtBerth && !trade.IsOnPad && (trade.IsAboard || trade.AboardDockedPortHint.Length > 0)
            ? trade.ShipDockedPort.Length > 0 ? trade.ShipDockedPort : trade.AboardDockedPortHint : string.Empty;

        /// <summary>The way ashore for a player who is aboard at a port, or null.</summary>
        internal TacSimAct Ashore => AboardAt.Length == 0 ? null : new TacSimAct
        {
            Id = "offer:ashore", Label = "Step ashore", GoesOnce = true, Local = Hud.NoWayAshore == null ? Hud.StepAshoreToTrade : (Action)null, Reason = Hud.NoWayAshore is { } why ? $"{why}." : null,
        };

        internal bool IsRunOut => Trade?.IsRunOut == true || Hud.BatchQueue.IsInFlight;

        /// <summary>The locker of the port here: null while nobody has said, and 0 for none.</summary>
        internal ulong? LockerHere => !(Trade is { } trade) || trade.PortLockerUnread || !trade.PortLockerOpen && !trade.HasPortLocker ? (ulong?)null : trade.PortLockerOpen ? trade.PortLockerVaultId : 0UL;

        internal TacSimListingAsks ListingAsks => new TacSimListingAsks
        {
            Clock = ClockOf, Venue = Trade?.ActiveVenue ?? string.Empty, AboardAt = AboardAt, CreditsMinor = Trade?.KnownCreditsMinor, Hulls = Data(Hulls),
            Ship = Trade is { AtBerth: true } trade ? (trade.ShipHullName, trade.ShipDockedPort) : default, HasLockerHere = LockerHere is { } locker ? locker > 0UL : (bool?)null, IsRunOut = IsRunOut, Refused = Refusals.Of, Wire = Wire,
        };

        /// <summary>An act waits until the list that has its row was read again, and is off while that list may be out of date.</summary>
        internal void Wire(TacSimAct act, string section)
        {
            act.Reads = () => View(section);
            act.After = ActWent;
            act.WaitForNews(View(section));
        }

        // ---- The good ---------------------------------------------------------------------------------------------------

        /// <summary>The good on the page, as <see cref="TacSimTradeAndShipState.CanonicalCargoGoodSlug"/> writes it, or null.</summary>
        internal string Picked { get; private set; }

        internal void Pick(string good)
        {
            good = TacSimTradeAndShipState.CanonicalCargoGoodSlug(good);
            if (good.Length > 0 && !TacSimTradeWords.IsAssetCode(good)) Picked = good;
        }

        /// <summary>Nobody has picked one in this session: what the quest trades in, else the first one by name.</summary>
        private void PickFirst()
        {
            if (Trade == null) return;
            if (Hud.TryResolveShopNeed(out var need, out _) && TacSimReferenceHas(need.CommoditySlug))
            {
                Pick(need.CommoditySlug);
                return;
            }
            if (!IsAway && Data(Depth) == null) return;
            Pick(TacSimGoodsHere.First(Goods()));
        }

        private static bool TacSimReferenceHas(string good) => TacSimReference.HasGood(TacSimTradeAndShipState.CanonicalCargoGoodSlug(good));

        /// <summary>The goods of the box, each with its name.</summary>
        internal List<(string Good, string Name)> Goods()
        {
            var depth = IsAway ? null : Data(Depth);
            return TacSimGoodsHere.Of(Trade, depth, Picked).ConvertAll(good => (good, TacSimGoodsHere.NameOf(Trade, depth, good)));
        }
    }
}
