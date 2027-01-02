using NUnit.Framework;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>What counts on between two frames, and what a frame that is sent again does not turn back.</summary>
    public sealed class TacSimFightClockTests
    {
        private static TacSimFightFrame Of(long t, long match = 7, long left = 600_000) => TacSimFightFrameTests.With($@"{{ ""match"": {match}, ""t_ms"": {t}, ""time_left_ms"": {left} }}");

        [Test]
        public void AHeldFrameThatComesAgainDoesNotLoadAGunAnew()
        {
            var clock = new TacSimFightClock();
            clock.Hear(Of(10_000), 100.0);
            Assert.AreEqual(5_100, clock.Left(5_100, 100.0));
            Assert.AreEqual(1_100, clock.Left(5_100, 104.0));
            clock.Hear(Of(10_000), 104.0);
            Assert.AreEqual(1_100, clock.Left(5_100, 104.0), "SCAN sends the same frame with its old figures");
            Assert.AreEqual(4_400, clock.Age(400, 104.0));
            Assert.AreEqual(14_000, clock.Arena(104.0));
            Assert.AreEqual(0, clock.Left(5_100, 106.0), "and never less than nothing");
        }

        [Test]
        public void WhatTheServerWorksOutAnewCountsFromTheNewestFrame()
        {
            var clock = new TacSimFightClock();
            clock.Hear(Of(10_000), 100.0);
            Assert.AreEqual(598_000, clock.LeftSinceFrame(600_000, 102.0));
            clock.Hear(Of(10_000, left: 596_000), 104.0);
            Assert.AreEqual(595_000, clock.LeftSinceFrame(596_000, 105.0));
        }

        [Test]
        public void ANewStateOfTheArenaAndAnotherMatchBeginAnew()
        {
            var clock = new TacSimFightClock();
            clock.Hear(Of(10_000), 100.0);
            clock.Hear(Of(14_000), 104.0);
            Assert.AreEqual(5_000, clock.Left(5_000, 104.0));
            clock.Hear(Of(14_000, match: 8), 106.0);
            Assert.AreEqual(5_000, clock.Left(5_000, 106.0), "another match can have the same moment");
        }

        [Test]
        public void WithoutAConnectionEveryFigureStands()
        {
            var clock = new TacSimFightClock();
            clock.Hear(Of(10_000), 100.0);
            clock.Stand(102.0);
            clock.Stand(103.0);
            Assert.AreEqual(3_100, clock.Left(5_100, 109.0));
            Assert.AreEqual(598_000, clock.LeftSinceFrame(600_000, 109.0));
            clock.Hear(Of(11_000), 110.0);
            Assert.AreEqual(5_100, clock.Left(5_100, 112.0), "a last frame that still came in stands as it came");
            clock.Run();
            Assert.AreEqual(3_100, clock.Left(5_100, 112.0));
        }
    }
}
