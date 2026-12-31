using System.Reflection;
using NUnit.Framework;

namespace TacSim.Tests
{
    /// <summary>
    /// The clock of the tests, which stands before Unity's class of the same name in every file of this assembly. The stand-in
    /// of the CI project lets a test set the clock. Unity does not, so in the editor a test that needs that is left out, and
    /// the assembly compiles.
    /// </summary>
    internal static class Time
    {
        public static float unscaledTime
        {
            get => UnityEngine.Time.unscaledTime;
            set => Set(nameof(unscaledTime), value);
        }

        public static float time
        {
            get => UnityEngine.Time.time;
            set => Set(nameof(time), value);
        }

        public static int frameCount
        {
            get => UnityEngine.Time.frameCount;
            set => Set(nameof(frameCount), value);
        }

        public static float realtimeSinceStartup => UnityEngine.Time.realtimeSinceStartup;

        private static void Set(string clock, object value)
        {
            MethodInfo setter = typeof(UnityEngine.Time).GetProperty(clock).SetMethod;
            if (setter == null) Assert.Ignore("Unity's clock cannot be set. The CI project runs this test.");
            setter.Invoke(null, new[] { value });
        }
    }
}
