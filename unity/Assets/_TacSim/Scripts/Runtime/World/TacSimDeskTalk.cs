using System;
using System.Collections.Generic;
using TacSim.UI;
using UnityEngine;

namespace TacSim.World
{
    /// <summary>
    /// What [E] reaches at a manned counter. The person stands behind the desk, so from the front the desk is always the nearer
    /// of the two. Each desk knows its people (<see cref="WorldInteractable.People"/>), and they know their desks.
    /// </summary>
    internal static class TacSimDeskTalk
    {
        private const float BodyRadiusM = 0.38f;
        private const float BodyHeightM = 1.9f;

        /// <summary>The place on a thing that the reach is measured to.</summary>
        private static Vector3 Middle(WorldInteractable one) => one.transform.position + Vector3.up * 0.6f;

        private static bool IsLive(WorldInteractable one) => one != null && one.isActiveAndEnabled;

        private static bool IsPerson(WorldInteractable one) => one.kind == InteractableKind.NpcActor && !one.isRemotePlayer;

        /// <summary>
        /// Whether one who stands here can use a thing. A manned desk and its people are in reach along the whole of their part of
        /// the counter, and not only before the middle of it.
        /// </summary>
        public static bool IsInReach(WorldInteractable one, Vector3 eye)
        {
            if (Vector3.Distance(Middle(one), eye) <= one.maxInteractDistance) return true;
            if (one.People.Exists(IsLive)) return IsBefore(one, eye);
            return one.Desks.Exists(desk => IsLive(desk) && IsBefore(desk, eye));
        }

        private static bool IsBefore(WorldInteractable desk, Vector3 eye) => DistanceTo(desk, eye) <= desk.maxInteractDistance;

        /// <summary>How far it is to the nearest place along a desk.</summary>
        private static float DistanceTo(WorldInteractable desk, Vector3 eye)
        {
            Vector3 at = Middle(desk);
            float half = desk.transform.lossyScale.x * 0.5f;
            at.x = Mathf.Clamp(eye.x, at.x - half, at.x + half);
            return Vector3.Distance(at, eye);
        }

        /// <summary>A counter runs from west to east. It is between two who stand on different sides of it.</summary>
        private static bool IsBetween(WorldInteractable desk, Vector3 one, Vector3 other) =>
            (one.z - desk.transform.position.z) * (other.z - desk.transform.position.z) < 0f;

        /// <summary>The middle of the view is on the body of this person. Of one behind a counter it must be on what shows above it.</summary>
        private static bool IsAimedAt(WorldInteractable who, Vector3 eye, Vector3 viewFrom, Vector3 viewDir)
        {
            Vector3 feet = who.transform.position;
            Vector2 flat = new Vector2(viewDir.x, viewDir.z);
            Vector2 to = new Vector2(feet.x - viewFrom.x, feet.z - viewFrom.z);
            // Whoever stands behind the player's back is before the camera too.
            if (flat.sqrMagnitude < 1e-6f || Vector2.Dot(new Vector2(feet.x - eye.x, feet.z - eye.z), flat) <= 0f) return false;
            float along = Vector2.Dot(to, flat) / flat.sqrMagnitude;
            if (along <= 0f || (to - flat * along).magnitude > BodyRadiusM) return false;
            float height = viewFrom.y + viewDir.y * along;
            float from = feet.y;
            foreach (var desk in who.Desks)
                if (IsLive(desk) && IsBetween(desk, eye, feet)) from = Mathf.Max(from, desk.transform.position.y + desk.transform.lossyScale.y * 0.5f);
            return height >= from && height <= feet.y + BodyHeightM;
        }

        /// <summary>Who of a desk is spoken to: one who has something for the player before the others, and of those the nearest.</summary>
        private static WorldInteractable PersonAt(WorldInteractable desk, Vector3 eye, Func<WorldInteractable, bool> hasSomething)
        {
            WorldInteractable best = null;
            bool bestHas = false;
            foreach (var who in desk.People)
            {
                if (!IsLive(who)) continue;
                bool has = hasSomething != null && hasSomething(who);
                if (best != null && (has != bestHas ? bestHas : Vector3.Distance(Middle(who), eye) >= Vector3.Distance(Middle(best), eye))) continue;
                best = who;
                bestHas = has;
            }
            return best;
        }

