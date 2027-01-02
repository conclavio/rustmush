using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>How the question for the sheet stands.</summary>
    internal enum TacSimSheetStand
    {
        /// <summary>Nobody has asked, or the answer is on its way.</summary>
        Loading,
        Told,
        /// <summary>The server gave none and said why (<see cref="TacSimDossierState.SheetRefusal"/>). One that came before stays (<see cref="TacSimDossierState.Sheet"/>).</summary>
        Refused,
        /// <summary>It said nothing.</summary>
        Nothing
    }

    /// <summary>
    /// All that the dossier reads of the server, and when it asks for it: each page has sections of its own, which are asked for while that page is the open
    /// one and not before. The list of the ships is the one of the HUD, for the head. It draws nothing.
    /// </summary>
    internal sealed class TacSimDossierState
    {
        internal const string Status = "crew_status", Captives = "captives", Debts = "obligations";
        /// <summary>How long the sheet is waited for, in seconds.</summary>
        internal const float SheetWait = 5f;

        private readonly TacSimHudController _hud;
        private readonly PortFeedPane _status = new PortFeedPane(TacSimJobsDesk.FleetFeed, Status), _held = new PortFeedPane(TacSimJobsDesk.FleetFeed, Captives, Status),
            _debts = new PortFeedPane(TacSimMarketBooks.Feed, Debts), _bay = new PortFeedPane(TacSimBayDesk.Feed, TacSimBayDesk.Section);
        private readonly Dictionary<string, (JsonNode Frame, float At)> _seen = new Dictionary<string, (JsonNode Frame, float At)>();
        private PortFeedStore _feeds;
        private JsonNode _bayAsks, _statusOf, _hullsOf;
        private float _askStatusAt = float.MaxValue, _sheetAskedAt = float.MinValue;
        private bool _sheetIsOut, _sheetCame;

        internal TacSimDossierState(TacSimHudController hud) => _hud = hud;

        // ---- What the pages read ------------------------------------------------------------------------------------------------

        private PortSectionView View(string feed, string section, JsonNode asks = null) => _feeds?.View(feed, section, asks) ?? PortSectionView.Loading;

        /// <summary>The ships of the player. Its frame has `commanded_hull_id` and `no_ship_text`.</summary>
        internal PortSectionView Hulls => _hud.HullsView;
        internal PortSectionView License => _hud.Trade?.Charter.License ?? PortSectionView.Loading;
        /// <summary>The condition of the player's own character, and of nobody else.</summary>
        internal PortSectionView Crew => View(TacSimJobsDesk.FleetFeed, Status);
        internal PortSectionView Charter => _hud.Trade?.Charter.Coop ?? PortSectionView.Loading;
        internal PortSectionView Owed => View(TacSimMarketBooks.Feed, Debts);
        internal PortSectionView Held => View(TacSimJobsDesk.FleetFeed, Captives);
        internal PortSectionView Listings => _hud.OwnListings;
        /// <summary>The record of the ship bay about the commanded ship. Its first row can still be of another one: compare the numbers.</summary>
        internal PortSectionView Bay => _bayAsks == null ? PortSectionView.Loading : View(TacSimBayDesk.Feed, TacSimBayDesk.Section, _bayAsks);
        internal PortSectionView Rigs => _hud.RigOffers.View("rigs");

        /// <summary>The number of the ship that the player commands, such as `#449`, or empty for none and while nobody told.</summary>
        internal string CommandedId => TacSimTradeAndShipState.NormalizeHullRef(Hulls.Frame?.Str("commanded_hull_id", null));
        /// <summary>Its row in the list, or null.</summary>
        internal JsonNode Commanded => RowOf(CommandedId);
        internal JsonNode RowOf(string hullId)
        {
            string ship = TacSimTradeAndShipState.NormalizeHullRef(hullId);
            return ship.Length == 0 ? null : TacSimFeedWords.Rows(Hulls.Data).Find(row => TacSimTradeAndShipState.NormalizeHullRef(row.Str("hull_id", null)) == ship);
        }

        /// <summary>The real seconds since this answer came, for what goes on by itself. Two sections of one answer are as old.</summary>
        internal double Passed(PortSectionView view)
        {
            if (view.Frame == null) return 0d;
            foreach (var seen in _seen.Values)
                if (ReferenceEquals(seen.Frame, view.Frame)) return Mathf.Max(0f, Time.unscaledTime - seen.At);
            return 0d;
        }

        private void Note(string key, PortSectionView view)
        {
            if (view.Frame != null && !(_seen.TryGetValue(key, out var seen) && ReferenceEquals(seen.Frame, view.Frame))) _seen[key] = (view.Frame, Time.unscaledTime);
        }

        /// <summary>Takes the time of every answer that is new.</summary>
        internal void Read()
        {
            Note("hulls", Hulls);
            Note("license", License);
            Note(Status, Crew);
            Note("coop", Charter);
            Note(Debts, Owed);
            Note(Captives, Held);
            Note("bay", Bay);
            Note("rigs", Rigs);
        }

        // ---- When it asks ---------------------------------------------------------------------------------------------------------

        /// <summary>In every frame, also while the window is closed.</summary>
        /// <param name="page">The open page of an open window, also of one that lies under another, or null.</param>
        internal void Follow(PortFeedStore feeds, TacSimDossierPage? page)
        {
            _feeds = feeds;
            _status.Follow(page == TacSimDossierPage.Pilot, feeds);
            _held.Follow(page == TacSimDossierPage.Ship, feeds);
            _debts.Follow(page == TacSimDossierPage.Ship, feeds);
            string ship = CommandedId;
            // The pane asks anew for parameters that are another object, so this one stays as long as the ship does.
            if (ship.Length == 0) _bayAsks = null;
            else if (_bayAsks?.Str("hull_id") != ship) _bayAsks = TacSimBayDesk.OfHull(ship);
            _bay.Follow(page == TacSimDossierPage.SpaceFit && _bayAsks != null, feeds, _bayAsks);
            Read();
            if (page == TacSimDossierPage.Pilot) FollowCustody();
            if (page == TacSimDossierPage.Ship) FollowPorts();
            else _hullsOf = null;
        }

        /// <summary>A captive may ask for extraction after some days, and no hint tells of it.</summary>
        private void FollowCustody()
        {
            var view = Crew;
            if (!ReferenceEquals(view.Frame, _statusOf))
            {
                _statusOf = view.Frame;
                _askStatusAt = view.Data != null && TacSimFieldDesk.ExtractsIn(view.Data, view.Frame) is { } left ? Time.unscaledTime + (float)left : float.MaxValue;
            }
            if (Time.unscaledTime < _askStatusAt) return;
            _askStatusAt = float.MaxValue;
            _status.Refresh();
        }

        /// <summary>Where a captive is set down goes by where the ship lies, and the hint for that is one of `hulls`. One answer can have both.</summary>
        private void FollowPorts()
        {
            var hulls = Hulls.Frame;
            if (hulls == null) return;
            if (_hullsOf != null && !ReferenceEquals(hulls, _hullsOf) && !ReferenceEquals(hulls, Held.Frame)) _feeds?.Refresh(TacSimJobsDesk.FleetFeed, Captives);
            _hullsOf = hulls;
        }

        /// <summary>Asks again for all that this page reads.</summary>
        internal void Ask(TacSimDossierPage page)
        {
            _hud.AskForHulls();
            switch (page)
            {
                case TacSimDossierPage.Pilot:
                    _hud.Trade?.Charter.AskLicense();
                    _status.Refresh();
                    break;
                case TacSimDossierPage.Ship:
                    _hud.Trade?.Charter.AskCharter();
                    _debts.Refresh();
                    _held.Refresh();
                    _hud.AskForOwnListings();
                    break;
                case TacSimDossierPage.SpaceFit:
                    _bay.Refresh();
                    break;
                case TacSimDossierPage.Rigs:
                    _hud.RigOffers.Refresh();
                    break;
                case TacSimDossierPage.Sheet:
                    AskSheet();
                    break;
            }
        }

        // ---- The sheet ------------------------------------------------------------------------------------------------------------

        /// <summary>The sheet as it came last, or null.</summary>
        internal LiveSheetDocument Sheet { get; private set; }
        /// <summary>What the server said in place of a sheet, or null.</summary>
        internal string SheetRefusal { get; private set; }
        internal TacSimSheetStand SheetStand => SheetRefusal != null ? TacSimSheetStand.Refused : Sheet != null ? TacSimSheetStand.Told
            : _sheetCame || _sheetIsOut && Time.unscaledTime >= _sheetAskedAt + SheetWait ? TacSimSheetStand.Nothing : TacSimSheetStand.Loading;

        /// <summary>It is no section, so the client asks for it by a question of its own, when its page opens and with `Refresh`.</summary>
        internal void AskSheet()
        {
            (_sheetIsOut, _sheetCame, _sheetAskedAt, SheetRefusal) = (true, false, Time.unscaledTime, null);
            _hud.AskForSheet();
        }

        /// <summary>A sheet came, asked for or not. One that cannot be read changes nothing.</summary>
        internal void TellSheet(JsonNode data)
        {
            LiveSheetDocument sheet = null;
            bool isNone = data == null || data.IsNull;
            if (!isNone && !LiveSheetDocument.TryDecode(data, out sheet)) return;
            (Sheet, SheetRefusal, _sheetIsOut, _sheetCame) = (sheet, null, false, isNone);
        }

        /// <summary>
        /// The server answered with a line in place of a sheet: there is none, or the client asked too often. Which of the two it is only its words say, so a
        /// sheet that came before stays as the last one that is known.
        /// </summary>
        internal void RefuseSheet(string words) => (SheetRefusal, _sheetIsOut) = (words, false);

        /// <summary>Another character plays.</summary>
        internal void Reset()
        {
            _seen.Clear();
            (_bayAsks, _statusOf, _hullsOf, _askStatusAt) = (null, null, null, float.MaxValue);
            (Sheet, SheetRefusal, _sheetIsOut, _sheetCame) = (null, null, false, false);
        }
    }
}
