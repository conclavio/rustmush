using UnityEngine;

namespace TacSim.Character
{
    /// <summary>
    /// How a person walks and runs, as a function of where they are in a stride and how fast they go. It knows no bones:
    /// <see cref="CharacterVisualSpawner"/> puts it on a figure. A stride is two steps. At phase 0 the left foot lands, at 0.5
    /// the right one. A foot that is down goes back under the body at the speed of the body, so it stays where it is on the
    /// floor; between, the thigh and the knee follow curves. Angles are in degrees in the plane of motion, forward and up
    /// positive; lengths in meters.
    /// </summary>
    public static class Gait
    {
        /// <summary>The lengths of a figure. The heel and the ball are how far each is behind and before the ankle.</summary>
        public readonly struct Body
        {
            public readonly float Leg, Ankle, Heel, Ball, BallHeight, Toe;

            public Body(float leg, float ankle, float heel, float ball, float ballHeight, float toe)
            {
                Leg = leg;
                Ankle = ankle;
                Heel = heel;
                Ball = ball;
                BallHeight = ballHeight;
                Toe = toe;
            }

            public static readonly Body Adult = new Body(0.88f, 0.09f, 0.05f, 0.13f, 0.025f, 0.07f);
        }

        public struct LegPose
        {
            public bool Down;
            /// <summary>The ankle: forward of the hips, and over the floor under them.</summary>
            public float Forward, Up;
            public float Foot, ToeBend;
            public float Thigh, Knee;
        }

        public struct Pose
        {
            public LegPose Left, Right;
            /// <summary>The height of the hip joints over the floor, and how far they are to the right.</summary>
            public float Hips, Sway;
            public float PelvisYaw, PelvisRoll, ChestYaw, Lean;
            public float LeftArm, RightArm, LeftElbow, RightElbow;
            public float ArmsOut, HandsIn;
        }

        private const float FullTurn = Mathf.PI * 2f;
        /// <summary>A knee never locks.</summary>
        private const float Reach = 0.998f;

        /// <summary>The numbers of one way to go. Walk, jog and sprint are three of them, and all between is a mix.</summary>
        private struct Style
        {
            internal float Ahead;                 // Where the foot lands before the hips.
            internal float FootLands, FootLeaves; // The pitch of the foot at both ends of a step.
            internal float FlatAt, HeelUpAt;      // Parts of the time that it is down.
            internal float Hips, Bob;             // In legs. The bob is up in the middle of a step in a walk, down in a run.
            internal Vector4 At, Thigh, Knee;     // The swing: four moments of it, and the joints there.
            internal float Yaw, Roll, Sway, ChestYaw, Lean;
            internal float Arm, ArmSwing, Elbow, ElbowSwing, ArmsOut, HandsIn;

            internal static Style Mix(in Style a, in Style b, float t) => new Style
            {
                Ahead = Mathf.Lerp(a.Ahead, b.Ahead, t),
                FootLands = Mathf.Lerp(a.FootLands, b.FootLands, t),
                FootLeaves = Mathf.Lerp(a.FootLeaves, b.FootLeaves, t),
                FlatAt = Mathf.Lerp(a.FlatAt, b.FlatAt, t),
                HeelUpAt = Mathf.Lerp(a.HeelUpAt, b.HeelUpAt, t),
                Hips = Mathf.Lerp(a.Hips, b.Hips, t),
                Bob = Mathf.Lerp(a.Bob, b.Bob, t),
                At = Mix(a.At, b.At, t),
                Thigh = Mix(a.Thigh, b.Thigh, t),
                Knee = Mix(a.Knee, b.Knee, t),
                Yaw = Mathf.Lerp(a.Yaw, b.Yaw, t),
                Roll = Mathf.Lerp(a.Roll, b.Roll, t),
                Sway = Mathf.Lerp(a.Sway, b.Sway, t),
                ChestYaw = Mathf.Lerp(a.ChestYaw, b.ChestYaw, t),
                Lean = Mathf.Lerp(a.Lean, b.Lean, t),
                Arm = Mathf.Lerp(a.Arm, b.Arm, t),
                ArmSwing = Mathf.Lerp(a.ArmSwing, b.ArmSwing, t),
                Elbow = Mathf.Lerp(a.Elbow, b.Elbow, t),
                ElbowSwing = Mathf.Lerp(a.ElbowSwing, b.ElbowSwing, t),
                ArmsOut = Mathf.Lerp(a.ArmsOut, b.ArmsOut, t),
                HandsIn = Mathf.Lerp(a.HandsIn, b.HandsIn, t),
            };

