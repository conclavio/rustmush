using System;
using System.Collections.Generic;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The player's locker at this port, as a card beside the hold: how full it is, what it costs, what is owed for it, and its goods, which scroll. Without
    /// one it says what a locker is for and opens one. It sends nothing by itself: its acts are those of the desk of the window.
    /// </summary>
    internal sealed class TacSimLockerCard
    {
        internal const string Name = "CargoLocker", OpenId = "cargo:locker", RentId = "cargo:rent";
        internal const float Wide = 362f;
        private const string OpenLine = "+locker/open";
        private const float Gap = 8f, LineRow = TacSimKitButton.InRow, SmallLine = 16f, Title = 22f, Row = 24f, LeastList = 60f;

        private readonly TacSimHudController _hud;
        private readonly TacSimKitDesk _desk;
        private readonly TacSimKitBlock _block;
        private readonly TacSimKitMeter _mass, _volume;
        private readonly TacSimKitButton _pay, _all;
        private readonly RectTransform _listBox;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        /// <summary>The words at the lower edge. They are measured before the list over them has its height.</summary>
        private readonly Text _foot;

        /// <param name="set">The player picks an amount for the row with this id.</param>
        /// <param name="again">Asks for the hold and the locker again.</param>
        internal TacSimLockerCard(TacSimHudController hud, RectTransform into, Font font, TacSimKitDesk desk, Action<string, int> set, Action again)
        {
            (_hud, _desk) = (hud, desk);
            _block = new TacSimKitBlock(into, Name, font, desk) { Foot = { SaysWhyNot = false } };
            (_mass, _volume) = (new TacSimKitMeter(_block.Root, font), new TacSimKitMeter(_block.Root, font));
            _pay = new TacSimKitButton(_block.Root, "CargoPayRent", font, desk, LineRow, ownLine: false, listens: false) { OnRaised = true };
            _all = new TacSimKitButton(_block.Root, "CargoAllOut", font, desk, LineRow, ownLine: false, listens: false) { Fills = true, OnRaised = true };
            _foot = TacSimBarParts.Word(_block.Root, font, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            _foot.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_foot);
            _listBox = TacSimBarParts.Box(_block.Root, "CargoLockerList");
            List = new TacSimKitList(_listBox, font, desk, again, TacSimCargoRows.LockerColumns, TacSimKitTable.Tall) { SaysNotices = false };
            List.Table.MoreColumns = TacSimCargoRows.LockerMore;
            List.Table.MakePart = on => new TacSimMoveAmount(on, font, set);
        }

        internal TacSimKitList List { get; }
        internal TacSimKitBlock Block => _block;
        internal TacSimKitButton All => _all;
        internal TacSimKitButton Pay => _pay;
        internal TacSimKitMeter Mass => _mass;
        internal TacSimKitMeter Volume => _volume;
        internal void Hide() => _block.Hide();

        /// <param name="view">How the locker was read.</param>
        /// <param name="shown">Its goods that the search finds, in their order.</param>
        internal void Draw(TacSimCargoAsk ask, PortSectionView view, IReadOnlyList<HoldCargoLot> shown, float x, float y, float width, float room)
        {
            var trade = ask.Trade;
            // After a walk the one that was read last can be that of another port.
            bool isRead = trade.PortLockerUnread || trade.HasPortLocker && TacSimTradeAndShipState.ResolveCanonicalVenuePortId(trade.PortLockerVenue) == TacSimTradeAndShipState.ResolveCanonicalVenuePortId(trade.ActiveVenue), isOpen = isRead && trade.PortLockerOpen;
            _block.Begin(width);
            _block.Label($"Port locker · {trade.PortHereName}");
            TacSimKitWords.Switch(_mass.Root, isRead && (isOpen || trade.PortLockerUnread));
            TacSimKitWords.Switch(_volume.Root, isRead && (isOpen || trade.PortLockerUnread));
            _pay.Show(null);
            _all.Show(null);
            bool lists = false;
            float top = 0f, foot = 0f;
            if (!isRead)
            {
                Words(view.State == PortSectionState.Data || view.State == PortSectionState.Loading ? "Loading..." : view.Notice ?? "The locker was not read.");
                if (view.State != PortSectionState.Loading && view.State != PortSectionState.Data) _block.Foot.Button(new TacSimAct { Id = "cargo:locker-again", Label = TacSimKitList.TryAgain, Local = _desk.WhyNot == null ? trade.RefreshLocker : (Action)null }, height: LineRow);
            }
            else if (trade.PortLockerUnread)
            {
                Meters(trade, false);
                Words(TacSimTradeAndShipState.LockerUnreadText);
            }
            else if (!isOpen) WriteNone(ask);
            else
            {
                Meters(trade, true);
                _block.Y += _block.Pen.Text(RentWords(trade.PortLockerRateMinor), TacSimKitBlock.Pad, _block.Y, _block.Room, 12, ink: TacSimPalette.TextMuted, line: SmallLine) + Gap;
                WriteArrears(trade);
                WriteAll(ask, shown);
                lists = trade.PortLockerItems.Count > 0;
                top = _block.Y;
                foot = SmallLine * TacSimKitWords.Lines(_foot, WhoBuys, _block.Room);
                if (!lists || shown.Count == 0)
                {
                    Words(lists ? "No good of the locker matches." : "The locker is empty.");
                    lists = false;
                }
            }
            TacSimKitWords.Switch(_listBox, lists);
            float high = _block.High();
            if (lists)
            {
                float around = top + Gap + foot + TacSimKitBlock.Pad;
                PlaceList(Mathf.Max(LeastList, room - around), view, ask, shown);
                high = Mathf.Min(room, Mathf.Ceil(List.Needs) + around);
                PlaceList(high - around, view, ask, shown);
                _armed.Look(List, high - around);
            }
            else if (foot > 0f) high += Gap + foot;
            TacSimKitWords.Switch(_foot, foot > 0f);
            if (foot > 0f)
            {
                TacSimPanelColumn.Stand(_foot.rectTransform, TacSimKitBlock.Pad, high - TacSimKitBlock.Pad - foot, _block.Room, foot);
                _block.Pen.Says.Add(WhoBuys);
            }
            _block.Place(x, y, high);
        }

        private const string WhoBuys = "A house of this port buys only out of the hold of a ship that is docked here. What a person wants can be sold from the locker, under Wanted.";

        private void PlaceList(float height, PortSectionView view, TacSimCargoAsk ask, IReadOnlyList<HoldCargoLot> shown)
        {
            List.Place(TacSimKitBlock.Pad - TacSimKitTable.Side, _block.Y, _block.Room + 2f * TacSimKitTable.Side, Mathf.Max(0f, height));
            List.Draw(view.State == PortSectionState.Data ? view : Read, TacSimCargoRows.OfLocker(ask, shown), string.Empty);
        }

        private static readonly PortSectionView Read = new PortSectionView(PortSectionState.Data, TacSim.Core.JsonNode.Null);

        private void Words(string says) => _block.Y += _block.Pen.Text(says, TacSimKitBlock.Pad, _block.Y, _block.Room) + Gap;

        private void Meters(TacSimTradeAndShipState trade, bool isKnown)
        {
            void Put(TacSimKitMeter meter, string name, long used, long limit, string unit)
            {
                var (words, share, full) = TacSimCargoMoves.Gauge(used, limit, unit, isKnown);
                float high = meter.Show(name, words, share, null, null, _block.Room, full);
                meter.Root.anchoredPosition = new Vector2(TacSimKitBlock.Pad, -_block.Y);
                _block.Pen.Says.Add(meter.Says);
                _block.Y += high + Gap;
            }
            Put(_mass, "Mass", trade.PortLockerMassKg, trade.PortLockerMassLimitKg, "t");
            Put(_volume, "Volume", trade.PortLockerVolumeL, trade.PortLockerVolumeLimitL, "m³");
        }

        private static string Each => TacSimIcRate.Now == 24.0 ? "each hour (each game day)" : "each game day";

        private static string RentWords(long rateMinor) => rateMinor <= 0L ? "An empty one costs nothing."
            : TacSimIcRate.Now == 24.0 ? $"{TacSimKitWords.Credits(rateMinor)} an hour now (each game day)" : $"{TacSimKitWords.Credits(rateMinor)} each game day now";

        private void WriteNone(TacSimCargoAsk ask)
        {
            _block.Y += _block.Pen.Text("No locker open here", TacSimKitBlock.Pad, _block.Y, _block.Room, 18, TacSimFace.Title, line: Title) + Gap;
            long perTonne = TacSimReference.Constant("locker_minor_per_t_day");
            void Of(string what, string says)
            {
                _block.Pen.Text(what, TacSimKitBlock.Pad, _block.Y, _block.Room, ink: TacSimPalette.TextMuted, says: false);
                _block.Pen.Text(says, 0f, _block.Y, 0f, rightEnd: TacSimKitBlock.Pad + _block.Room, joins: what);
                _block.Y += Row;
            }
            Of("Its size", $"{TacSimCargoMoves.Measure(ask.Trade.PortLockerMassLimitKg)} t and {TacSimCargoMoves.Measure(ask.Trade.PortLockerVolumeLimitL)} m³");
            // Too long for the line behind its name: what it is stands in it.
            _block.Y += _block.Pen.Text($"Its rent is {TacSimKitWords.Credits(perTonne)} a started tonne {Each}.", TacSimKitBlock.Pad, _block.Y, _block.Room) + 6f;
            Of("A full one", $"{TacSimKitWords.Credits(perTonne * (ask.Trade.PortLockerMassLimitKg / 1000L))} {(TacSimIcRate.Now == 24.0 ? "an hour" : "each game day")}");
            _block.Y += _block.Pen.Text("An empty one costs nothing. What you buy here while your ship is elsewhere goes into it, and so does what a bid of yours buys. A haul that you post ships from it.",
                TacSimKitBlock.Pad, _block.Y + 2f, _block.Room, 12, ink: TacSimPalette.TextMuted, line: SmallLine) + 2f;
            var act = new TacSimAct { Id = OpenId, Label = "Open a locker", Command = OpenLine, GoesOnce = true };
            ask.Wire(act);
            _block.Foot.Button(act, height: TacSimKitButton.Wide);
            _block.Foot.Why(ask.Refused(OpenId), TacSimKitLine.Tone.Refused);
        }

        /// <summary>It pays nothing here: the button leads to the debts.</summary>
        private void WriteArrears(TacSimTradeAndShipState trade)
        {
            if (trade.PortLockerArrearsMinor <= 0L) return;
            var act = new TacSimAct { Id = RentId, Label = "Pay the rent", Local = _hud.OpenRent };
            float wide = _pay.WidthFor(act);
            _pay.Show(act, wide);
            float line = _block.Pen.Line($"You owe {TacSimKitWords.Credits(trade.PortLockerArrearsMinor)} of rent for this locker.", TacSimKitLine.Tone.Refused, TacSimKitBlock.Pad, _block.Y, _block.Room - wide - Gap), high = Mathf.Max(line, LineRow);
            _pay.Root.anchoredPosition = new Vector2(TacSimKitBlock.Pad + _block.Room - wide, -_block.Y);
            _block.Pen.Says.Add(_pay.Says);
            _block.Y += high + Gap;
        }

        private void WriteAll(TacSimCargoAsk ask, IReadOnlyList<HoldCargoLot> shown)
        {
            if (!(TacSimCargoRows.AllOf(ask, shown, intoLocker: false) is { } all)) return;
            _block.Y += TacSimCargoWindow.LayAll(_all, all.Act, all.IsCut, ask, _desk, _block.Pen, TacSimKitBlock.Pad, _block.Y, _block.Room) + Gap;
        }
    }
}
