using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>A room on the picture of a deck. All places are in units of the board, from the upper left corner of the picture down.</summary>
    internal sealed class DeckCell
    {
        internal string Id;
        /// <summary>The name, in one line or two.</summary>
        internal string[] Lines;
        internal bool IsCut;
        /// <summary>The width of its widest line, in the bold letters of the room of the player.</summary>
        internal float NameWidth;
        internal Rect Place;
        /// <summary>The box of the player and that of the quest stand this far inside the walls.</summary>
        internal float Inset;
        /// <summary>The room is too low for a line under the name, so "You" stands beside it.</summary>
        internal bool MarkBeside;
        /// <summary>How many stairs stand in its lower left corner.</summary>
        internal int Stairs;

        internal Rect Box => new Rect(Place.x + Inset, Place.y + Inset, Place.width - 2f * Inset, Place.height - 2f * Inset);
    }

    /// <summary>A stair on the picture, by its upper left corner.</summary>
    internal readonly struct DeckStair
    {
        internal readonly string Room, Leads;
        internal readonly bool Up;
        internal readonly Vector2 At;

        internal DeckStair(PlanStair stair, Vector2 at)
        {
            Room = stair.Room;
            Leads = stair.Leads;
            Up = stair.Up;
            At = at;
        }
    }

    internal sealed class DeckPicture
    {
        internal readonly List<DeckCell> Cells = new List<DeckCell>();
        /// <summary>The middle of each piece of a wall, with the ends of the doors. A wall has no width here.</summary>
        internal readonly List<(Vector2 From, Vector2 To)> Walls = new List<(Vector2, Vector2)>();
        internal readonly List<DeckStair> Stairs = new List<DeckStair>();
        /// <summary>The compartments of a hull stand apart, each in a thin box of its own.</summary>
        internal bool IsHull;
    }

    /// <summary>
    /// Puts the rooms of a deck into the picture. The deck is stretched by itself in each direction, and a room is never smaller than
    /// its name needs. The picture does not depend on where the player stands: it must not move with every room.
    /// </summary>
    internal static class TacSimDeckLayout
    {
        internal const float Width = 392f, Height = 180f;
        /// <summary>A deck of one room is no box over the whole picture.</summary>
        private const float MostPerMeterX = 5.5f, MostPerMeterY = 3.2f;
        internal const float LineHeight = 14f, MarkHeight = 13f;
        private const float Inset = 4f;
        /// <summary>A name has this much room on both sides of it together, within the walls.</summary>
        private const float AroundName = 16f;
        /// <summary>Between a name and what stands beside it, and between "You" and the diamond of the quest.</summary>
        internal const float Gap = 4f;
        /// <summary>"You" and the diamond, with the gaps before them.</summary>
        internal const float BesideName = 38f;
        /// <summary>A name with a mark under it has this much room over it and under it. Where it has less, the mark goes beside the name.</summary>
        internal const float Air = 3f;
        /// <summary>How high a room is for a name with "You" beside it, or under it, and for a name of two lines with "You" under it.</summary>
        private const float LowRoom = 26f, Room = 36f, HighRoom = 51f;

        private const float DoorWidth = 20f, Jamb = 8f;
        internal const float StairWidth = 18f, StairHeight = 10f;
        private const float FromWall = 8f;
        /// <summary>A stair with its arrow and the diamond of the quest, and with the gap to the next one in the same room.</summary>
        private const float StairWithMarks = 41f, StairStep = StairWithMarks + 5f;

        internal const float HullGap = 6f;
        private const int HullColumns = 3;
        /// <summary>By column and row. The decks of a hull lie over each other, so no true plan of it could be drawn.</summary>
        private static readonly Dictionary<string, (int column, int row)> HullPlaces = new Dictionary<string, (int, int)>
        {
            ["bridge"] = (1, 0), ["relay"] = (2, 0), ["crew"] = (0, 1), ["passage"] = (1, 1), ["airlock"] = (2, 1),
            ["bay"] = (0, 2), ["hold"] = (1, 2), ["engineering"] = (2, 2),
        };

        /// <param name="widthOf">How wide words are in the letters of the names, the bold ones of the room of the player.</param>
        internal static DeckPicture Lay(AtlasFloorPlan plan, Func<string, float> widthOf)
        {
            var picture = new DeckPicture();
            if (plan == null || plan.Rooms.Count == 0) return picture;
            var xs = Edges(plan.Rooms.SelectMany(room => new[] { room.Place.xMin, room.Place.xMax }));
            var ys = Edges(plan.Rooms.SelectMany(room => new[] { room.Place.yMin, room.Place.yMax }));
            float width = Mathf.Min(Width, (xs[xs.Count - 1] - xs[0]) * MostPerMeterX);
            float height = Mathf.Min(Height, (ys[ys.Count - 1] - ys[0]) * MostPerMeterY);

            var across = Strips(xs, width, plan.Rooms.Select(room => (At(xs, room.Place.xMin), At(xs, room.Place.xMax), room.Name.Split(' ').Max(widthOf) + AroundName + 2f)));
            float WidthOf(PlanRoom room) => across[At(xs, room.Place.xMax)] - across[At(xs, room.Place.xMin)];
            var up = Strips(ys, height, plan.Rooms.Select(room => (At(ys, room.Place.yMin), At(ys, room.Place.yMax), LeastHeight(room.Name, WidthOf(room), plan.Stairs.Exists(stair => stair.Room == room.Id), widthOf))));

            float left = (Width - width) * 0.5f, foot = (Height + height) * 0.5f;
            float X(float meters) => left + across[At(xs, meters)];
            float Y(float meters) => foot - up[At(ys, meters)];
            foreach (var room in plan.Rooms)
                picture.Cells.Add(Cell(room.Id, room.Name, Rect.MinMaxRect(X(room.Place.xMin), Y(room.Place.yMax), X(room.Place.xMax), Y(room.Place.yMin)), Inset, widthOf));
            foreach (var room in plan.Rooms) AddWalls(picture, room, plan.Doors, X, Y);
            foreach (var door in plan.Doors.Where(door => !door.IsOpen))
                foreach (float end in DoorGap(door, X, Y))
                    picture.Walls.Add(door.AlongX
                        ? (new Vector2(end, Y(door.Wall) - Jamb * 0.5f), new Vector2(end, Y(door.Wall) + Jamb * 0.5f))
                        : (new Vector2(X(door.Wall) - Jamb * 0.5f, end), new Vector2(X(door.Wall) + Jamb * 0.5f, end)));
            foreach (var stair in plan.Stairs)
            {
                var room = picture.Cells.Find(cell => cell.Id == stair.Room);
                picture.Stairs.Add(new DeckStair(stair, new Vector2(room.Place.xMin + FromWall + room.Stairs * StairStep, room.Place.yMax - FromWall - StairHeight)));
                room.Stairs++;
            }
            return picture;
        }

        internal static DeckPicture LayHull(ShipUnitTemplate hull, Func<string, float> widthOf)
        {
            var picture = new DeckPicture { IsHull = true };
            if (hull == null) return picture;
            // Without the file of her class the client makes up a ship that also has the cab of a rig.
            var rooms = hull.Compartments.Values.Where(room => room.Id != "cab" || hull.Compartments.Count == 1).ToList();
            var taken = new Dictionary<(int column, int row), ShipCompartmentDef>();
            foreach (var room in rooms.Where(room => HullPlaces.ContainsKey(room.Id))) taken[HullPlaces[room.Id]] = room;
            // One that this client does not know gets the next free place, from the middle for a single one, so that no compartment is missing.
            foreach (var room in rooms.Where(room => !HullPlaces.ContainsKey(room.Id)))
                taken[Free(taken.ContainsKey, rooms.Count == 1 ? HullColumns + 1 : 0)] = room;
            if (taken.Count == 0) return picture;
            int rows = Mathf.Max(HullColumns, taken.Keys.Max(place => place.row) + 1);
            float width = (Width - (HullColumns - 1) * HullGap) / HullColumns, height = (Height - (rows - 1) * HullGap) / rows;
            foreach (var (place, room) in taken.Select(one => (one.Key, one.Value)))
                picture.Cells.Add(Cell(room.Id, AtlasFloorPlan.NameOf(hull, room),
                    new Rect(place.column * (width + HullGap), place.row * (height + HullGap), width, height), 0f, widthOf));
            return picture;
        }

        private static (int column, int row) Free(Func<(int, int), bool> isTaken, int from)
        {
            while (isTaken((from % HullColumns, from / HullColumns))) from++;
            return (from % HullColumns, from / HullColumns);
        }

        // ---- The strips between the walls --------------------------------------------------------------------

        private static List<float> Edges(IEnumerable<float> all)
        {
            var edges = new List<float>();
            foreach (float edge in all.OrderBy(edge => edge))
                if (edges.Count == 0 || edge - edges[edges.Count - 1] >= AtlasFloorPlan.SameWall) edges.Add(edge);
            return edges;
        }

        private static int At(List<float> edges, float meters)
        {
            int nearest = 0;
            for (int i = 1; i < edges.Count; i++)
                if (Mathf.Abs(edges[i] - meters) < Mathf.Abs(edges[nearest] - meters)) nearest = i;
            return nearest;
        }

        /// <summary>
        /// Where each edge is, from 0 to the whole length: by the meters between them, and then with the strips of a room that is too small
        /// made wider, and all of them less, until every room has what it needs.
        /// </summary>
        private static float[] Strips(List<float> edges, float whole, IEnumerable<(int from, int to, float least)> rooms)
        {
            const int tries = 60;
            const float near = 0.25f;
            var needs = rooms.ToList();
            var strips = new double[edges.Count - 1];
            double meters = edges[edges.Count - 1] - edges[0];
            for (int i = 0; i < strips.Length; i++) strips[i] = (edges[i + 1] - edges[i]) * whole / meters;
            for (int round = 0; round < tries; round++)
            {
                double worst = 0;
                foreach (var (from, to, least) in needs)
                {
                    double has = 0;
                    for (int i = from; i < to; i++) has += strips[i];
                    if (has >= least - near) continue;
                    worst = Math.Max(worst, least - has);
                    for (int i = from; i < to; i++) strips[i] *= least / has;
                }
                double back = whole / strips.Sum();
                for (int i = 0; i < strips.Length; i++) strips[i] *= back;
                if (worst <= near) break;
            }
            var at = new float[edges.Count];
            double sum = 0;
            for (int i = 0; i < strips.Length; i++) at[i + 1] = (float)(sum += strips[i]);
            return at;
        }

        // ---- A room --------------------------------------------------------------------------------------------

        private static float LeastHeight(string name, float width, bool hasStair, Func<string, float> widthOf) =>
            Wrap(name, width - AroundName, 2, widthOf).lines.Length > 1 ? HighRoom : !hasStair && widthOf(name) + BesideName <= width - 2f * Inset ? LowRoom : Room;

        private static DeckCell Cell(string id, string name, Rect place, float inset, Func<string, float> widthOf)
        {
            var cell = new DeckCell { Id = id, Place = place, Inset = inset };
            float high = cell.Box.height, wide = place.width - AroundName;
            (cell.Lines, cell.IsCut) = Wrap(name, wide, high >= 2f * LineHeight ? 2 : 1, widthOf);
            if (cell.Lines.Length * LineHeight + MarkHeight > high)
            {
                cell.MarkBeside = true;
                (cell.Lines, cell.IsCut) = Wrap(name, Mathf.Min(wide, cell.Box.width - BesideName), cell.Lines.Length, widthOf);
            }
            cell.NameWidth = cell.Lines.Max(widthOf);
            return cell;
        }

        /// <summary>
        /// Where the name and the marks stand in the box of a room: in the middle, the marks under the name, or beside it in a low room.
        /// A stair in the corner keeps its place, and the words give way to it.
        /// </summary>
        /// <param name="marks">The width of "You", of the diamond and of the badges, or 0 for none of them.</param>
        /// <param name="lines">How many lines more stand under all that.</param>
        /// <param name="high">How high the marks are: a badge is higher than a word.</param>
        internal static (Rect name, Rect marks) WordsIn(DeckCell cell, float marks, int lines = 0, float high = MarkHeight)
        {
            var box = cell.Box;
            float name = cell.NameWidth, names = cell.Lines.Length * LineHeight;
            float y = (box.height - names - (marks > 0f ? high : 0f) - lines * MarkHeight) * 0.5f;
            var stairs = new Rect(FromWall - cell.Inset, box.height + cell.Inset - FromWall - StairHeight, cell.Stairs * StairStep, StairHeight);
            if (marks > 0f && (cell.MarkBeside || y < Air))
            {
                float left = (box.width - name - Gap - marks) * 0.5f, top = (box.height - names - lines * MarkHeight) * 0.5f;
                var alone = new Rect(left, top, name, names);
                bool fits = left >= Air && (cell.Stairs == 0 || !alone.Overlaps(stairs));
                if (cell.MarkBeside || fits) return (alone, new Rect(left + name + Gap, top + (names - high) * 0.5f, marks, high));
            }
            var words = new Rect((box.width - name) * 0.5f, y, name, names);
            var under = new Rect((box.width - marks) * 0.5f, y + names, marks, high);
            if (cell.Stairs == 0) return (words, under);
            if (words.Overlaps(stairs)) words.y = Mathf.Max(0f, stairs.yMin - names);
            under.y = words.yMax;
            if (marks <= 0f || !under.Overlaps(stairs)) return (words, under);
            under.x = Mathf.Min(stairs.xMax, box.width - marks);
            if (!under.Overlaps(stairs)) return (words, under);
            // The marks are too wide to stand beside the stair, so all of it goes up over it.
            words.y = Mathf.Max(0f, stairs.yMin - names - high);
            (under.x, under.y) = ((box.width - marks) * 0.5f, words.yMax);
            return (words, under);
        }

        /// <summary>A badge, and the least that its number can be read in.</summary>
        internal const float Badge = 18f, LeastBadge = MarkHeight;

        /// <summary>
        /// How large the badges are in this room, how many stand there, and whether `+2` for the others has room as well. As many as there
        /// can be, and those as large as they can be. The room does not grow for them: no room of the map may move while the quest goes on.
        /// </summary>
        /// <param name="before">The width of "You" and of the diamond, with the gap behind them, or 0.</param>
        /// <param name="wants">How many steps are done here.</param>
        /// <param name="moreWidth">How wide the words for so many others are.</param>
        /// <returns>No badge where not even one has room.</returns>
        internal static (float size, int count, bool more) BadgesIn(DeckCell cell, float before, int wants, Func<int, float> moreWidth)
        {
            var box = cell.Box;
            var stairs = new Rect(FromWall - cell.Inset, box.height + cell.Inset - FromWall - StairHeight, cell.Stairs * StairStep, StairHeight);
            bool Fits(float size, float marks)
            {
                var (name, at) = WordsIn(cell, marks, 0, size);
                return name.xMin >= 0f && at.xMin >= 0f && name.xMax <= box.width && at.xMax <= box.width && name.yMin >= -0.3f && at.yMin >= -0.3f && at.yMax <= box.height + 0.3f &&
                    (cell.Stairs == 0 || !at.Overlaps(stairs) && !name.Overlaps(stairs));
            }
            foreach (bool more in new[] { true, false })
                for (int count = wants; count > 0; count--)
                    for (float size = Badge; size >= LeastBadge; size--)
                        if (Fits(size, before + BadgesWidth(size, count, more ? wants - count : 0, moreWidth))) return (size, count, more && count < wants);
            return (Badge, 0, false);
        }

        /// <param name="others">How many do not stand there, for the words behind the badges, or 0.</param>
        internal static float BadgesWidth(float size, int count, int others, Func<int, float> moreWidth) =>
            count * size + (count - 1) * Gap + (others > 0 ? Gap + moreWidth(others) : 0f);

        /// <summary>The words on as many lines as they may have. A line that is too long, and the last one when there is more, ends in "…".</summary>
        private static (string[] lines, bool isCut) Wrap(string words, float width, int most, Func<string, float> widthOf)
        {
            var lines = new List<string>();
            foreach (string word in (words ?? string.Empty).Split(' '))
            {
                string longer = lines.Count == 0 ? word : $"{lines[lines.Count - 1]} {word}";
                if (lines.Count == 0 || widthOf(longer) > width) lines.Add(word);
                else lines[lines.Count - 1] = longer;
            }
            if (lines.Count > most)
            {
                string rest = string.Join(" ", lines.Skip(most - 1));
                lines.RemoveRange(most - 1, lines.Count - most + 1);
                lines.Add(rest);
            }
            bool isCut = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string fits = TacSimKitWords.Cut(lines[i], width, widthOf);
                isCut |= fits != lines[i];
                lines[i] = fits;
            }
            return (lines.ToArray(), isCut);
        }

        // ---- Walls and doors -----------------------------------------------------------------------------------

        /// <summary>The two ends of an opening: of a door in the middle, or of a side that is open but for a short piece at both ends.</summary>
        private static float[] DoorGap(PlanDoor door, Func<float, float> x, Func<float, float> y)
        {
            float a = door.AlongX ? x(door.From) : y(door.To), b = door.AlongX ? x(door.To) : y(door.From);
            float half = door.IsOpen ? (b - a) * 0.5f - Jamb : Mathf.Min(DoorWidth * 0.5f, (b - a) * 0.5f - Jamb * 0.5f);
            half = Mathf.Max(0f, half);
            return new[] { (a + b) * 0.5f - half, (a + b) * 0.5f + half };
        }

        private static void AddWalls(DeckPicture picture, PlanRoom room, List<PlanDoor> doors, Func<float, float> x, Func<float, float> y)
        {
            void Side(bool alongX, float wall, float from, float to)
            {
                float at = alongX ? x(from) : y(to), end = alongX ? x(to) : y(from), across = alongX ? y(wall) : x(wall);
                void Piece(float a, float b)
                {
                    if (b > a) picture.Walls.Add(alongX ? (new Vector2(a, across), new Vector2(b, across)) : (new Vector2(across, a), new Vector2(across, b)));
                }
                var gaps = doors.Where(door => door.AlongX == alongX && Mathf.Abs(door.Wall - wall) < AtlasFloorPlan.SameWall &&
                    door.From >= from - AtlasFloorPlan.SameWall && door.To <= to + AtlasFloorPlan.SameWall).Select(door => DoorGap(door, x, y)).OrderBy(gap => gap[0]);
                foreach (var gap in gaps)
                {
                    Piece(at, gap[0]);
                    at = Mathf.Max(at, gap[1]);
                }
                Piece(at, end);
            }
            var place = room.Place;
            Side(true, place.yMin, place.xMin, place.xMax);
            Side(true, place.yMax, place.xMin, place.xMax);
            Side(false, place.xMin, place.yMin, place.yMax);
            Side(false, place.xMax, place.yMin, place.yMax);
        }
    }
}
