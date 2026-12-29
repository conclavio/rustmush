using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Character;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>How a person walks and runs. The numbers are those that a textbook of gait gives for the joints.</summary>
    [TestFixture]
    public sealed class TacSimGaitTests
    {
        private const int Looks = 400;
        private static readonly Gait.Body[] Bodies =
        {
            Gait.Body.Adult, new Gait.Body(0.80f, 0.08f, 0.045f, 0.12f, 0.02f, 0.06f), new Gait.Body(0.95f, 0.11f, 0.06f, 0.15f, 0.03f, 0.08f),
            // A shoe with a high heel, and one that is long for the leg.
            new Gait.Body(0.92f, 0.15f, 0.05f, 0.11f, 0.03f, 0.07f), new Gait.Body(0.82f, 0.11f, 0.05f, 0.17f, 0.03f, 0.08f),
        };

        private static IEnumerable<Gait.Pose> Stride(float speed, Gait.Body body, float slope = 0f)
        {
            for (int i = 0; i < Looks; i++) yield return Gait.At(i / (float)Looks, speed, slope, body);
        }

        private static float PeakKnee(float speed)
        {
            float peak = 0f;
            foreach (var pose in Stride(speed, Gait.Body.Adult)) peak = Mathf.Max(peak, pose.Left.Knee);
            return peak;
        }

        [Test]
        public void ARunHasTwoTimesInTheAir_AndAWalkHasNone()
        {
            foreach (float speed in new[] { 0.4f, 1.0f, 1.4f, 2.0f })
                foreach (var pose in Stride(speed, Gait.Body.Adult))
                    Assert.IsTrue(pose.Left.Down || pose.Right.Down, $"a foot is down at {speed} m/s");

            foreach (float speed in new[] { 3.4f, 4.6f, 7.8f })
            {
                int times = 0, looks = 0;
                bool was = false;
                float low = 9f, high = 0f, inTheAir = 9f;
                foreach (var pose in Stride(speed, Gait.Body.Adult))
                {
                    bool air = !pose.Left.Down && !pose.Right.Down;
                    if (air && !was) times++;
                    if (air) looks++;
                    if (air) inTheAir = Mathf.Min(inTheAir, pose.Hips);
                    was = air;
                    low = Mathf.Min(low, pose.Hips);
                    high = Mathf.Max(high, pose.Hips);
                }
                float each = looks / (float)Looks / 2f / Gait.StrideRate(speed, 0f, Gait.Body.Adult);
                Assert.AreEqual(2, times, $"times in the air in a stride at {speed} m/s");
                Assert.That(each, Is.InRange(0.09f, 0.17f), $"seconds of each at {speed} m/s");
                Assert.Greater(inTheAir, low + 0.01f, "the body is lowest over the foot, not in the air");
                Assert.That(high - low, Is.InRange(0.03f, 0.08f));
            }
        }

        [Test]
        public void TheKneeBendsAsItDoesInAWalkAndInARun()
        {
            Assert.That(PeakKnee(1.4f), Is.InRange(50f, 70f));
            Assert.That(PeakKnee(2.0f), Is.InRange(50f, 70f));
            Assert.That(PeakKnee(4.6f), Is.InRange(85f, 110f));
            Assert.That(PeakKnee(7.8f), Is.InRange(100f, 125f));
            foreach (float speed in new[] { 4.6f, 7.8f })
            {
                float forward = 0f, back = 0f;
                foreach (var pose in Stride(speed, Gait.Body.Adult))
                {
                    forward = Mathf.Max(forward, pose.Left.Thigh);
                    back = Mathf.Min(back, pose.Left.Thigh);
                }
                Assert.That(forward, Is.InRange(35f, 58f), $"the knee lifts at {speed} m/s");
                Assert.That(back, Is.InRange(-32f, -12f), $"the leg pushes behind at {speed} m/s");
            }
        }

        [Test]
        public void AFootThatIsDownStaysWhereItIs()
        {
            foreach (var body in Bodies)
                foreach (float speed in new[] { 0.6f, 1.4f, 2.0f, 2.6f, 3.4f, 4.6f, 7.8f })
                {
                    float stride = speed / Gait.StrideRate(speed, 0f, body), least = 9f, most = -9f;
                    int i = 0;
                    foreach (var pose in Stride(speed, body))
                    {
                        float gone = stride * i++ / Looks;
                        if (!pose.Left.Down) continue;
                        // The ankle that the thigh and the knee of a leg this long can really give.
                        float half = body.Leg * 0.5f, thigh = pose.Left.Thigh * Mathf.Deg2Rad, shin = (pose.Left.Thigh - pose.Left.Knee) * Mathf.Deg2Rad;
                        float forward = half * (Mathf.Sin(thigh) + Mathf.Sin(shin)), up = pose.Hips - half * (Mathf.Cos(thigh) + Mathf.Cos(shin));
                        float foot = pose.Left.Foot * Mathf.Deg2Rad;
                        bool onHeel = pose.Left.Foot >= 0f;
                        float x = onHeel ? -body.Heel : body.Ball, y = (onHeel ? 0f : body.BallHeight) - body.Ankle;
                        float at = gone + forward + x * Mathf.Cos(foot) - y * Mathf.Sin(foot) - x;
                        float over = up + x * Mathf.Sin(foot) + y * Mathf.Cos(foot);
                        least = Mathf.Min(least, at);
                        most = Mathf.Max(most, at);
                        Assert.AreEqual(onHeel ? 0f : body.BallHeight, over, 0.012f, $"the foot is on the floor at {speed} m/s, leg {body.Leg}");
                    }
                    Assert.Less(most - least, 0.03f, $"slip at {speed} m/s, leg {body.Leg}");
                }
        }

        [Test]
        public void NoFootGoesUnderTheFloor_AlsoOnStairs()
        {
            foreach (var body in Bodies)
                foreach (float slope in new[] { 0f, 0.3f, 0.6f, -0.3f, -0.6f })
                    foreach (float speed in new[] { 0.6f, 1.4f, 2.6f, 4.6f, 7.8f })
                        foreach (var pose in Stride(speed, body, slope))
                            foreach (float x in new[] { -body.Heel, body.Ball })
                            {
                                float foot = pose.Left.Foot * Mathf.Deg2Rad;
                                float forward = pose.Left.Forward + x * Mathf.Cos(foot) + body.Ankle * Mathf.Sin(foot);
                                float up = pose.Left.Up + x * Mathf.Sin(foot) - body.Ankle * Mathf.Cos(foot);
                                // A flat shoe on a slope stands on one end of it.
                                Assert.Greater(up - slope * forward, -0.005f - Mathf.Abs(slope) * (body.Ball + 0.02f), $"{speed} m/s on {slope}, foot {pose.Left.Foot}");
                            }
        }

        [Test]
        public void TheLegReachesTheFloorOnStairs()
        {
            foreach (float slope in new[] { 0.3f, 0.6f, -0.3f, -0.6f })
                foreach (float speed in new[] { 1.4f, 3.4f, 4.6f, 7.8f })
                {
                    float worst = 0f;
                    foreach (var pose in Stride(speed, Gait.Body.Adult, slope))
                    {
                        float down = pose.Hips - pose.Left.Up;
                        worst = Mathf.Max(worst, Mathf.Sqrt(down * down + pose.Left.Forward * pose.Left.Forward) / Gait.Body.Adult.Leg);
                    }
                    Assert.Less(worst, 1.02f, $"{speed} m/s on {slope}");
                }
        }

        [Test]
        public void TheStrideIsClosed_AndTheRightSideIsTheLeftHalfAStrideLater()
        {
            foreach (float speed in new[] { 1.4f, 2.6f, 4.6f, 7.8f })
            {
                Joints end = Joints.Of(Gait.At(0.99999f, speed, 0f, Gait.Body.Adult)), start = Joints.Of(Gait.At(0f, speed, 0f, Gait.Body.Adult));
                Assert.Less(end.Farthest(start), 0.5f, $"the loop at {speed} m/s");
                for (float phase = 0f; phase < 1f; phase += 0.01f)
                {
                    var now = Gait.At(phase, speed, 0f, Gait.Body.Adult);
                    var later = Gait.At(phase + 0.5f, speed, 0f, Gait.Body.Adult);
                    Assert.AreEqual(now.Left.Thigh, later.Right.Thigh, 0.05f);
                    Assert.AreEqual(now.Left.Knee, later.Right.Knee, 0.05f);
                    Assert.AreEqual(now.Left.Foot, later.Right.Foot, 0.05f);
                    Assert.AreEqual(now.LeftArm, later.RightArm, 0.05f);
                    Assert.AreEqual(now.LeftElbow, later.RightElbow, 0.05f);
                    Assert.AreEqual(now.PelvisYaw, -later.PelvisYaw, 0.05f);
                    Assert.AreEqual(now.Hips, later.Hips, 0.0005f);
                }
            }
        }

        [Test]
        public void TheElbowsAreBentInARunAndLooseInAWalk_AndEachArmGoesWithTheOtherLeg()
        {
            foreach (var pose in Stride(1.4f, Gait.Body.Adult)) Assert.That(pose.LeftElbow, Is.InRange(14f, 31f));
            foreach (float speed in new[] { 4.6f, 7.8f })
                foreach (var pose in Stride(speed, Gait.Body.Adult))
                    Assert.That(pose.LeftElbow, Is.InRange(80f, 105f), $"{speed} m/s");
            foreach (float speed in new[] { 1.4f, 4.6f, 7.8f })
            {
                var lands = Gait.At(0f, speed, 0f, Gait.Body.Adult);
                Assert.Greater(lands.RightArm, lands.LeftArm + 20f, "the right arm is ahead when the left foot lands");
            }
        }

        [Test]
        public void TheStepsAreAsManyAsAPersonTakes()
        {
            Assert.AreEqual(0.95f, Gait.StrideRate(1.4f, 0f, Gait.Body.Adult), 0.08f);
            Assert.That(Gait.StrideRate(4.6f, 0f, Gait.Body.Adult), Is.InRange(1.4f, 1.55f));
            Assert.That(Gait.StrideRate(7.8f, 0f, Gait.Body.Adult), Is.InRange(1.6f, 1.9f));
        }

        private readonly struct Joints
        {
            private readonly float[] _degrees;
            private Joints(float[] degrees) => _degrees = degrees;

            internal static Joints Of(in Gait.Pose pose) => new Joints(new[]
            {
                pose.Left.Thigh, pose.Left.Knee, pose.Left.Foot, pose.Left.ToeBend, pose.Right.Thigh, pose.Right.Knee, pose.Right.Foot, pose.Right.ToeBend,
                pose.LeftArm, pose.RightArm, pose.LeftElbow, pose.RightElbow, pose.PelvisYaw, pose.PelvisRoll, pose.ChestYaw, pose.Lean, pose.Hips * 100f,
            });

            internal float Farthest(in Joints other)
            {
                float most = 0f;
                for (int i = 0; i < _degrees.Length; i++) most = Mathf.Max(most, Mathf.Abs(_degrees[i] - other._degrees[i]));
                return most;
            }
        }

        /// <summary>Passes a figure through standing, a walk, a sprint and a stop, as the keys of the player do it.</summary>
        private static void Drive(CharacterVisualSpawner figure, float sprintsFrom, float sprintsTo, System.Action<float, float> each)
        {
            const float Dt = 1f / 120f;
            float speed = 0f;
            for (float clock = 0f; clock < 6f; clock += Dt)
            {
                bool sprints = clock >= sprintsFrom && clock < sprintsTo;
                float wanted = clock < 0.5f || clock >= 5f ? 0f : sprints ? 7.8f : 4.6f;
                speed = Mathf.MoveTowards(speed, wanted, (wanted > speed ? 22f : 28f) * Dt);
                figure.UpdateLocomotion(speed, sprints && speed > 5.1f, false, Dt);
                each(clock, Dt);
            }
        }

        [Test]
        public void NothingJumpsFromStandingToASprintAndBack(
            [Values(0.5f, 1.7f, 1.8f, 1.9f, 2.0f, 2.1f, 2.2f, 2.3f)] float sprintsFrom, [Values(4.0f, 4.1f, 4.2f, 4.3f, 5f)] float sprintsTo)
        {
            var root = new GameObject("Gait");
            try
            {
                var figure = root.AddComponent<CharacterVisualSpawner>();
                figure.BuildPlayerVisual(null, TacSim.Core.PlayerAvatarPreset.StellarTrooperMale);
                float[] last = null;
                Drive(figure, sprintsFrom, sprintsTo, (clock, dt) =>
                {
                    float[] now =
                    {
                        figure.CurrentLeftKneeFlexDeg, figure.CurrentRightKneeFlexDeg, figure.CurrentLeftElbowFlexDeg, figure.CurrentRightElbowFlexDeg,
                        figure.CurrentPelvisYawDeg, figure.CurrentPelvisRollDeg, figure.CurrentChestCounterTwistDeg,
                        figure.CurrentLeftAnklePitchDeg, figure.CurrentRightAnklePitchDeg,
                    };
                    for (int i = 0; last != null && i < now.Length; i++)
                        Assert.Less(Mathf.Abs(now[i] - last[i]) / dt, 1600f, $"degrees a second of joint {i} at {clock:0.00} s");
                    last = now;
                });
                for (int i = 0; i < last.Length; i++) Assert.AreEqual(0f, last[i], 0.5f, $"joint {i} when they stand again");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheFirstStepFadesOutWhatTheyDidAsTheyStood(
            [Values(CharacterIdleFidgetKind.ConcourseScan, CharacterIdleFidgetKind.WristSlateCheck, CharacterIdleFidgetKind.WeightShift)] CharacterIdleFidgetKind fidget)
        {
            const float Dt = 1f / 120f;
            var root = new GameObject("Gait");
            try
            {
                var figure = root.AddComponent<CharacterVisualSpawner>();
                figure.BuildPlayerVisual(null, TacSim.Core.PlayerAvatarPreset.StellarTrooperMale);
                figure.TriggerIdleFidget(fidget, 2.4f);
                for (int i = 0; i < 100; i++) figure.UpdateLocomotion(0f, false, false, Dt);
                Assert.AreEqual(1f, figure.CurrentIdleFidgetBlend, 0.01f);

                Transform[] joints = { Joint(root, "LeftArm"), Joint(root, "LeftElbow"), Joint(root, "HeadPivot"), Joint(root, "TorsoPivot") };
                var last = System.Array.ConvertAll(joints, joint => joint.localRotation);
                float speed = 0f;
                for (int i = 0; i < 60; i++)
                {
                    speed = Mathf.MoveTowards(speed, 4.6f, 22f * Dt);
                    figure.UpdateLocomotion(speed, false, false, Dt);
                    for (int j = 0; j < joints.Length; j++)
                    {
                        Assert.Less(Quaternion.Angle(last[j], joints[j].localRotation), 8f, $"degrees of {joints[j].name} in frame {i}");
                        last[j] = joints[j].localRotation;
                    }
                }
                Assert.AreEqual(CharacterIdleFidgetKind.None, figure.ActiveIdleFidget);
                Assert.AreEqual(0f, figure.CurrentIdleFidgetLeftArmPitchDeg);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheElbowsOfTheMannequinStayClearOfItsTrunk()
        {
            var root = new GameObject("Gait");
            try
            {
                var figure = root.AddComponent<CharacterVisualSpawner>();
                figure.BuildPlayerVisual(null, TacSim.Core.PlayerAvatarPreset.StellarTrooperMale);
                Transform left = Joint(root, "LeftArm"), right = Joint(root, "RightArm");
                // Where the way down the arm goes to the side. The left shoulder is at minus x.
                float Aside(Transform arm)
                {
                    var turn = arm.localRotation;
                    return -2f * (turn.x * turn.y - turn.w * turn.z);
                }
                Drive(figure, 2f, 4f, (clock, _) =>
                {
                    float least = clock > 1.5f && clock < 4.9f ? 0.1f : 0f;
                    Assert.Less(Aside(left), -least, $"the left elbow at {clock:0.00} s");
                    Assert.Greater(Aside(right), least, $"the right elbow at {clock:0.00} s");
                });
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static Transform Joint(GameObject root, string name)
        {
            foreach (var joint in root.GetComponentsInChildren<Transform>(true))
                if (joint.name == name) return joint;
            throw new AssertionException($"no joint {name}");
        }

        [Test]
        public void AStepSoundsWhenAFootLands()
        {
            var root = new GameObject("Gait");
            try
            {
                var figure = root.AddComponent<CharacterVisualSpawner>();
                figure.BuildPlayerVisual(null, TacSim.Core.PlayerAvatarPreset.StellarTrooperMale);
                bool sounds = false;
                int steps = 0;
                figure.OnFootstepStrike += (_, __) => sounds = true;
                bool left = true, right = true;
                Drive(figure, 2f, 4f, (clock, _) =>
                {
                    var gait = figure.CurrentGait;
                    bool lands = (gait.Left.Down && !left) || (gait.Right.Down && !right);
                    left = gait.Left.Down;
                    right = gait.Right.Down;
                    if (clock > 1f && clock < 4.9f)
                    {
                        Assert.AreEqual(lands, sounds, $"at {clock:0.000} s");
                        if (lands) steps++;
                    }
                    sounds = false;
                });
                Assert.That(steps, Is.InRange(11, 15));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PeopleWalkToTheirPlace_AndHurryOnlyFromFarBehind()
        {
            foreach (float meters in new[] { 0.05f, 2f, 8f, 12f })
            {
                Assert.AreEqual(1.5f, Gait.PaceOver(meters), 1e-4f);
                foreach (var pose in Stride(Gait.PaceOver(meters), Gait.Body.Adult))
                    Assert.IsTrue(pose.Left.Down || pose.Right.Down, "a walk has a foot down");
            }
            Assert.AreEqual(4.6f, Gait.PaceOver(30f), 1e-4f);
            Assert.That(Gait.PaceOver(15f), Is.InRange(1.6f, 4.5f), "nobody jumps from one pace to the other");
        }
    }
}
