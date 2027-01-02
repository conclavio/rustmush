using System;
using System.Globalization;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The header of a fight: in which simulator or field and what is played, the callsign, and under it the player's own time, the place and the heading. The
    /// words stand in <see cref="TacSimPlaceHeader"/>, and this part only hands them over. What is seen over the scene has no card of its own, so it comes and
    /// goes with this part: the names of contacts and places, and of the older marks in the middle only those of a hit.
    /// </summary>
    internal sealed class TacSimFightHeader : ITacSimGroundPart
    {
        /// <summary>A place is near within so many meters.</summary>
        internal const float NearM = 300f;

        private readonly TacSimHudController _hud;
        private readonly Action _again;
        private readonly TacSimFightNames _names;

        /// <param name="again">Makes the header write its words anew.</param>
        internal TacSimFightHeader(TacSimHudController hud, Action again, TacSimFightNames names) => (_hud, _again, _names) = (hud, again, names);

        internal TacSimFightNames Names => _names;
        internal TacSimGroundHeader.Said? Now => _hud.IsFighting && _hud.Fight.Frame != null ? Of(_hud.Fight, TacSim.Time.Now) : (TacSimGroundHeader.Said?)null;

        internal static TacSimGroundHeader.Said Of(TacSimFight fight, DateTime own)
        {
            var frame = fight.Frame;
            string time = $"{own.ToString("HH:mm", CultureInfo.InvariantCulture)} your time", place = PlaceOf(fight);
            string heading = fight.HeadingDeg is { } degrees ? $"heading {TacSimUnitCard.Degrees(degrees)}" : null;
            return new TacSimGroundHeader.Said(Kicker(frame, fight.State.Where, fight.Size), frame.Callsign, Join(time, place, heading), Join(time, place));
        }

        /// <summary>`Simulator center · Hold 6 v 6`, `Onboard simulator · Salt Moth · Skirmish 1 v 1` or `Open field 1 · Ahuna Flank`.</summary>
        internal static string Kicker(TacSimFightFrame frame, TacSimFightWhere where, (int Red, int Blue)? size)
        {
            if (where == TacSimFightWhere.Field) return Join(frame.Campaign?.No is { } no ? $"Open field {no}" : "Open field", frame.Campaign?.Site);
            return Join(where == TacSimFightWhere.Bay ? "Onboard simulator" : "Simulator center", where == TacSimFightWhere.Bay ? frame.ShipSim?.Hull : null, Played(frame, size));
        }

        /// <summary>`Hold 6 v 6`. Without a running match in the newest answer nobody knows the size, and a range has no two sides.</summary>
        internal static string Played(TacSimFightFrame frame, (int Red, int Blue)? size)
        {
            string mode = TacSimFightWords.Inside(frame.Mode);
            if (mode.Length == 0) return null;
            mode = char.ToUpperInvariant(mode[0]) + mode.Substring(1);
            return size is { } sides && frame.Mode != "range" ? $"{mode} {sides.Red} v {sides.Blue}" : mode;
        }

        /// <summary>`near The Ford` within 300 m of it, and else the square. Null while nobody knows either.</summary>
        internal static string PlaceOf(TacSimFight fight)
        {
            if (!(SquareOf(fight) is { } cell)) return null;
            return fight.Ground?.Near(cell, NearM) is { } place ? $"near {place.Name}" : TacSimFightWords.Square(cell);
        }

        /// <summary>The square where the machine is at this moment.</summary>
        internal static (int X, int Y)? SquareOf(TacSimFight fight) =>
            fight.At is { } at ? (Mathf.FloorToInt(at.x / TacSimFightFrame.MetersOfCell), Mathf.FloorToInt(at.y / TacSimFightFrame.MetersOfCell)) : fight.Frame?.Cell;

        private static string Join(params string[] parts) => string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));

        public void Draw(Rect at)
        {
            _again();
            _names.Draw();
        }

        public void SetShown(bool on)
        {
            _again();
            _names.SetShown(on);
            if (_hud.TacticalBrackets != null) _hud.TacticalBrackets.OnlyHits = on;
        }

        public void Follow() => _names.Follow();
        public bool Leaves() => false;

        public void Reset()
        {
            _again();
            _names.Reset();
        }

        public string Words => Now is { } said ? $"{said.Kicker}\n{said.Title}\n{said.Line}" : string.Empty;
    }
}
