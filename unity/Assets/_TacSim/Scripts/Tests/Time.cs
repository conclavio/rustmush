using System;
using System.Reflection;
using NUnit.Framework;
using NUnit.Framework.Interfaces;

[assembly: TacSim.Tests.StartsTheClock]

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

        /// <summary>Back to where the clock stands before the first test. In the editor it runs on.</summary>
        internal static void Start()
        {
            foreach (string clock in new[] { nameof(unscaledTime), nameof(time) })
                typeof(UnityEngine.Time).GetProperty(clock).SetMethod?.Invoke(null, new object[] { 0f });
        }
    }

    /// <summary>
    /// Starts the clock anew before each test. It is a float, so after some hours of other tests a tenth of a second is no tenth any more,
    /// and a test that waits for less than a pause would fail by its place in the run.
    /// </summary>
    [AttributeUsage(AttributeTargets.Assembly)]
    internal sealed class StartsTheClockAttribute : Attribute, ITestAction
    {
        public ActionTargets Targets => ActionTargets.Test;
        public void BeforeTest(ITest test) => Time.Start();
        public void AfterTest(ITest test) { }
    }

    [TestFixture]
    internal sealed class TheClockOfTheTests
    {
        [TestCase(1)]
        [TestCase(2)]
        public void BeginsAnewForEachTest(int test)
        {
            var at = (Time.unscaledTime, Time.time);
            // First this, which leaves the test out where the clock cannot be set.
            Time.unscaledTime = Time.time = 40_000f * test;
            Assert.AreEqual((0f, 0f), at);
        }
    }
}
