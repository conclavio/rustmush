using TacSim.Net;

namespace TacSim.UI
{
    internal enum TacSimStepState
    {
        Open,
        /// <summary>The first open step of a quest in hand.</summary>
        Next,
        /// <summary>It is met, and not recorded yet.</summary>
        Ready,
        /// <summary>The client asks the server to record it.</summary>
        Checking,
        Recorded,
        /// <summary>The next step, and something is in the way of it.</summary>
        Blocked
    }

    /// <summary>Where a step is done, by the kind of its objective alone.</summary>
    internal readonly struct TacSimStepPlace
    {
        internal enum Kind
        {
            /// <summary>In no room, such as a scan at a landing site.</summary>
            None,
            Anywhere,
            Room
        }

        internal readonly Kind Is;
        /// <summary>The entry of the room, for the way there, and its name. Empty where it is no room.</summary>
        internal readonly string Entry, Name;

        private TacSimStepPlace(Kind kind, string entry, string name)
        {
            Is = kind;
            Entry = entry ?? string.Empty;
            Name = name ?? string.Empty;
        }

        internal static TacSimStepPlace Of(MushQuestCheckpoint step)
        {
            switch (step?.Objective?.Kind)
            {
                case TacSimQuestJournal.LicenseStep: return new TacSimStepPlace(Kind.Anywhere, null, null);
                // The server names the room where it is recorded. Until it is met the player has nothing to do there.
                case "survey":
                case "surface_mine":
                    if (!step.LiveReady) return new TacSimStepPlace(Kind.None, null, null);
                    break;
            }
            return string.IsNullOrEmpty(step?.RoomEntry) ? new TacSimStepPlace(Kind.None, null, null)
                : new TacSimStepPlace(Kind.Room, step.RoomEntry, step.RoomName);
        }
    }

    /// <summary>How far a room is from the player.</summary>
    internal readonly struct TacSimWay
    {
        internal readonly bool IsHere;
        /// <summary>How many rooms away it is, or null when no way on foot leads there from here.</summary>
        internal readonly int? Rooms;
        /// <summary>The name of the port when the player is not at it, else empty.</summary>
        internal readonly string OtherPort;
        /// <summary>The player is at a port, and that is another one. Under way and outside the world there is none to compare with.</summary>
        internal readonly bool IsAnotherPort;

        private TacSimWay(bool isHere, int? rooms, string otherPort, bool isAnotherPort = false)
        {
            IsHere = isHere;
            Rooms = rooms;
            OtherPort = otherPort ?? string.Empty;
            IsAnotherPort = isAnotherPort;
        }

        internal static readonly TacSimWay Here = new TacSimWay(true, 0, null);
        /// <summary>Nobody knows the way.</summary>
        internal static readonly TacSimWay Unknown = new TacSimWay(false, null, null);
        internal static TacSimWay Away(int rooms) => new TacSimWay(false, rooms, null);
        /// <param name="fromPort">The player is at a port now.</param>
        internal static TacSimWay At(string port, bool fromPort = true) => new TacSimWay(false, null, port, fromPort);
    }

    /// <summary>What every window says of a step of a quest. The words are those of the server, whole.</summary>
    internal sealed class TacSimQuestStep
    {
        /// <summary>From 1.</summary>
        public int Number;
        public string Id, Title, Instructions;
        /// <summary>`12 of 20 t sold`, or empty when the server does not count.</summary>
        public string Count;
        public TacSimStepState State;
        public TacSimStepPlace Place;
        public MushQuestCheckpoint Of;
    }

    /// <summary>What the ship lacks for a quest, or that it has all of it, in plain words.</summary>
    internal readonly struct TacSimQuestReadiness
    {
        internal readonly string Words;
        internal readonly bool IsReady;
        /// <summary>
        /// Something is missing. What is aboard and does not count yet is neither ready nor short.
        /// </summary>
        internal readonly bool IsShort;
        /// <summary>The rig that dug for the quest has to come back into its bay before anything else.</summary>
        internal readonly bool IsRigFirst;

        internal TacSimQuestReadiness(string words, bool isReady, bool isRigFirst = false, bool isUncounted = false)
        {
            Words = words ?? string.Empty;
            IsReady = isReady;
            IsShort = !isReady && !isUncounted;
            IsRigFirst = isRigFirst;
        }
    }
}
