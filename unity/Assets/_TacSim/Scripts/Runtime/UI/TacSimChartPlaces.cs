using System.Collections.Generic;
using System.Linq;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The side of the ports and the landing sites on the solar chart (board C): the table, and under it the card of what is picked.</summary>
    internal sealed class TacSimChartPlaces : ITacSimChartView
    {
        internal const string OnPad = "A pad clears for its home port alone", NoFlight = "No flight goes from here.";
        private const float LineGap = 10f;

        private readonly TacSimSolarSystemMap _map;
        private readonly RectTransform _root, _box;
        private readonly TacSimKitLine _figures;
        private readonly Text _quest;
        private readonly Image _diamond;
        /// <summary>The pick that the table was last drawn with, and whether a press on a row of its own made the one of now.</summary>
        private string _picked;
        private bool _isOwnPick;
        private float _high = TacSimKitTable.HeadHeight;
        private string _over = string.Empty;

        internal TacSimChartPlaces(TacSimSolarSystemMap map)
        {
            _map = map;
            _root = TacSimBarParts.Box(map.Chart.Right, "ChartPlaces");
            _figures = new TacSimKitLine(_root, map.Font);
            _diamond = TacSimBarParts.Box(_root, "Diamond").gameObject.AddComponent<Image>();
            _diamond.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            _diamond.color = TacSimPalette.Amber;
            _diamond.raycastTarget = false;
            _quest = TacSimBarParts.Word(_root, map.Font, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.Amber);
            _quest.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_quest);
            _box = TacSimBarParts.Box(_root, "PlaceTable");
            List = new TacSimKitList(_box, map.Font, map.Desk, map.AskForChart, new[] { new TacSimKitColumn { Grows = true }, new TacSimKitColumn() }, TacSimKitTable.Low);
            Card = new TacSimChartPlaceCard(map, _root, map.Font);
            _root.gameObject.AddComponent<TacSimKitListFrame>().On = Follow;
        }

        /// <summary>What the acts and the sums go by and of which nobody tells the chart: the filed plan, the rig to bring home and why it cannot come, and the Co-op's share.</summary>
        private (TacSimSailingPlan, int?, string, int) Untold => (_map.Hud?.SailingPlan, TacSimRecoverRig.Slot, TacSimRecoverRig.Slot == null ? null : _map.Hud?.RigProgress?.WhyNot(TacSimRecoverRig.Command), _map.Trade?.CharterSharePermille ?? 0);
        private (TacSimSailingPlan, int?, string, int) _drawnWith;

        /// <summary>In each frame in which it can be seen: it is drawn again when one of these has changed.</summary>
        internal void Follow()
        {
            if (!_drawnWith.Equals(Untold)) _map.AskToDraw();
        }

        internal TacSimKitList List { get; }
        internal TacSimChartPlaceCard Card { get; }
        /// <summary>What can be done about the picked place, and what the quest says, as they were drawn last.</summary>
        internal TacSimChartActs Acts { get; private set; }
        internal TacSimChartQuest Quest { get; private set; }

        public string Words => string.Join("\n", new[] { _over, List.Shown, Card.Shown }.Where(words => words.Length > 0));

        public void Draw(TacSimChartState state, Vector2 size)
        {
            TacSimPanelColumn.Stand(_root, 0f, 0f, size.x, size.y);
            _drawnWith = Untold;
            string picked = state.Pick.Kind == TacSimChartPicks.Place ? state.Pick.Port : null;
            // The act has one number for all places. That a departure for the last one is on its way says nothing of this one.
            if (picked != _picked) _map.Desk.WasRead(TacSimChartActs.DepartId);
            var stand = TacSimChartStand.Of(state);
            var trades = new TacSimChartTrades(state);
            Quest = TacSimChartQuest.Of(state);
            Acts = TacSimChartActs.Of(_map, state, state.Pick.Place, Quest);
            _map.Chart.ShowTabLine(TabLine(state, stand.IsAway));

            var rows = TacSimChartRows.Of(state, stand.IsAway, trades.Of, place => Open(place.Venue), place => _map.Hud.OpenSpreadsTo(place.Name));
            float top = DrawOver(state, stand, rows, size.x), room = size.y - top;
            List.Table.Columns = TacSimChartRows.Columns(state, stand.IsAway);
            DrawTable(state, rows, top, size.x);
            var (table, card) = TacSimChartCard.Share(room, Needs);
            if (table != _high)
            {
                _high = table;
                DrawTable(state, rows, top, size.x);
            }
            // A press on a row leaves the rows where they are. A pick from the picture brings its row into sight.
            if (picked != null && picked != _picked && !_isOwnPick) List.Show(picked);
            (_picked, _isOwnPick) = (picked, false);
            Card.Draw(state, trades, Quest, Acts, top + table + TacSimChartCard.Gap, size.x, card);
        }

        private void DrawTable(TacSimChartState state, List<TacSimKitTableRow> rows, float top, float width)
        {
            List.Place(0f, top, width, _high);
            List.Draw(state.View, rows, NoFlight);
        }

        /// <summary>The head, what is pinned under it, and all rows.</summary>
        private float Needs
        {
            get
            {
                var pinned = (RectTransform)_box.Find("ListNotices");
                return TacSimKitTable.HeadHeight + (pinned != null && pinned.gameObject.activeSelf ? pinned.sizeDelta.y : 0f) + List.ContentHeight;
            }
        }

        private void Open(string venue)
        {
            _isOwnPick = true;
            _map.Pick(pick => pick.PickPort(venue));
        }

        // ---- What stands over the table -------------------------------------------------------------------------

        /// <summary>The ship and its hold beside the tabs, the longest first.</summary>
        private static string[] TabLine(TacSimChartState state, bool isAway)
        {
            if (state.Frame == null || isAway) return new[] { string.Empty };
            if (state.IsOnPad) return new[] { OnPad };
            var trade = state.Trade;
            string ship;
            if (!state.HasOwnLoad || trade == null || trade.ShipHullId.Length == 0) ship = state.Frame.Vantage.Hull.Length > 0 ? $"{state.Frame.Vantage.Hull} · full hold" : "Full hold";
            else ship = $"{ShipOf(trade)} · hold {(!trade.KnowsHoldMass ? TacSimFeedWords.Unknown : trade.HoldMassKg <= 0L ? "empty" : TacSimChartPlaceCard.HoldOf(trade))}";
            // The title has the port, so it is the first to go.
            return new[] { $"From {state.Frame.Vantage.Port} · {ship}", ship };
        }

        private static string ShipOf(TacSimTradeAndShipState trade)
        {
            string kind = TacSimEconomyParsers.ShipUnitKey(trade);
            return kind == "dray" ? "Dray" : kind == "dray_p" ? "Dray-P" : trade.ShipHullName.Length > 0 ? trade.ShipHullName : "Your ship";
        }

        /// <returns>How far down the table begins.</returns>
        private float DrawOver(TacSimChartState state, TacSimChartStand stand, List<TacSimKitTableRow> rows, float width)
        {
            float y = 0f;
            string figures = state.Frame == null || !stand.IsAway ? string.Empty : $"{(stand.IsInFreeFlight ? "The ship is in free flight. " : string.Empty)}Figures from {state.Frame.Vantage.Port}, with a full hold.";
            float high = _figures.Show(figures, TacSimKitLine.Tone.Reason, width);
            _figures.Root.anchoredPosition = Vector2.zero;
            if (high > 0f) y += high + LineGap;

            // The place of the quest has a row, or it is here and the card says it. On a pad it can have neither.
            var here = state.Frame?.Places.FirstOrDefault(place => place.IsHere);
            bool hides = state.Frame != null && Quest.Port != null && Quest.Port != here?.Venue && rows.All(row => row.Key != Quest.Port);
            string quest = hides ? $"The quest goes on at {Quest.Name}. No route goes there from here." : string.Empty;
            TacSimKitWords.Switch(_quest, hides);
            TacSimKitWords.Switch(_diamond, hides);
            if (hides)
            {
                const float Indent = TacSimKitTable.DiamondSize + 7f;
                float tall = TacSimKitLine.LineHeight * TacSimKitWords.Lines(_quest, quest, width - Indent);
                TacSimPanelColumn.Stand(_diamond.rectTransform, 0f, y + (TacSimKitLine.LineHeight - TacSimKitTable.DiamondSize) / 2f, TacSimKitTable.DiamondSize, TacSimKitTable.DiamondSize);
                TacSimPanelColumn.Stand(_quest.rectTransform, Indent, y, width - Indent, tall);
                y += tall + LineGap;
            }
            _over = string.Join("\n", new[] { figures, quest }.Where(line => line.Length > 0));
            return y;
        }

        // ---- The view -------------------------------------------------------------------------------------------

        public void SetShown(bool on)
        {
            if (_root.gameObject.activeSelf != on) _root.gameObject.SetActive(on);
        }

        public void Reset()
        {
            (_picked, _isOwnPick) = (null, false);
            List.ToTop();
        }

        public bool Leaves() => false;
    }
}
