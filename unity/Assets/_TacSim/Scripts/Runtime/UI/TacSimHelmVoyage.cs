using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Space;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The panel of the helm while the ship flies by itself: how long it still takes, what the drive does, and the flight with the ship on it. The
    /// same page stands while the ship is cleared to leave, while the server holds it at its berth, and while nobody has said where it is. Each part
    /// has a field of its own, so one that is missing takes nothing else with it.
    /// </summary>
    internal sealed class TacSimHelmVoyage : ITacSimHelmPage
    {
        internal const string ArrivesIn = "Arrives in", DriveIsOff = "The drive is off until the brake. The ship brakes and arrives by itself, also while you are logged off.";
        internal const string LetsGo = "The berth lets go", LiftsOff = "The ship lifts off the pad", Stays = TacSimHelmStopped.NoAct + " The plan stays filed.", NoPlace = "Place of the ship: unknown";
        private const float DriveLine = 20f, OverBar = 12f, BesideFigure = 14f, BesideLabel = 6f;

        private readonly TacSimHudController _hud;
        private readonly Func<SpaceFlightController> _space;
        private readonly RectTransform _root;
        private readonly TacSimHelmPen _pen;
        private readonly TacSimKitFlightBar _bar;
        private readonly TacSimHelmTow _tow;
        /// <summary>When a ship that is cleared arrives, on the clock of the client, as of the last draw.</summary>
        private double? _pendingUntil;
        private (long, int) _drawn;

        internal TacSimHelmVoyage(TacSimHudController hud, Func<SpaceFlightController> space, Font font)
        {
            (_hud, _space) = (hud, space);
            _root = TacSimKitChoices.Root(hud.Helm.Into, "HelmVoyage");
            _pen = new TacSimHelmPen(_root, font, hud.Helm.Acts);
            _bar = new TacSimKitFlightBar(_root, font);
            _tow = new TacSimHelmTow(_root, font);
        }

        internal TacSimKitFlightBar Bar => _bar;
        public string Words => _pen.Words;
        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public bool Leaves() => false;

        // ---- What is read -------------------------------------------------------------------------------------------

        /// <summary>The row of this ship in `hulls`, or null. That section is of the ship that the player commands, and the player can sit in another one.</summary>
        internal static JsonNode RowOf(TacSimHudController hud) =>
            TacSimFlightPage.RowOf(hud) is { } row && TacSimTradeAndShipState.NormalizeHullRef(row.Str("hull_id")) is { Length: > 0 } id && id == hud.Trade?.ShipHullId ? row : null;

        internal static TacSimPassageNow NowOf(TacSimHudController hud) => RowOf(hud) == null ? null : TacSimFlightPage.NowOf(hud);

        /// <summary>How much of the flight is over. Null when nobody said it.</summary>
        private static float? ProgressOf(TacSimTradeAndShipState trade, long? left)
        {
            if (trade == null || !trade.IsVoyageUnderWay) return null;
            float told = Mathf.Clamp01(trade.VoyageProgressPermille / 1000f);
            if (left is { } secs) return secs <= 0L || trade.VoyageEtaRealSeconds <= 0L ? 1f : 1f - (1f - told) * Mathf.Clamp01(secs / (float)trade.VoyageEtaRealSeconds);
            return told > 0f ? told : (float?)null;
        }

        // ---- The clock ----------------------------------------------------------------------------------------------

        private long? Left => _hud.HelmState.Board switch
        {
            TacSimHelmBoard.Voyage => _hud.Trade?.SecondsUntilArrival(Time.unscaledTime),
            TacSimHelmBoard.Cleared => _pendingUntil is { } until ? (long)Math.Floor(until - Time.unscaledTime) : (long?)null,
            _ => null,
        };

        /// <summary>Another value of it is another picture: a second under an hour, a minute over that, and nothing once the hour has passed.</summary>
        private (long, int) Moment => (!(Left is { } left) ? -1L : left <= 0L ? 0L : left < 3_600L ? left : 3_600L + left / 60L, TacSimHelmTow.SecondsLeft(_space()) ?? -1);

        public void Follow()
        {
            if (Moment != _drawn) _hud.Helm.Draw();
        }

        // ---- Drawing ------------------------------------------------------------------------------------------------

        public float Draw(float width)
        {
            _pen.Begin(width);
            _pendingUntil = null;
            bool hasBar = false, mayTow = false;
            switch (_hud.HelmState.Board)
            {
                case TacSimHelmBoard.Cleared: hasBar = Cleared(); break;
                case TacSimHelmBoard.Held: Held(); break;
                case TacSimHelmBoard.Unknown: _pen.Head(string.Empty, NoPlace); break;
                default: hasBar = mayTow = UnderWay(); break;
            }
            TacSimKitWords.Switch(_bar.Root, hasBar);
            _tow.Draw(_pen, mayTow ? _space() : null);
            _pen.Pen.Says.RemoveAll(string.IsNullOrEmpty);
            _drawn = Moment;
            return _pen.End();
        }

        private static string RouteOf(string from, string to, string without) =>
            string.IsNullOrEmpty(to) ? without : string.IsNullOrEmpty(from) ? $"To {to}" : $"{from} to {to}";

        private void Timed(string kicker, string title, long? left, string gameDays = null) =>
            _pen.Head(kicker, title, ArrivesIn, TacSimHelmWords.TimeLeft(left, gameDays), TacSimHelmWords.UnderTime(left, TacSimOwnTime.Now, gameDays), isFigure: true);

        /// <summary>It leaves a landing pad, which has no berth.</summary>
        private bool IsOnPad => _hud.Trade?.BerthState == "settled";

        private bool UnderWay()
        {
            var (trade, space) = (_hud.Trade, _space());
            long? left = Left;
            string leg = trade != null && trade.VoyageTotalLegs > 1 && trade.VoyageLeg > 0 ? $" · leg {trade.VoyageLeg} of {trade.VoyageTotalLegs}" : string.Empty;
            Timed("Under way" + leg, RouteOf(trade?.VoyageOrigin, trade?.VoyageDestination, "Under way"), left, TacSimHelmWords.GameDays(trade));

            var flight = trade?.VoyageFlight;
            float? progress = ProgressOf(trade, left);
            var part = flight != null && progress is { } at ? flight.Now(at).Kind : (TacSimFlight.Part?)null;
            // A frame of the cockpit can be from before the coast.
            int? thrust = part == null || part == TacSimFlight.Part.Coast ? null : space?.ToldThrustPermille;
            // Without a real time for the arrival the clock of the game stands, so no other part of the panel can have one.
            Drive(part == null ? null : flight.NowWords(progress.Value, isTimed: left != null), space?.ToldSpeedMps is { } mps ? TacSimHelmWords.Speed(mps) : null,
                thrust > 0 ? $"{(thrust.Value / 10f).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}%" : null);

            if (NowOf(_hud) is { } passage && passage.Legs.Count > 1)
            {
                _pen.Space(4f);
                _pen.Say(string.Join(" · ", passage.Legs.Select((_, i) => $"{passage.LegName(i)}: {passage.LegSays(i, isTimed: left != null)}")), TacSimPalette.TextSecondary);
            }
            var parts = flight?.Parts;
            ShowBar(parts, parts != null ? TacSimKitFlightBar.LegsOf(parts) : RowOf(_hud) is { } row ? TacSimFlightPage.SharesOf(row["voyage"]["legs"]) : null, progress);
            if (part == TacSimFlight.Part.Coast) _pen.Say(DriveIsOff, TacSimPalette.TextMuted, size: 12);
            return true;
        }

        /// <summary>What the drive does, and at the right end the speed and the throttle. Without any of them there is no line.</summary>
        private void Drive(string words, string speed, string throttle)
        {
            if (string.IsNullOrEmpty(words) && string.IsNullOrEmpty(speed) && string.IsNullOrEmpty(throttle)) return;
            float y = _pen.Take(DriveLine), right = TacSimHelmPen.Pad + _pen.Room;
            if (!string.IsNullOrEmpty(words)) _pen.Pen.Text(words, TacSimHelmPen.Pad, y, _pen.Room / 2f, 14, TacSimFace.Strong);
            void Figure(string name, string value)
            {
                if (string.IsNullOrEmpty(value)) return;
                right -= _pen.Pen.Text(value, 0f, y, 0f, 13, TacSimFace.Number, rightEnd: right, joins: name) + BesideLabel;
                right -= _pen.Pen.Text(name, 0f, y, 0f, ink: TacSimPalette.TextMuted, rightEnd: right, says: false) + BesideFigure;
            }
            Figure("throttle", throttle);
            Figure("speed", speed);
        }

        private void ShowBar(IReadOnlyList<(TacSimFlight.Part, float, float)> parts, IReadOnlyList<float> legs, float? progress)
        {
            _pen.Space(OverBar);
            float high = _bar.Show(parts, legs, progress, _pen.Room);
            _bar.Root.anchoredPosition = new Vector2(TacSimHelmPen.Pad, -_pen.Take(high));
            _pen.Space();
        }

        private bool Cleared()
        {
            var trade = _hud.Trade;
            var row = RowOf(_hud);
            var pending = row == null ? null : TacSimFlightPage.PendingOf(_hud);
            string to = string.IsNullOrEmpty(pending?.ToName) ? trade?.VoyageDestination : pending.ToName;
            if (pending?.SecondsLeft is { } secs && pending.TotalIcSecs is { } whole)
            {
                _pendingUntil = Time.unscaledTime + secs;
                Timed("Cleared to leave", RouteOf(trade?.ShipPortName, to, "Cleared to leave"), (long)secs);
                _pen.Say(IsOnPad ? LiftsOff : LetsGo, face: TacSimFace.Strong, size: 14);
                // The drive burns for as long as it brakes. That is all that the server sends of it before the ship leaves, and only for one leg.
                bool isKnown = pending.Legs == 1 && pending.CoastIcSecs is { } rest && rest >= 0L && rest < whole && row["voyage"]["pending"]["plan"].Str("law") == "flip";
                float burn = isKnown ? (whole - pending.CoastIcSecs.Value) / 2f / whole : 0f;
                var parts = !isKnown ? null : pending.CoastIcSecs > 0L
                    ? new[] { (TacSimFlight.Part.Burn, 0f, burn), (TacSimFlight.Part.Coast, burn, 1f - burn), (TacSimFlight.Part.Brake, 1f - burn, 1f) }
                    : new[] { (TacSimFlight.Part.Burn, 0f, 0.5f), (TacSimFlight.Part.Brake, 0.5f, 1f) };
                ShowBar(parts, null, 0f);
                return true;
            }
            _pen.Head("Cleared to leave", string.IsNullOrEmpty(to) ? "Cleared to leave" : $"Cleared for {to}");
            return false;
        }

        private void Held()
        {
            var trade = _hud.Trade;
            string at = string.IsNullOrEmpty(trade?.ShipPortName) ? IsOnPad ? "Held on the pad" : "Held at the berth" : $"Held at {trade.ShipPortName}";
            _pen.Head("Held", string.IsNullOrEmpty(trade?.VoyageDestination) ? at : $"{at}, cleared for {trade.VoyageDestination}");
            _pen.Space(4f);
            _pen.Line(NowOf(_hud)?.HeldText, TacSimKitLine.Tone.Reason);
            _pen.Space();
            // A clearance needs no plan. The plan is that of the ship that the player commands, and the player can sit in another one.
            _pen.Say(RowOf(_hud) != null && _hud.SailingPlan.Steps.Count > 0 ? Stays : TacSimHelmStopped.NoAct, TacSimPalette.TextMuted, size: 12);
        }
    }
}