        /// <summary>
        /// What [E] uses here, and whom [F] talks to. In this order: the person that the player has targeted, if this
        /// is not the desk of another, the one in the middle of the view, and what is nearest. Is that a manned desk, it is its person who has something for the player, and
        /// else the desk.
        /// </summary>
        /// <param name="near">What has a body near the player. A thing may stand in it twice.</param>
        /// <param name="aims">False for a view that is not on what the player walks to.</param>
        public static (WorldInteractable Use, WorldInteractable Talk) Pick(IEnumerable<WorldInteractable> near, WorldInteractable selected,
            Vector3 eye, Vector3 viewFrom, Vector3 viewDir, bool aims, Func<WorldInteractable, bool> hasSomething)
        {
            WorldInteractable aimed = null, best = null, manned = null;
            float bestScore = float.MaxValue;
            void Aim(WorldInteractable who)
            {
                if (!IsLive(who) || !IsPerson(who) || !IsInReach(who, eye) || !IsAimedAt(who, eye, viewFrom, viewDir)) return;
                if (aimed == null || Vector3.Distance(Middle(who), eye) < Vector3.Distance(Middle(aimed), eye)) aimed = who;
            }
            foreach (var one in near)
            {
                if (!IsLive(one) || !IsInReach(one, eye)) continue;
                if (one.People.Exists(IsLive) && (manned == null || DistanceTo(one, eye) < DistanceTo(manned, eye))) manned = one;
                if (aims)
                {
                    Aim(one);
                    // At the end of a long counter its person is farther away than what is looked for.
                    foreach (var who in one.People) Aim(who);
                }
                Vector3 delta = Middle(one) - eye;
                float dist = delta.magnitude;
                float score = dist + (dist > 0.1f ? (1f - Vector3.Dot(viewDir, delta / dist)) * 1.6f : 0f);
                if (score < bestScore) (best, bestScore) = (one, score);
            }
            // A target stays when the player walks on. At the desk of another a keeper gives way, and whoever has no desk gives way
            // to one who is looked at or has something for the player.
            if (IsLive(selected) && IsPerson(selected) && IsInReach(selected, eye) &&
                (manned == null || selected.Desks.Contains(manned) ||
                 (selected.Desks.Count == 0 && aimed == null && !manned.People.Exists(who => IsLive(who) && hasSomething != null && hasSomething(who)))))
                return (selected, selected);
            if (aimed != null) return (aimed, aimed);
            if (best == null) return (null, null);

            if (best.kind == InteractableKind.RoomDetailPlaque)
            {
                // A plaque beside a counter does not hide who stands behind it from one who looks that way.
                foreach (var one in near)
                {
                    Vector3 to = IsLive(one) ? one.transform.position - eye : Vector3.zero;
                    if (!IsLive(one) || one.People.Count == 0 || !IsInReach(one, eye) || Mathf.Abs(to.x) > one.transform.lossyScale.x * 0.5f || to.z * viewDir.z <= 0f) continue;
                    var who = PersonAt(one, eye, hasSomething);
                    if (who != null) return (hasSomething != null && hasSomething(who) ? who : best, who);
                }
                return (best, null);
            }
            var at = best.People.Count > 0 ? best : best.Desks.Find(one => IsLive(one) && IsBetween(one, eye, best.transform.position));
            var person = at != null ? PersonAt(at, eye, hasSomething) : null;
            if (person == null) return (best, IsPerson(best) ? best : null);
            return hasSomething != null && hasSomething(person) ? (person, person) : (at, person);
        }

        // ---- What the keys say ------------------------------------------------------------------------------

        /// <summary>What [E] does, and behind it what [F] does when that is something else.</summary>
        /// <param name="about">What is known of a person or a thing.</param>
        public static List<TacSimPromptBlock> Prompt(WorldInteractable use, WorldInteractable talk, Func<WorldInteractable, TacSimNearby> about)
        {
            var blocks = new List<TacSimPromptBlock> { Block("E", about(use)) };
            if (talk != null && talk != use) blocks.Add(Block("F", about(talk)));
            return blocks;
        }

