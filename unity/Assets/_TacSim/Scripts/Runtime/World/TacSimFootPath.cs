using System.Collections.Generic;
using UnityEngine;

namespace TacSim.World
{
    /// <summary>One doorway, stair or ramp on the way from room to room.</summary>
    internal readonly struct FootLeg
    {
        public readonly string From, To, Command;
        /// <summary>False when there is no opening. The walk leads to <see cref="Near"/>, and the server's command to <see cref="Far"/>.</summary>
        public readonly bool OnFoot;
        /// <summary>Where the character stands before it and behind it. Through an opening the line between the two is walked straight.</summary>
        public readonly Vector3 Near, Far;

        public FootLeg(string from, string to, string command, Vector3 near, Vector3 far, bool onFoot)
        {
            From = from;
            To = to;
            Command = command;
            Near = near;
            Far = far;
            OnFoot = onFoot;
        }
    }

    /// <summary>The way on foot around what stands in one room. A <see cref="Rect"/> here is x and z of the world.</summary>
    internal static class TacSimFootPath
    {
        /// <summary>The radius of the body, 0.34 m, and a hand's width.</summary>
        public const float BodyM = 0.42f;
        /// <summary>The place before a doorway. It must be farther than the band in which the room behind the doorway still counts.</summary>
        public const float BeforeM = 0.9f;
        /// <summary>The place behind a doorway, past the band of 0.85 m in which the old room still counts.</summary>
        public const float BehindM = 1.4f;
        /// <summary>The body steps over what is lower than this.</summary>
        public const float StepM = 0.5f;
        private const float HeadM = 1.9f;
        private const float SlackM = 0.02f;

        /// <summary>The place that the middle of the body cannot enter.</summary>
        public static Rect Grown(Rect block) => Grown(block, BodyM);

        private static Rect Grown(Rect block, float by) =>
            Rect.MinMaxRect(block.xMin - by, block.yMin - by, block.xMax + by, block.yMax + by);

        /// <summary>
        /// The way in one room of a world, past its things, its people and the <paramref name="hole"/> of a stair. Whoever
        /// stands on a stair goes to <paramref name="stairEnd"/> first. People may move, so when they leave no way it is
        /// planned as if they were not there. Null when there is still no way.
        /// </summary>
        public static List<Vector2> InRoom(Transform root, Rect room, float floorY, Rect? hole, Vector2? stairEnd, Vector2 from, Vector2 to)
        {
            // What was built in this frame has no place in the physics yet.
            Physics.SyncTransforms();
            foreach (bool withPeople in new[] { true, false })
            {
                var blocks = Blocks(root, room, floorY, withPeople);
                if (hole.HasValue) blocks.Add(hole.Value);
                var way = Around(stairEnd ?? from, to, room, blocks);
                if (way == null) continue;
                if (stairEnd.HasValue) way.Insert(0, stairEnd.Value);
                return way;
            }
            return null;
        }

        /// <summary>What a body bumps into in this room: solid things between knee and head. A doorway is a gap between two walls.</summary>
        public static List<Rect> Blocks(Transform root, Rect room, float floorY, bool withPeople = true)
        {
            var blocks = new List<Rect>();
            Rect near = Grown(room, 0.5f);
            foreach (var solid in root.GetComponentsInChildren<Collider>())
            {
                if (!solid.enabled || solid.isTrigger || (!withPeople && solid is CapsuleCollider)) continue;
                Bounds box = solid.bounds;
                if (box.size.sqrMagnitude <= 0f || box.max.y <= floorY + StepM || box.min.y >= floorY + HeadM) continue;
                Rect block = Rect.MinMaxRect(box.min.x, box.min.z, box.max.x, box.max.z);
                if (block.Overlaps(near)) blocks.Add(block);
            }
            return blocks;
        }

