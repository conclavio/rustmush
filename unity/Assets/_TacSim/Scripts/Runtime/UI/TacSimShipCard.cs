using System.Collections.Generic;
using System.Linq;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The seat of the player and the state of the ship, under the header at the quiet helm. A figure stands there only when the last frame of
    /// `space.cockpit` had it. It always has the same size, so the line of the faults moves nothing.
    /// </summary>
    internal sealed class TacSimShipCard
    {
        /// <summary>The place in the left column. The open log begins at 450.</summary>
        internal const float Top = TacSimFrameLayout.MapTop, Height = 110f;
        internal const string NotAnswered = "The bridge has not answered yet.", NothingTold = "The bridge tells nothing of the ship.";
        private const float Pad = 14f, Column = 89f, Between = 12f, GaugeTop = 35f, FaultTop = 85f, Sign = 16f;

        private readonly RectTransform _root, _sign;
        private readonly Text _seatLabel, _seat, _fault, _quiet;
        private readonly TacSimKitGauge[] _gauges;

        internal TacSimShipCard(Transform hud, Font font)
        {
            _root = TacSimBarParts.Box(hud, TacSimWindowRoom.ShipCard);
            TacSimUiTheme.ApplyPanelChrome(_root.gameObject.AddComponent<Image>(), TacSimBarParts.Panel);
            TacSimKitWords.Stand(_root, TacSimFrameLayout.SideMargin, Top, TacSimFrameLayout.ColumnWidth, Height);
            _seatLabel = Word(font, 11, TacSimPalette.TextMuted, TacSimFace.Label);
            _seatLabel.text = "SEAT";
            _seat = Word(font, 13, TacSimPalette.Text, TacSimFace.Strong);
            _quiet = Word(font, 13, TacSimPalette.TextMuted, TacSimFace.Body);
            _gauges = Enumerable.Range(0, 4).Select(_ => new TacSimKitGauge(_root, font)).ToArray();

            _sign = TacSimLogPanel.Framed(_root, "FaultSign", 3f, TacSimBarParts.Clear, TacSimPalette.Red);
            _sign.GetComponent<Image>().raycastTarget = false;
            TacSimKitWords.Stand(_sign, Pad, FaultTop + 1f, Sign, Sign);
            var bang = TacSimBarParts.Word(_sign, font, "!", 11, FontStyle.Bold, TextAnchor.MiddleCenter, TacSimPalette.Red);
            TacSimBarParts.Place(bang.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _fault = Word(font, 13, TacSimPalette.Text, TacSimFace.Body);
            _root.gameObject.SetActive(false);
        }

        private Text Word(Font font, int size, Color ink, TacSimFace face)
        {
            var text = TacSimBarParts.Word(_root, font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, TextAnchor.MiddleLeft, ink);
            TacSimFonts.Wear(text, face);
            return text;
        }

        /// <summary>All that it says, a line each.</summary>
        internal string Words { get; private set; } = string.Empty;
        internal bool IsShown => _root.gameObject.activeSelf;
        internal void SetShown(bool shown) => TacSimKitWords.Switch(_root, shown);

        /// <param name="board">For what it says without a frame.</param>
        internal void Draw(SpaceFlightController space, TacSimHelmBoard board)
        {
            bool isTold = space != null && space.HasOrderFrame;
            bool isWreck = isTold && (space.FlightMode == "adrift" || space.IsHullWrecked);
            var says = new List<string>();

            TacSimKitWords.Switch(_seatLabel, isTold);
            TacSimKitWords.Switch(_seat, isTold);
            TacSimKitWords.Switch(_quiet, !isTold);
            if (isTold)
            {
                _seat.text = TacSimHelmWords.SeatName(space.ActiveBridgeSeat);
                says.Add($"Seat {_seat.text}");
                float beside = Pad + Mathf.Ceil(_seatLabel.preferredWidth) + 8f;
                TacSimKitWords.Stand(_seatLabel.rectTransform, Pad, 9f, beside - Pad, 18f);
                TacSimKitWords.Stand(_seat.rectTransform, beside, 9f, TacSimFrameLayout.ColumnWidth - beside - Pad, 18f);
            }
            else
            {
                // A ship that stopped at no port has an answer without a frame, so nobody has to wait for one.
                _quiet.text = board == TacSimHelmBoard.Stopped ? NothingTold : NotAnswered;
                says.Add(_quiet.text);
                TacSimKitWords.Stand(_quiet.rectTransform, Pad, 9f, TacSimFrameLayout.ColumnWidth - 2f * Pad, 18f);
            }

            float x = Pad;
            int next = 0;
            void Figure(bool isThere, string name, string value, float? share = null, TacSimKitTone tone = TacSimKitTone.Plain, bool isWords = false)
            {
                if (!isThere || string.IsNullOrEmpty(value)) return;
                var gauge = _gauges[next++];
                gauge.Show(name, value, share, tone, isWords, Column);
                TacSimKitWords.Stand(gauge.Root, x, GaugeTop, Column, TacSimKitGauge.Height);
                says.Add(gauge.Says);
                x += Column + Between;
            }
            if (isTold)
            {
                Figure(space.HasHullPct, "Hull", $"{space.HullIntegrityPct}%", space.HullIntegrityPct / 100f, isWreck ? TacSimKitTone.Bad : TacSimKitTone.Plain);
                Figure(space.HasHeat, "Heat", $"{Mathf.RoundToInt(space.HeatPermille / 10f)}%", space.HeatPermille / 1000f);
                Figure(space.HasEmcon, "Emissions", TacSimHelmWords.Emissions(space.EmconPosture), isWords: true);
                Figure(space.HasDecoysRemaining, "Decoys", space.DecoysRemaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            for (int i = next; i < _gauges.Length; i++) _gauges[i].Show(string.Empty, null, null, TacSimKitTone.Plain, false, Column);

            string fault = isTold ? TacSimHelmWords.Faults(isWreck, space.DamagedSubsystems) : string.Empty;
            TacSimKitWords.Switch(_sign, fault.Length > 0);
            TacSimKitWords.Switch(_fault, fault.Length > 0);
            if (fault.Length > 0)
            {
                says.Add(fault);
                const float from = Pad + Sign + 7f;
                float room = TacSimFrameLayout.ColumnWidth - from - Pad;
                _fault.text = TacSimKitWords.Cut(fault, room, part =>
                {
                    _fault.text = part;
                    return _fault.preferredWidth;
                });
                TacSimKitWords.Stand(_fault.rectTransform, from, FaultTop, room, 18f);
            }
            Words = string.Join("\n", says);
        }
    }
}