            private static Vector4 Mix(Vector4 a, Vector4 b, float t) =>
                new Vector4(Mathf.Lerp(a.x, b.x, t), Mathf.Lerp(a.y, b.y, t), Mathf.Lerp(a.z, b.z, t), Mathf.Lerp(a.w, b.w, t));
        }

        private static readonly Style Walk = new Style
        {
            Ahead = 0.31f, FootLands = 18f, FootLeaves = -58f, FlatAt = 0.16f, HeelUpAt = 0.46f,
            Hips = 0.957f, Bob = 0.016f,
            At = new Vector4(0.16f, 0.38f, 0.62f, 0.84f), Thigh = new Vector4(5f, 18f, 27f, 28f), Knee = new Vector4(58f, 60f, 38f, 12f),
            Yaw = 5f, Roll = 3.5f, Sway = 0.018f, ChestYaw = 4f, Lean = 2f,
            Arm = -3f, ArmSwing = 17f, Elbow = 22f, ElbowSwing = 7f, ArmsOut = 7f, HandsIn = 6f,
        };

        private static readonly Style Jog = new Style
        {
            Ahead = 0.255f, FootLands = 6f, FootLeaves = -62f, FlatAt = 0.18f, HeelUpAt = 0.36f,
            Hips = 0.940f, Bob = -0.026f,
            At = new Vector4(0.20f, 0.42f, 0.64f, 0.84f), Thigh = new Vector4(-8f, 16f, 36f, 36f), Knee = new Vector4(62f, 94f, 78f, 36f),
            Yaw = 7f, Roll = 4f, Sway = 0.010f, ChestYaw = 7f, Lean = 6f,
            Arm = -12f, ArmSwing = 27f, Elbow = 92f, ElbowSwing = 6f, ArmsOut = 11f, HandsIn = 20f,
        };

        private static readonly Style Sprint = new Style
        {
            Ahead = 0.26f, FootLands = 2f, FootLeaves = -66f, FlatAt = 0.18f, HeelUpAt = 0.30f,
            Hips = 0.940f, Bob = -0.024f,
            At = new Vector4(0.20f, 0.42f, 0.64f, 0.84f), Thigh = new Vector4(-4f, 28f, 52f, 47f), Knee = new Vector4(74f, 114f, 96f, 48f),
            Yaw = 9f, Roll = 5f, Sway = 0.006f, ChestYaw = 10f, Lean = 11f,
            Arm = -10f, ArmSwing = 42f, Elbow = 92f, ElbowSwing = 10f, ArmsOut = 12f, HandsIn = 22f,
        };

        /// <summary>
        /// How fast one of the people around the player goes to a place that is this far, in meters a second: a walk. Who is
        /// far behind, such as a player who has run ahead, hurries until the rest is a walk.
        /// </summary>
        public static float PaceOver(float meters) => Mathf.Lerp(1.5f, 4.6f, Mathf.InverseLerp(12f, 18f, meters));