        /// <summary>
        /// The way around the blocks, without <paramref name="from"/>. A start or an end inside a block moves to the
        /// nearest free place. Null when there is no way.
        /// </summary>
        public static List<Vector2> Around(Vector2 from, Vector2 to, Rect room, IReadOnlyList<Rect> blocks)
        {
            var walls = new List<Rect>(blocks.Count);
            foreach (Rect block in blocks) walls.Add(Grown(block));
            var corners = new List<Vector2>();
            foreach (Rect wall in walls)
            {
                Rect outside = Grown(wall, SlackM);
                foreach (var corner in new[] { outside.min, outside.max, new Vector2(outside.xMin, outside.yMax), new Vector2(outside.xMax, outside.yMin) })
                    if (room.Contains(corner) && IsFree(corner, walls)) corners.Add(corner);
            }

            Vector2? start = NearestFree(from, room, walls, corners);
            Vector2? goal = NearestFree(to, room, walls, corners);
            if (!start.HasValue || !goal.HasValue) return null;
            var way = new List<Vector2>();
            if (start.Value != from) way.Add(start.Value);
            if (IsClear(start.Value, goal.Value, walls))
            {
                way.Add(goal.Value);
                return way;
            }

            // A*. A line of sight is tested only from the place that is looked at: a crowded room has some hundred corners.
            var places = new List<Vector2>(corners) { goal.Value, start.Value };
            int last = places.Count - 1, end = places.Count - 2;
            var walked = new float[places.Count];
            var before = new int[places.Count];
            var done = new bool[places.Count];
            for (int i = 0; i < last; i++) walked[i] = float.MaxValue;
            while (true)
            {
                int at = -1;
                float best = float.MaxValue;
                for (int i = 0; i < places.Count; i++)
                {
                    if (done[i] || walked[i] == float.MaxValue) continue;
                    float whole = walked[i] + Vector2.Distance(places[i], goal.Value);
                    if (whole < best) (at, best) = (i, whole);
                }
                if (at < 0) return null;
                if (at == end) break;
                done[at] = true;
                for (int i = 0; i < places.Count; i++)
                {
                    float there = walked[at] + Vector2.Distance(places[at], places[i]);
                    if (done[i] || there >= walked[i] || !IsClear(places[at], places[i], walls)) continue;
                    walked[i] = there;
                    before[i] = at;
                }
            }
            int first = way.Count;
            for (int i = end; i != last; i = before[i]) way.Insert(first, places[i]);
            return way;
        }

        private static bool IsFree(Vector2 place, List<Rect> walls)
        {
            foreach (Rect wall in walls)
                if (wall.Contains(place)) return false;
            return true;
        }

        private static Vector2? NearestFree(Vector2 place, Rect room, List<Rect> walls, List<Vector2> corners)
        {
            if (IsFree(place, walls)) return place;
            Vector2? nearest = null;
            void Take(Vector2 other)
            {
                if (!nearest.HasValue || Vector2.Distance(place, other) < Vector2.Distance(place, nearest.Value)) nearest = other;
            }
            foreach (var corner in corners) Take(corner);
            foreach (Rect wall in walls)
            {
                if (!wall.Contains(place)) continue;
                Rect outside = Grown(wall, SlackM);
                foreach (var edge in new[]
                {
                    new Vector2(outside.xMin, place.y), new Vector2(outside.xMax, place.y),
                    new Vector2(place.x, outside.yMin), new Vector2(place.x, outside.yMax),
                })
                    if (room.Contains(edge) && IsFree(edge, walls)) Take(edge);
            }
            return nearest;
        }

        /// <summary>True when the straight line between two places crosses no wall. To touch an edge is no crossing.</summary>
        private static bool IsClear(Vector2 a, Vector2 b, List<Rect> walls)
        {
            foreach (Rect wall in walls)
            {
                float enters = 0f, leaves = 1f;
                if (Clip(a.x, b.x - a.x, wall.xMin, wall.xMax, ref enters, ref leaves) &&
                    Clip(a.y, b.y - a.y, wall.yMin, wall.yMax, ref enters, ref leaves) &&
                    leaves - enters > 1e-5f)
                    return false;
            }
            return true;
        }

        private static bool Clip(float at, float delta, float min, float max, ref float enters, ref float leaves)
        {
            if (Mathf.Abs(delta) < 1e-6f) return at > min && at < max;
            float one = (min - at) / delta, other = (max - at) / delta;
            enters = Mathf.Max(enters, Mathf.Min(one, other));
            leaves = Mathf.Min(leaves, Mathf.Max(one, other));
            return enters < leaves;
        }
    }
}
