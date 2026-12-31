using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace TacSim.World
{
    /// <summary>A room on the plan. <see cref="Place"/> is in meters, with north up.</summary>
    public readonly struct PlanRoom
    {
        public readonly string Id;
        public readonly string Name;
        public readonly Rect Place;

        public PlanRoom(string id, string name, Rect place)
        {
            Id = id;
            Name = name;
            Place = place;
        }
    }

    /// <summary>An opening in the wall between two rooms: where the wall is, and from where to where the two rooms share it.</summary>
    public readonly struct PlanDoor
    {
        /// <summary>The wall runs from west to east, and <see cref="Wall"/> is how far north it is.</summary>
        public readonly bool AlongX;
        public readonly float Wall, From, To;
        /// <summary>The whole side is open, and has no door in it.</summary>
        public readonly bool IsOpen;

        public PlanDoor(bool alongX, float wall, float from, float to, bool isOpen)
        {
            AlongX = alongX;
            Wall = wall;
            From = from;
            To = to;
            IsOpen = isOpen;
        }
    }

    /// <summary>A stair or a ladder in a room of the plan, and the room on another deck that it leads to.</summary>
    public readonly struct PlanStair
    {
        public readonly string Room, Leads;
        public readonly bool Up;

        public PlanStair(string room, string leads, bool up)
        {
            Room = room;
            Leads = leads;
            Up = up;
        }
    }

    /// <summary>
    /// One deck of a port, as the pack has it and as a player gets it: the packs that the client carries still have the rooms and the
    /// ways of the staff, which the server takes out of its own.
    /// </summary>
    public sealed class AtlasFloorPlan
    {
        /// <summary>In meters: walls this near are one wall, and a wall that two rooms share for less than this has no door.</summary>
        internal const float SameWall = 0.25f, LeastShared = 2.2f;

        /// <summary>The name of the deck, or of the place when it has only one deck and no name for it.</summary>
        public string Title = string.Empty;
        public readonly List<PlanRoom> Rooms = new List<PlanRoom>();
        public readonly List<PlanDoor> Doors = new List<PlanDoor>();
        public readonly List<PlanStair> Stairs = new List<PlanStair>();

        /// <param name="standsIn">The room of the player. It is on the plan also when it is one for the staff.</param>
        public static AtlasFloorPlan Of(AtlasNeighborhoodPack pack, int floor, string standsIn)
        {
            var plan = new AtlasFloorPlan();
            if (pack == null) return plan;
            string deck = DeckName(pack, floor);
            plan.Title = deck.Length > 0 ? deck : pack.Name ?? string.Empty;
            bool IsShown(AtlasRoomDef room) => !room.Restricted || room.EntryId == standsIn;

            var here = pack.Rooms.Values.Where(room => room.FloorIndex == floor && IsShown(room)).ToList();
            var names = here.ToDictionary(room => room.EntryId, room => NameOf(pack, room));
            foreach (var room in here)
            {
                string name = names[room.EntryId];
                // Two rooms with one name would be no help.
                if (names.Values.Count(other => other == name) > 1) name = room.Name;
                plan.Rooms.Add(new PlanRoom(room.EntryId, name, Rect.MinMaxRect(room.MinX, room.MinY, room.MaxX, room.MaxY)));
            }

            var paired = new HashSet<(string, string)>();
            foreach (var exit in pack.Exits)
            {
                if (exit.Hidden || exit.Locked || !pack.Rooms.TryGetValue(exit.FromRoom, out var a) || !pack.Rooms.TryGetValue(exit.ToRoom, out var b)) continue;
                if (!IsShown(a) || !IsShown(b)) continue;
                if (a.FloorIndex != b.FloorIndex)
                {
                    var (on, off) = a.FloorIndex == floor ? (a, b) : (b, a);
                    if (on.FloorIndex == floor) plan.Stairs.Add(new PlanStair(on.EntryId, off.EntryId, off.FloorIndex > floor));
                }
                else if (a.FloorIndex == floor && !paired.Contains((b.EntryId, a.EntryId)) && paired.Add((a.EntryId, b.EntryId)) &&
                    SharedWall(a, b, out bool alongX, out float wall, out float from, out float to))
                {
                    plan.Doors.Add(new PlanDoor(alongX, wall, from, to, exit.Mode == "open"));
                }
            }
            return plan;
        }

        /// <summary>The name of a deck, or nothing when the pack has none: the reader of the packs writes "Deck 0" there, which says nothing to anybody.</summary>
        internal static string DeckName(AtlasNeighborhoodPack pack, int floor) =>
            pack != null && pack.Floors.TryGetValue(floor, out var deck) && !string.IsNullOrEmpty(deck.Name) && deck.Name != $"Deck {floor}" ? deck.Name : string.Empty;

        /// <summary>
        /// The wall that two rooms of one deck share, if they do for long enough to have a door in it. The plan and the rooms in 3D both
        /// go by this, so that a door is in both or in none.
        /// </summary>
        internal static bool SharedWall(AtlasRoomDef a, AtlasRoomDef b, out bool alongX, out float wall, out float from, out float to)
        {
            bool Meets(float one, float other) => Mathf.Abs(one - other) < SameWall;
            alongX = Meets(a.MaxY, b.MinY) || Meets(b.MaxY, a.MinY);
            wall = from = to = 0f;
            if (alongX)
            {
                wall = Meets(a.MaxY, b.MinY) ? a.MaxY : a.MinY;
                from = Mathf.Max(a.MinX, b.MinX);
                to = Mathf.Min(a.MaxX, b.MaxX);
            }
            else if (Meets(a.MaxX, b.MinX) || Meets(b.MaxX, a.MinX))
            {
                wall = Meets(a.MaxX, b.MinX) ? a.MaxX : a.MinX;
                from = Mathf.Max(a.MinY, b.MinY);
                to = Mathf.Min(a.MaxY, b.MaxY);
            }
            return to - from >= LeastShared;
        }

        /// <summary>The stair of this deck on the way to a room of another one: the room where it is, and where it leads. Null for none.</summary>
        internal static (string Room, string Leads)? StairTo(AtlasNeighborhoodPack pack, string from, string to)
        {
            if (pack == null || string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || !pack.Rooms.TryGetValue(from, out var at)) return null;
            foreach (var (_, next) in pack.FindExitPath(from, to))
            {
                if (!pack.Rooms.TryGetValue(next, out var room)) return null;
                if (room.FloorIndex != at.FloorIndex) return (at.EntryId, next);
                at = room;
            }
            return null;
        }

        // ---- Names -------------------------------------------------------------------------------------------

        /// <summary>The name of a room, as short as the ways into it say it: "Registry" for "Registry &amp; Co-op Desk".</summary>
        internal static string NameOf(AtlasNeighborhoodPack pack, AtlasRoomDef room) => NameOf(room.Name, pack.Exits.Where(exit => !exit.Hidden)
            .Select(exit => exit.ToRoom == room.EntryId ? exit.ForwardLabel : exit.FromRoom == room.EntryId ? exit.ReverseLabel : null));

        internal static string NameOf(ShipUnitTemplate hull, ShipCompartmentDef room) => NameOf(room.Name, hull.Exits
            .Select(exit => exit.To == room.Id ? exit.ForwardLabel : exit.From == room.Id ? exit.ReverseLabel : null));

        /// <summary>
        /// The first of the labels of which every word also stands in the full name. "Receiving Stair" is the name of a way and not of
        /// the room at its end.
        /// </summary>
        internal static string NameOf(string fullName, IEnumerable<string> labelsOfTheWaysIn)
        {
            var known = new HashSet<string>(WordsOf(fullName));
            foreach (string label in labelsOfTheWaysIn)
            {
                // "Registry <N>": the letter in brackets is what the player can type.
                string name = Regex.Replace(label ?? string.Empty, @"\s*<[^<>]*>", string.Empty).Trim();
                var words = WordsOf(name);
                if (words.Count > 0 && words.TrueForAll(known.Contains)) return name;
            }
            return fullName ?? string.Empty;
        }

        private static List<string> WordsOf(string name) => (name ?? string.Empty).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => Regex.Replace(word.Trim('(', ')', '.', ','), "['’]s$", string.Empty).ToLowerInvariant()).Where(word => word.Length > 0).ToList();
    }
}
