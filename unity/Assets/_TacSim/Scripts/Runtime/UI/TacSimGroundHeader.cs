using System;
using System.Globalization;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The place on the ground of a site: what machine it is and where, its name, and under it the player's own time, its square and the ship. The words
    /// stand in <see cref="TacSimPlaceHeader"/>, which heads every screen without a strip, and this part only hands them over.
    /// </summary>
    internal sealed class TacSimGroundHeader : ITacSimGroundPart
    {
        /// <summary>The three lines. <see cref="Shorter"/> is the last one where it has no room.</summary>
        internal readonly struct Said
        {
            internal readonly string Kicker, Title, Line, Shorter;
            internal Said(string kicker, string title, string line, string shorter) => (Kicker, Title, Line, Shorter) = (kicker, title, line, shorter);
        }

        private readonly TacSimHudController _hud;
        private readonly Action _again;

        /// <param name="again">Makes the header write its words anew.</param>
        internal TacSimGroundHeader(TacSimHudController hud, Action again) => (_hud, _again) = (hud, again);

        internal Said? Now => _hud.IsOnGround ? Of(_hud.Ground, _hud.SurfaceStage?.RoverCellNow, _hud.Trade, TacSim.Time.Now) : (Said?)null;

        /// <param name="moving">The square where the rig of the newest map is at this moment. It counts only while that is the picked one.</param>
        internal static Said Of(TacSimGround ground, (int X, int Y)? moving, TacSimTradeAndShipState trade, DateTime own)
        {
            var rig = ground.RigNow(ground.Slot);
            string site = ground.Site?.Site ?? string.Empty;
            string kicker = Join("Rover rig", rig.Row?.Mark, WithBody(site));
            string time = $"{own.ToString("HH:mm", CultureInfo.InvariantCulture)} your time", place = TacSimRigPlace.Square(rig, ground.Site?.Addressed == ground.Slot ? moving : null);
            string ship = trade != null && trade.IsOnPad && ground.ShipName.Length > 0 ? $"{ground.ShipName} on the pad" : null;
            return new Said(kicker, $"Rig {ground.Slot}", Join(time, place, ship), Join(time, place));
        }

        /// <summary>`Ahuna Flank, Ceres`. A site that the reference does not have stands alone.</summary>
        private static string WithBody(string site)
        {
            string id = site.Length == 0 ? null : TacSimReference.SiteIds.FirstOrDefault(one => TacSimReference.PortName(one) == site);
            return id == null ? site : $"{site}, {TacSimGroundWords.Capital(TacSimReference.BodyOfPort(id))}";
        }

        private static string Join(params string[] parts) => string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));

        public void Draw(Rect at) => _again();
        public void SetShown(bool on) => _again();
        public void Follow() { }
        public bool Leaves() => false;
        public void Reset() => _again();
        public string Words => Now is { } said ? $"{said.Kicker}\n{said.Title}\n{said.Line}" : string.Empty;
    }

    /// <summary>Where a rig is, in the words of the header and of its card.</summary>
    internal static class TacSimRigPlace
    {
        /// <summary>`square (110, 94)`, `in the bay`, `on the ramp`, or null while nobody has said it.</summary>
        internal static string Square(TacSimGroundWords.RigNow rig, (int X, int Y)? moving = null)
        {
            if (rig.IsAway) return "not on this site";
            if (rig.IsInBay) return TacSimGroundWords.InTheBay;
            if (!rig.IsOut) return null;
            if ((moving ?? rig.Row?.Cell) is { } cell) return $"square ({cell.X}, {cell.Y})";
            return rig.Doing?.Kind == "launch" ? "on the ramp" : null;
        }

        /// <summary>The line of the card: what it does and where, as `out, mining at J45`, `at hole N241` or `in the bay`.</summary>
        internal static string Words(TacSimGroundWords.RigNow rig, TacSimSiteView.Row here)
        {
            if (!rig.IsKnown || !rig.IsOut && !rig.IsInBay && !rig.IsAway) return $"place {TacSimGroundWords.Unknown}";
            if (!rig.IsOut) return Square(rig);
            if (rig.Ask is { Addr: { Length: > 0 } hole }) return $"at hole {hole}";
            string at = here == null ? null : here.IsField ? $"in field {here.Target}" : $"at {here.Target}";
            if (rig.Doing != null)
            {
                // A rig that goes on its way is at no place, and its square stands over the card.
                string does = TacSimGroundWords.Chip(rig).Words, where = rig.Run?.Addr is { Length: > 0 } addr ? $"at {addr}" : rig.Doing.Kind is "drive" or "recover" or "launch" ? null : at;
                return where == null ? does : $"{does} {where}";
            }
            string plan = rig.WorksPlan ? rig.Plan != null ? $"on plan {rig.Plan.No}, " : "on a plan, " : string.Empty;
            at ??= rig.Row?.Cell != null ? $"at {Square(rig)}" : "out";
            return plan + at;
        }
    }
}
