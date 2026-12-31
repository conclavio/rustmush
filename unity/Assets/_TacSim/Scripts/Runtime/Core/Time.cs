using System;
using Clock = UnityEngine.Time;

namespace TacSim
{
    /// <summary>
    /// The clock of the client. It stands before Unity's class of the same name in every file of the client, so that each
    /// picture (`docs/interface/09-screens.md`) starts at the same time, and what moves in it is at the same place.
    /// </summary>
    internal static class Time
    {
        /// <summary>A picture counts the frames that were drawn since its start, each for this long.</summary>
        internal const float PictureFrame = 1f / 60f;
        private const float PictureStart = 60f;
        private static int? _pictureFrom;
        private static DateTime _pictureAt;

        public static float time => PictureTime ?? Clock.time;
        public static float unscaledTime => PictureTime ?? Clock.unscaledTime;
        public static float realtimeSinceStartup => PictureTime ?? Clock.realtimeSinceStartup;
        public static float deltaTime => _pictureFrom == null ? Clock.deltaTime : PictureFrame;
        public static float unscaledDeltaTime => _pictureFrom == null ? Clock.unscaledDeltaTime : PictureFrame;
        public static int frameCount => Clock.frameCount;

        /// <summary>What the clock on the wall says.</summary>
        internal static DateTime Now => _pictureFrom == null ? DateTime.Now : _pictureAt;

        /// <summary>The same moment, as the server counts.</summary>
        internal static DateTime UtcNow => _pictureFrom == null ? DateTime.UtcNow : _pictureAt.ToUniversalTime();

        internal static void StartPicture(DateTime at)
        {
            _pictureFrom = Clock.frameCount;
            _pictureAt = at;
        }

        internal static void EndPicture() => _pictureFrom = null;

        private static float? PictureTime => _pictureFrom == null ? (float?)null : PictureStart + (Clock.frameCount - _pictureFrom.Value) * PictureFrame;
    }
}
