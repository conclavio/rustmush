using System;
using System.Globalization;
using System.Text.RegularExpressions;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.World
{
    /// <summary>
    /// What the client knows of a person or a thing around the player, in plain words. The frame of the target, the prompt of the
    /// keys and the names over people all go by it, so that they never say different things.
    /// </summary>
    internal sealed class TacSimNearby
    {
        private const string TalkTo = "Talk to ";

        public string Name = string.Empty;
        /// <summary>What the pack or the game says of them, whole. Empty when it says nothing.</summary>
        public string About = string.Empty;
        /// <summary>One or a few words for a label: the shop that they keep, "Passenger", "Pilot". Null when nothing says it.</summary>
        public string Role;
        public bool IsPerson;
        public bool IsPilot;
        public bool IsShop;
        public bool IsDesk;
        public TacSimMark Mark;
        /// <summary>The mark as the server sent it, or null.</summary>
        public MushNpcQuestMarker News;
        /// <summary>How many other quests this person has.</summary>
        public int More;
        /// <summary>From the feet of the player, or null when nobody measures it.</summary>
        public float? Metres;
        public bool InReach = true;
        /// <summary>Why it cannot be used now, as a sentence, or null.</summary>
        public string WhyShut;
        /// <summary>The quest can be handed in only when the rig is back. This says what is aboard of its ore. Null when it is not so.</summary>
        public string RigFirst;
        /// <summary>The next step of the quest is at this thing.</summary>
        public bool IsQuestPlace;

        /// <summary>What the thing itself says.</summary>
        public static TacSimNearby Of(WorldInteractable one)
        {
            var it = new TacSimNearby
            {
                IsPerson = one.kind == InteractableKind.NpcActor,
                IsPilot = one.kind == InteractableKind.NpcActor && one.isRemotePlayer,
                IsDesk = one.kind == InteractableKind.StationServiceDesk,
            };
            it.IsShop = it.IsDesk && (one.commandOrKey ?? string.Empty).StartsWith(TacSimShops.Desk, StringComparison.Ordinal);
            it.Name = it.IsPerson ? NameOf(one) : Plain(one.promptTitle);
            // The line of a person is what the cast says of them. The one of their prompt is an instruction to the player.
            it.About = it.IsPerson ? (one.detailBody ?? string.Empty).Trim() : Plain(one.promptSubtitle);
            if (it.IsPilot) it.Role = "Pilot";
            return it;
        }

        /// <summary>The name of a person as it is, without markup.</summary>
        public static string NameOf(WorldInteractable who)
        {
            if (!string.IsNullOrEmpty(who.commandOrKey)) return who.commandOrKey;
            string title = Plain(who.promptTitle);
            return title.StartsWith(TalkTo, StringComparison.Ordinal) ? title.Substring(TalkTo.Length) : title;
        }

        /// <summary>The titles of the world are rich text, and the parts of the frame show plain text.</summary>
        internal static string Plain(string rich) => Regex.Replace(rich ?? string.Empty, "<[^<>]*>", string.Empty).Trim();

        /// <summary>`2.3 m`, the same on a computer of any language. Empty when nobody measured it.</summary>
        public static string Far(float? metres) => metres is { } far ? far.ToString("0.0", CultureInfo.InvariantCulture) + " m" : string.Empty;

        /// <summary>The parts that there are, with a dot between them.</summary>
        public static string Joined(params string[] parts) => string.Join(" · ", Array.FindAll(parts, part => !string.IsNullOrEmpty(part)));
    }
}
