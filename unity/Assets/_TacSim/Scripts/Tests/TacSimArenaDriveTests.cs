using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using NUnit.Framework;
using TacSim.Arena;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>The drawn tank of the arena between the server's frames, which come late, early and twice.</summary>
    [TestFixture]
    public sealed class TacSimArenaDriveTests
    {
        private const float StepS = 0.016f;
        private const float SpeedKph = 50f;
        private GameObject _root;
        private OocArenaController _arena;
        private float _clockS;
        private float _largestStepOfAFrame;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("ArenaDriveTests");
            _arena = _root.AddComponent<OocArenaController>();
            _clockS = 100f;
            _largestStepOfAFrame = 0f;
            Time.unscaledTime = _clockS;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            Time.unscaledTime = 0f;
        }

        /// <summary>The server's frame at an instant of a tank that drives north at a steady speed.</summary>
        private static JsonNode Frame(int tMs, float speedKph = SpeedKph, float? northM = null, int match = 7, int? timeLeftMs = null, string tempo = "alert")
        {
            float north = northM ?? 300f + speedKph / 3.6f * tMs / 1000f;
            return JsonNode.Parse(string.Format(CultureInfo.InvariantCulture,
                "{{\"seated\":true,\"match\":{3},\"unit\":42,\"callsign\":\"RA\",\"party\":\"R\",\"unit_type\":\"tacsim.unit.line_tank\"," +
                "\"power\":\"online\",\"tempo\":\"{5}\",\"turn_rate_mdeg_s\":30000,\"max_speed_kph\":54,\"reverse_kph\":20," +
                "\"heading_mdeg\":0,\"speed_kph\":{0},\"x_cm\":60000,\"y_cm\":{1},\"t_ms\":{2},{4}\"contacts\":[],\"weapons\":[],\"sections\":[]}}",
                Mathf.RoundToInt(speedKph), Mathf.RoundToInt(north * 100f), tMs, match,
                timeLeftMs.HasValue ? $"\"time_left_ms\":{timeLeftMs}," : string.Empty, tempo));
        }

        private float DrawnNorth => _arena.PlayerRig.Root.transform.position.z;

        /// <summary>Runs the client's own update over the frames, and gives the largest step back that was drawn.</summary>
        private float LargestStepBack(IEnumerable<(int atMs, JsonNode frame)> arrivals, int untilMs)
        {
            var update = typeof(OocArenaController).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
            var queue = new Queue<(int atMs, JsonNode frame)>(arrivals);
            _arena.ApplyLiveCockpitFrame(queue.Dequeue().frame);
            float worst = 0f, shown = DrawnNorth;
            for (float ms = 0f; ms < untilMs; ms += StepS * 1000f)
            {
                Time.unscaledTime = _clockS + ms / 1000f;
                while (queue.Count > 0 && queue.Peek().atMs <= ms)
                    _arena.ApplyLiveCockpitFrame(queue.Dequeue().frame);
                _largestStepOfAFrame = Mathf.Max(_largestStepOfAFrame, Mathf.Abs(DrawnNorth - shown));
                update.Invoke(_arena, null);
                worst = Mathf.Max(worst, shown - DrawnNorth);
                shown = DrawnNorth;
            }
            return worst;
        }

        [Test]
        public void ALateFrameDoesNotDrawTheTankBackward()
        {
            float back = LargestStepBack(new[]
            {
                (0, Frame(0)), (1000, Frame(1000)), (2350, Frame(2000)), (3000, Frame(3000)), (4400, Frame(4000)), (4900, Frame(5000)),
            }, 6000);
            Assert.LessOrEqual(back, 0.001f, "the drawn tank went back while it drove forward");
            Assert.AreEqual(300f + SpeedKph / 3.6f * 6f, DrawnNorth, 3f, "it must still follow the server");
            Assert.LessOrEqual(_largestStepOfAFrame, 0.001f, "a frame by itself must not move the drawn tank");
        }

        [Test]
        public void AFastTankIsNotDrawnBackwardByAFrameThatIsSecondsLate()
        {
            const float fast = 108f;
            float back = LargestStepBack(new[]
            {
                (0, Frame(0, fast, tempo: "quiet")), (1000, Frame(1000, fast, tempo: "quiet")),
                // Two seconds late, and the next frame is still late when it follows at once.
                (4000, Frame(2000, fast, tempo: "quiet")), (4100, Frame(3000, fast, tempo: "quiet")),
                (5000, Frame(5000, fast, tempo: "quiet")),
                // Late again, and now the pulse is short and the tank is slower.
                (7500, Frame(6000, 54f, 480f, tempo: "engaged")), (8000, Frame(8000, 54f, 510f, tempo: "engaged")),
            }, 9000);
            Assert.LessOrEqual(back, 0.001f, "the drawn tank went back while it drove forward");
            Assert.AreEqual(525f, DrawnNorth, 3f, "it must still follow the server");
        }

        [Test]
        public void AFrameThatIsSentAgainDoesNotDrawTheTankBackward()
        {
            // A read verb sends the held frame again, with the same t_ms.
            float back = LargestStepBack(new[]
            {
                (0, Frame(0)), (1000, Frame(1000)), (1700, Frame(1000)), (2000, Frame(2000)),
            }, 2900);
            Assert.LessOrEqual(back, 0.001f, "the drawn tank went back while it drove forward");
            Assert.AreEqual(300f + SpeedKph / 3.6f * 2.9f, DrawnNorth, 2f, "it must drive on at its speed");
        }

        [Test]
        public void ATankThatTheServerPutsFarBackGoesThere()
        {
            LargestStepBack(new[] { (0, Frame(0)), (1000, Frame(1000, SpeedKph, 200f)) }, 2000);
            Assert.AreEqual(200f + SpeedKph / 3.6f, DrawnNorth, 3f, "a new place is no late frame");
        }

        [TestCase(5400)]
        [TestCase(10400)]
        public void ATankThatIsHeldBehindAnotherIsNotDrawnPastItByFramesOnTime(int untilMs)
        {
            // The server holds the tank at 310 m and leaves it its speed.
            LargestStepBack(new[]
            {
                (0, Frame(0, tempo: "quiet")), (5000, Frame(5000, SpeedKph, 310f, tempo: "quiet")),
                (10000, Frame(10000, SpeedKph, 310f, tempo: "quiet")),
            }, untilMs);
            Assert.AreEqual(310f + SpeedKph / 3.6f * 0.4f, DrawnNorth, 3f, "a frame on time puts the tank at its place");
        }

        [Test]
        public void AFrameOfTheNextMatchPlacesTheTankWhateverItsClock()
        {
            _arena.ApplyLiveCockpitFrame(Frame(1000));
            _arena.ApplyLiveCockpitFrame(Frame(1000, SpeedKph, 500f, match: 8));
            Assert.AreEqual(500f, _arena.State.Zm, 0.01f);
        }

        [Test]
        public void TheClockShowsTheTimeLeftAndCountsOnWithoutAFrame()
        {
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            hud.Overlays.BindControllers(null, _arena, null);
            var update = typeof(OocArenaController).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
            string ClockAfter(float seconds)
            {
                Time.unscaledTime = _clockS + seconds;
                update.Invoke(_arena, null);
                return hud.Overlays.ArenaScoreboardSnapshot;
            }

            _arena.ApplyLiveCockpitFrame(Frame(764_000, 0f, 300f, timeLeftMs: 136_000));
            StringAssert.Contains("MATCH #7 · LEFT 2:16", ClockAfter(0f));
            StringAssert.DoesNotContain("12:44", hud.Overlays.ArenaScoreboardSnapshot);
            StringAssert.Contains("<color=#FFBB44><b>TIME LEFT 2:00", ClockAfter(16f));
            StringAssert.Contains("<color=#FF5544><b>TIME LEFT 0:30", ClockAfter(106f));
            StringAssert.Contains("TIME LEFT 0:00", ClockAfter(200f));

            // A field has no time limit, and keeps the time gone.
            _arena.ApplyLiveCockpitFrame(Frame(765_000, 0f, 300f));
            StringAssert.Contains("MATCH #7 · 12:45", ClockAfter(200f));
        }
    }
}