        /// <summary>
        /// 0 in a walk, 1 in a run. The legs of a person are too short to walk much faster than two meters a second: from there
        /// they run, whatever key is down.
        /// </summary>
        public static float RunBlend(float speed) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2.0f, 3.3f, speed));

        /// <summary>A longer leg goes the same way at a higher speed (the number of Froude). It is the speed for the legs of an adult.</summary>
        private static float Alike(float speed, in Body body) => speed * Mathf.Sqrt(Body.Adult.Leg / body.Leg);

        /// <summary>Strides a second. The length of a stride is the speed over this.</summary>
        public static float StrideRate(float speed, float slope, in Body body)
        {
            float v = Alike(speed, body);
            float over = Mathf.Max(0f, v - 3.4f);
            float rate = Mathf.Lerp(0.52f + 0.35f * v, 1.40f + 0.07f * over + 0.009f * over * over, RunBlend(v));
            // Steps are short and quick on stairs.
            return rate * Mathf.Sqrt(Body.Adult.Leg / body.Leg) * (1f + 0.35f * Mathf.Abs(slope));
        }

        /// <summary>The part of a stride in which one foot is down. Under a half, there are times when both are in the air.</summary>
        public static float DownPart(float speed, float slope, in Body body)
        {
            float v = Alike(speed, body);
            // A leg reaches some 85 cm from where the foot lands to where it leaves, however fast they go, and more or less by the foot.
            float reach = StrideRate(v, 0f, Body.Adult) / Mathf.Max(1f, v);
            float foot = Mathf.Min(0.03f, Behind(body) - Behind(Body.Adult));
            float walk = Mathf.Min(Mathf.Lerp(0.64f, 0.53f, (v - 0.5f) / 1.5f), (0.88f + foot) * reach);
            float run = (Mathf.Lerp(0.81f, 0.87f, (v - 3.4f) / 4.4f) + foot) * reach;
            float steep = Mathf.Abs(slope);
            return Mathf.Lerp(walk, run, RunBlend(v)) * (1f + 0.35f * steep) / (1f + 0.75f * steep);
        }

        /// <summary>How far behind the hips a foot that is up on its ball can still hold the floor, for the legs of an adult.</summary>
        private static float Behind(in Body body)
        {
            Turn(-body.Ball, body.Ankle - body.BallHeight, Sprint.FootLeaves, out float forward, out float up);
            float down = body.Ankle + body.Leg * Sprint.Hips - body.BallHeight - up;
            float leg = body.Leg * 0.985f;
            return (body.Ball + forward + Mathf.Sqrt(Mathf.Max(0f, leg * leg - down * down))) * Body.Adult.Leg / body.Leg;
        }

        private static void Turn(float x, float y, float degrees, out float forward, out float up)
        {
            float cos = Mathf.Cos(degrees * Mathf.Deg2Rad), sin = Mathf.Sin(degrees * Mathf.Deg2Rad);
            forward = x * cos - y * sin;
            up = x * sin + y * cos;
        }

        /// <param name="phase">Strides since the left foot landed.</param>
        /// <param name="slope">How much the floor rises for each meter ahead.</param>
        public static Pose At(float phase, float speed, float slope, in Body body)
        {
            float v = Alike(speed, body);
            float run = RunBlend(v);
            var style = Style.Mix(Walk, Style.Mix(Jog, Sprint, Mathf.InverseLerp(3.4f, 7.8f, v)), run);
            // Somebody who starts or stops takes short steps, and swings the arms little.
            float full = Mathf.Clamp01(v / 1.4f);
            style.Ahead *= full;
            // The foot that is uphill has the room, so the step moves that way.
            style.Ahead += slope * 0.3f * full;
            style.Hips -= Mathf.Abs(slope) * 0.045f;
            style.FootLands *= full;
            style.FootLeaves *= Mathf.Lerp(0.4f, 1f, full);
            style.Knee *= Mathf.Lerp(0.6f, 1f, full);
            style.Thigh *= Mathf.Lerp(0.4f, 1f, full);
            style.ArmSwing *= full;

            var step = new Step(style, body, slope, DownPart(speed, slope, body), speed / StrideRate(speed, slope, body));
            phase = Mathf.Repeat(phase, 1f);
            float cos = Mathf.Cos(phase * FullTurn), sin = Mathf.Sin(phase * FullTurn);
            // The arms come a little after the legs.
            float arms = Mathf.Cos((phase - 0.03f) * FullTurn);
            return new Pose
            {
                Left = step.At(phase),
                Right = step.At(Mathf.Repeat(phase + 0.5f, 1f)),
                Hips = step.Hips(phase),
                Sway = -sin * style.Sway,
                PelvisYaw = cos * style.Yaw * full,
                PelvisRoll = -sin * style.Roll * full,
                ChestYaw = -cos * style.ChestYaw * full,
                Lean = style.Lean * full,
                LeftArm = style.Arm - arms * style.ArmSwing,
                RightArm = style.Arm + arms * style.ArmSwing,
                LeftElbow = style.Elbow - arms * style.ElbowSwing,
                RightElbow = style.Elbow + arms * style.ElbowSwing,
                ArmsOut = style.ArmsOut,
                HandsIn = style.HandsIn,
            };
        }

        /// <summary>The way of one leg through a stride.</summary>
        private readonly struct Step
        {
            private readonly Style _style;
            private readonly Body _body;
            private readonly float _slope, _down, _stride;

            internal Step(in Style style, in Body body, float slope, float down, float stride)
            {
                _style = style;
                _body = body;
                _slope = slope;
                _down = down;
                _stride = stride;
            }

            internal float Hips(float phase) =>
                _body.Ankle + _body.Leg * (_style.Hips + _style.Bob * Mathf.Cos((phase - _down * 0.5f) * 2f * FullTurn));

            internal LegPose At(float phase) => phase < _down ? Stands(phase) : Swings((phase - _down) / (1f - _down), phase);

            /// <summary>The foot rolls over the heel, lies flat, and rolls over the ball. What it rolls over stays where it is.</summary>
            private LegPose Stands(float phase)
            {
                float part = phase / _down;
                float lands = _style.FootLands * (1f - Mathf.SmoothStep(0f, 1f, part / _style.FlatAt));
                float leaves = Mathf.Clamp01((part - _style.HeelUpAt) / (1f - _style.HeelUpAt));
                float foot = part < _style.HeelUpAt ? lands : _style.FootLeaves * leaves * leaves * (2f - leaves);

                float flat = _style.Ahead * _body.Leg / Body.Adult.Leg - _stride * phase;
                float pivot = foot >= 0f ? -_body.Heel : _body.Ball;
                float height = foot >= 0f ? 0f : _body.BallHeight;
                Turn(-pivot, _body.Ankle - height, foot, out float forward, out float up);
                var leg = new LegPose
                {
                    Down = true,
                    Forward = flat + pivot + forward,
                    Up = height + up + _slope * flat,
                    Foot = foot,
                    ToeBend = Mathf.Max(0f, -foot),
                };
                Bend(ref leg, Hips(phase));
                return leg;
            }

            private LegPose Swings(float part, float phase)
            {
                const float Moment = 0.004f;
                float span = 1f - _down;
                LegPose off = Stands(_down * 0.9999f), before = Stands(_down * 0.9999f - Moment);
                LegPose on = Stands(0f), after = Stands(Moment);
                // The leg gives way as it leaves the floor, and before it takes the weight: a part of the pace goes over.
                float Rate(float from, float to, float kept) => (to - from) / Moment * span * kept;
                float climb = Mathf.Max(0f, _slope);

                var leg = new LegPose
                {
                    Thigh = Curve(part, off.Thigh, Rate(before.Thigh, off.Thigh, 0.2f), _style.Thigh + Vector4.one * (climb * 24f), on.Thigh, Rate(on.Thigh, after.Thigh, 0.4f)),
                    Knee = Curve(part, off.Knee, Rate(before.Knee, off.Knee, 0.2f), _style.Knee + Vector4.one * (climb * 40f), on.Knee, Rate(on.Knee, after.Knee, 0.4f)),
                };
                // The foot hangs from the shin, and comes up to meet the floor.
                float Hangs(in LegPose at) => at.Foot - at.Thigh + at.Knee;
                float hangs = Curve(part, Hangs(off), 0f, new Vector4(-14f, -10f, -4f, 0f), Hangs(on), 0f);
                leg.Foot = leg.Thigh - leg.Knee + hangs;
                leg.ToeBend = off.ToeBend * (1f - Mathf.SmoothStep(0f, 1f, part / 0.35f));

                float half = _body.Leg * 0.5f, hips = Hips(phase);
                float thigh = leg.Thigh * Mathf.Deg2Rad, shin = (leg.Thigh - leg.Knee) * Mathf.Deg2Rad;
                leg.Forward = half * (Mathf.Sin(thigh) + Mathf.Sin(shin));
                leg.Up = hips - half * (Mathf.Cos(thigh) + Mathf.Cos(shin));

                float under = Under(leg);
                if (under > 0f)
                {
                    leg.Up += under;
                    Bend(ref leg, hips);
                }
                return leg;
            }

            /// <summary>How far the lowest point of the shoe is under the floor.</summary>
            private float Under(in LegPose leg)
            {
                float heel = Under(leg.Forward, leg.Up, -_body.Heel, -_body.Ankle, leg.Foot);
                float ball = Under(leg.Forward, leg.Up, _body.Ball, -_body.Ankle, leg.Foot);
                Turn(_body.Ball, _body.BallHeight - _body.Ankle, leg.Foot, out float jointX, out float jointY);
                float toe = Under(leg.Forward + jointX, leg.Up + jointY, _body.Toe, -_body.BallHeight, leg.Foot + leg.ToeBend);
                return Mathf.Max(heel, Mathf.Max(ball, toe));
            }

            private float Under(float forward, float up, float x, float y, float pitch)
            {
                Turn(x, y, pitch, out float atX, out float atY);
                return _slope * (forward + atX) - (up + atY);
            }

            /// <summary>The thigh and the knee that put the ankle there.</summary>
            private void Bend(ref LegPose leg, float hips)
            {
                float down = hips - leg.Up;
                float far = Mathf.Sqrt(leg.Forward * leg.Forward + down * down);
                float half = Mathf.Acos(Mathf.Min(Reach, far / _body.Leg)) * Mathf.Rad2Deg;
                leg.Knee = 2f * half;
                leg.Thigh = Mathf.Atan2(leg.Forward, down) * Mathf.Rad2Deg + half;
            }

            /// <summary>A smooth line from one value and slope through the four moments to another value and slope.</summary>
            private float Curve(float part, float from, float fromRate, Vector4 through, float to, float toRate)
            {
                Vector4 at = _style.At;
                float middle0 = (through.y - from) / at.y, middle1 = (through.z - through.x) / (at.z - at.x);
                float middle2 = (through.w - through.y) / (at.w - at.y), middle3 = (to - through.z) / (1f - at.z);
                if (part < at.x) return Between(part, 0f, at.x, from, through.x, fromRate, middle0);
                if (part < at.y) return Between(part, at.x, at.y, through.x, through.y, middle0, middle1);
                if (part < at.z) return Between(part, at.y, at.z, through.y, through.z, middle1, middle2);
                if (part < at.w) return Between(part, at.z, at.w, through.z, through.w, middle2, middle3);
                return Between(part, at.w, 1f, through.w, to, middle3, toRate);
            }

            private static float Between(float part, float start, float end, float from, float to, float fromRate, float toRate)
            {
                float width = end - start, t = (part - start) / width, t2 = t * t, t3 = t2 * t;
                return (2f * t3 - 3f * t2 + 1f) * from + (t3 - 2f * t2 + t) * width * fromRate
                     + (3f * t2 - 2f * t3) * to + (t3 - t2) * width * toRate;
            }
        }
    }
}