        private static TacSimPromptBlock Block(string key, TacSimNearby one)
        {
            if (!one.IsPerson)
                return one.WhyShut != null ? new TacSimPromptBlock(key, one.Name, one.WhyShut, tone: TacSimPromptTone.Blocked)
                    : new TacSimPromptBlock(key, one.Name, one.IsShop ? "Open shop" : one.IsDesk ? "Open desk" : one.About);
            if (one.RigFirst != null) return new TacSimPromptBlock(key, "Recover rig first", one.RigFirst, tone: TacSimPromptTone.Blocked);

            // With another player one talks in the log. The key picks them, and their frame has the rest.
            if (one.IsPilot) return new TacSimPromptBlock(key, one.Name, "Page, look or mail", TacSimNearby.Far(one.Metres));

            string talk = $"Talk to {one.Name}", quest = one.News?.QuestTitle ?? string.Empty;
            // A person's own line is long, and gives way. What they want of the player does not.
            string role = one.About.Length > 0 ? TacSimKitWords.Cut(one.About, LongestRole, words => words.Length) : one.Role ?? string.Empty;
            switch (one.Mark)
            {
                case TacSimMark.TurnIn:
                    return new TacSimPromptBlock(key, $"Turn in to {one.Name}", quest, More(one), TacSimPromptTone.Quest);
                case TacSimMark.Offer:
                    string offers = one.More > 0 ? $"ffers {one.More + 1} quests" : "ffers a quest";
                    return new TacSimPromptBlock(key, talk, role, (role.Length > 0 ? "o" : "O") + offers, TacSimPromptTone.Quest);
                case TacSimMark.InHand:
                    return new TacSimPromptBlock(key, talk, quest.Length > 0 ? $"In hand: {quest}" : "In hand", More(one));
                case TacSimMark.Passenger:
                case TacSimMark.Crew:
                    return new TacSimPromptBlock(key, talk, quest, TacSimNearby.Far(one.Metres));
                default:
                    return new TacSimPromptBlock(key, talk, role, TacSimNearby.Far(one.Metres));
            }
        }

        /// <summary>How many letters of what the cast says of a person stand in the prompt.</summary>
        private const int LongestRole = 60;

        private static string More(TacSimNearby one) => one.More > 0 ? $"{one.More} more" : null;

        // ---- How far, and the way there ---------------------------------------------------------------------

        /// <summary>How far a thing is from the feet of the player: to the nearest place along a desk, and to the middle of anything else.</summary>
        internal static float Metres(WorldInteractable one, Vector3 feet)
        {
            Vector3 way = one.transform.position - feet;
            if (one.kind != InteractableKind.StationServiceDesk) return way.magnitude;
            float half = one.transform.lossyScale.x * 0.5f;
            way.x = Mathf.Max(0f, Mathf.Abs(way.x) - half);
            return way.magnitude;
        }

        /// <summary>How near the character comes to a person with no desk between them.</summary>
        private const float BesideM = 1.4f;

        /// <summary>
        /// Where one stands to use a thing or to talk to a person: at the front of their desk, or a step before them on the side that the
        /// walk comes from. The nearest place to somebody behind a counter can be behind the counter too.
        /// </summary>
        internal static Vector3 PlaceBefore(WorldInteractable one, Vector3 from)
        {
            if (one.hasCustomTargetRingWorldPos) return one.customTargetRingWorldPos;
            Vector3 at = one.transform.position;
            var desk = one.Desks.Find(it => IsLive(it) && it.hasCustomTargetRingWorldPos && IsBetween(it, at, it.customTargetRingWorldPos));
            if (desk != null) return desk.customTargetRingWorldPos;
            Vector3 way = from - at;
            way.y = 0f;
            if (way.magnitude <= BesideM) return new Vector3(from.x, at.y, from.z);
            return at + way.normalized * BesideM;
        }
    }
}
