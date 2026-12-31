using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>Which bodies share a dot in the sky, and where the names stand: the recorded sky and the live one of the boards, with the letters of the game.</summary>
    [TestFixture]
    internal sealed class TacSimChartNamesTests
    {
        private const float Size = 560f;
        private static readonly FontFile Strong = new FontFile("IBMPlexSans-SemiBold"), Plain = new FontFile("IBMPlexSans-Regular");

        internal static TacSimSolarChartFrame Live() => TacSimSolarChartFrame.FromJson(ScreenPictures.LiveSky());
        private static TacSimSolarChartFrame Sky(string which) => which == "live" ? Live() : TacSimChartDataTests.Recorded();

        private static List<TacSimChartStar> Stars(TacSimSolarChartFrame frame, float zoom = 1f, float turn = 0f, float tilt = 0f, string quest = null, string picked = null) =>
            frame.Bodies.Where(body => body.ParentId == null).Select(body =>
            {
                var uv = frame.ProjectBodyToUv(body, zoom, Vector2.zero, tilt, turn, out _);
                return new TacSimChartStar
                {
                    Id = body.Id, Name = frame.NameOf(body.Id), At = new Vector2(uv.x * Size, (1f - uv.y) * Size), FromSun = body.RadiusAu, Places = frame.PlacesAt(body.Id),
                    IsHere = body.Here, IsQuest = body.Id == quest, IsPicked = body.Id == picked,
                };
            }).ToList();

        private static string Said(IEnumerable<TacSimChartDot> dots) => string.Join(" | ", dots.Where(dot => dot.IsShared).Select(dot => string.Join(", ", dot.Stars.Select(star => star.Name))));

        private static List<TacSimChartMark> Marks(IEnumerable<TacSimChartDot> dots) => dots.Select(dot =>
        {
            var (rank, keeps) = TacSimChartNames.RankOf(dot);
            return new TacSimChartMark
            {
                Key = dot.Lead.Id, At = dot.At, Reach = dot.IsHere ? 9f : 4f, Gap = dot.IsHere ? 11f : 7f, Name = dot.Lead.Name, Second = dot.Ports + dot.Sites > 0 ? TacSimChartWords.Places(dot.Ports, dot.Sites) : null,
                Opens = dot.IsShared, HasDiamond = dot.IsQuest, Rank = rank, Keeps = keeps, FromSun = dot.Lead.FromSun,
            };
        }).Append(new TacSimChartMark { At = new Vector2(Size, Size) / 2f, Reach = 6f }).ToList();

        private static float WidthOf(TacSimChartMark mark) => Mathf.Max(Strong.Width(mark.Name, 12) + (mark.Opens ? 13f : 0f), Plain.Width(mark.Second ?? string.Empty, 11));

        // ---- The dots ---------------------------------------------------------------------------------------

        [TestCase("recorded", 1f, "Ceres, Kirkwood, Pallas")]
        [TestCase("recorded", 3f, "")]
        [TestCase("live", 1f, "Ceres, Kirkwood")]
        public void BodiesCloserThanTwelveAreOneDot_AndZoomingTakesThemApart(string sky, float zoom, string shared) => Assert.AreEqual(shared, Said(TacSimChartNames.Share(Stars(Sky(sky), zoom))));

        [Test]
        public void TheFirstOfADotIsHere_ThenTheQuests_ThenOneWithAPort_ThenOneWithASite_ThenTheNearerToTheSun()
        {
            var port = new List<SolarChartPlace> { new SolarChartPlace() };
            var site = new List<SolarChartPlace> { new SolarChartPlace { IsSite = true } };
            TacSimChartStar At(string name, double au, List<SolarChartPlace> places = null) => new TacSimChartStar { Id = name, Name = name, FromSun = au, Places = places ?? new List<SolarChartPlace>() };
            var stars = new[] { At("far", 3.0), At("near", 1.0), At("site", 4.0, site), At("port", 5.0, port), At("quest", 6.0), At("here", 7.0) };
            stars[4].IsQuest = stars[5].IsHere = true;
            Assert.AreEqual("here, quest, port, site, near, far", Said(TacSimChartNames.Share(stars)));
        }

        [Test]
        public void ThePickChangesNoDot()
        {
            foreach (string sky in new[] { "live", "recorded" })
            {
                var frame = Sky(sky);
                string without = string.Join(" ", TacSimChartNames.Share(Stars(frame)).Select(dot => dot.Lead.Id));
                foreach (var body in frame.Bodies.Where(body => body.ParentId == null))
                    Assert.AreEqual(without, string.Join(" ", TacSimChartNames.Share(Stars(frame, picked: body.Id)).Select(dot => dot.Lead.Id)), body.Id);
            }
        }

        // ---- The names --------------------------------------------------------------------------------------

        [Test]
        public void InTheLiveSkyEveryNameHasItsPlace()
        {
            var dots = TacSimChartNames.Share(Stars(Live(), quest: "ceres", picked: "mars"));
            var names = TacSimChartNames.Place(Marks(dots), Size, WidthOf);
            CollectionAssert.IsSubsetOf(new[] { "mars", "ceres", "earth", "saturn" }, names.Select(name => name.Mark.Key));
            Assert.AreEqual(("mars", "ceres"), (names[0].Mark.Key, names[1].Mark.Key), "the picked one and the one of \"here\" choose first");
            // As the board has them, but for the ones that have no port yet.
            string Side(string body) => names.Find(name => name.Mark.Key == body)?.Side.ToString();
            Assert.AreEqual(("Right", "Left", "Right", "Right"), (Side("ceres"), Side("earth"), Side("saturn"), Side("jupiter")));
        }

        [Test]
        public void InNoTurnDoTwoNamesOverlap_ButWhereBothHaveToStay()
        {
            foreach (string sky in new[] { "live", "recorded" })
                foreach (float tilt in new[] { 0f, 38f, 65f })
                    for (float turn = 0f; turn < 360f; turn += 15f)
                    {
                        var dots = TacSimChartNames.Share(Stars(Sky(sky), turn: turn, tilt: tilt, quest: "mars"));
                        var marks = Marks(dots);
                        var names = TacSimChartNames.Place(marks, Size, WidthOf);
                        string at = $"{sky}, turned by {turn} and tilted by {tilt}";
                        foreach (var mark in marks.Where(mark => mark.Keeps)) Assert.IsTrue(names.Exists(name => name.Mark == mark), $"{mark.Name} has lost its name: {at}");
                        for (int i = 0; i < names.Count; i++)
                        {
                            Rect box = names[i].Box;
                            Assert.IsTrue(box.xMin >= 0f && box.yMin >= 0f && box.xMax <= Size && box.yMax <= Size, $"{names[i].Mark.Name} leaves the picture: {at}");
                            if (names[i].Mark.Keeps) continue;
                            for (int j = 0; j < names.Count; j++) Assert.IsFalse(i != j && box.Overlaps(names[j].Box), $"{names[i].Mark.Name} lies on {names[j].Mark.Name}: {at}");
                            foreach (var other in marks.Where(other => other != names[i].Mark)) Assert.IsFalse(box.Contains(other.At), $"{names[i].Mark.Name} lies on the dot of {other.Name}: {at}");
                        }
                    }
        }

        private static TacSimChartMark Mark(string name, float x, float y, int rank = 3, bool keeps = true) => new TacSimChartMark { Key = name, Name = name, At = new Vector2(x, y), Reach = 4f, Gap = 7f, Rank = rank, Keeps = keeps };
        private static List<TacSimChartName> Place(params TacSimChartMark[] marks) => TacSimChartNames.Place(marks, Size, _ => 40f);

        [Test]
        public void ANameTriesRight_Left_Above_AndBelow()
        {
            TacSimChartSide Of(params TacSimChartMark[] others) => Place(others.Prepend(Mark("one", 280f, 280f, 0)).ToArray())[0].Side;
            TacSimChartMark right = Mark("r", 300f, 280f), left = Mark("l", 260f, 280f), above = Mark("a", 280f, 266f);
            Assert.AreEqual((TacSimChartSide.Right, TacSimChartSide.Left, TacSimChartSide.Above, TacSimChartSide.Below), (Of(), Of(right), Of(right, left), Of(right, left, above)));
            var box = Place(Mark("one", 280f, 280f))[0].Box;
            Assert.AreEqual((285f, 273f, 44f, 14f), (box.x, box.y, box.width, box.height), "7 from the middle, and 2 of the plate at each side");
        }

        [Test]
        public void ANameLeavesTheWayToThePickInSight_WhereItHasAnotherSide()
        {
            var one = Mark("one", 280f, 280f, 0);
            TacSimChartSide Of(Vector2 to, Func<string, TacSimChartSide?> first, params TacSimChartMark[] others) => TacSimChartNames.Place(others.Prepend(one).ToArray(), Size, _ => 40f, first, new[] { (one.At, to) })[0].Side;
            Assert.AreEqual((TacSimChartSide.Left, TacSimChartSide.Right, TacSimChartSide.Right), (Of(new Vector2(500f, 290f), null), Of(new Vector2(60f, 270f), null), Of(new Vector2(280f, 20f), null)));
            Assert.AreEqual(TacSimChartSide.Right, Of(new Vector2(500f, 290f), null, Mark("l", 260f, 280f), Mark("a", 280f, 266f), Mark("b", 280f, 294f)), "it lies on the way before it lies on a dot");
            Assert.AreEqual(TacSimChartSide.Right, Of(new Vector2(500f, 290f), _ => TacSimChartSide.Right), "while the picture is turned it does not jump");
            var box = new Rect(10f, 10f, 20f, 10f);
            bool Meets(float x, float y, float toX, float toY) => TacSimChartNames.Meets(new Vector2(x, y), new Vector2(toX, toY), box);
            Assert.AreEqual((true, true, false, false, false, true), (Meets(0f, 15f, 40f, 15f), Meets(15f, 15f, 16f, 15f), Meets(0f, 15f, 9f, 15f), Meets(0f, 21f, 40f, 21f), Meets(0f, 0f, 8f, 40f), Meets(20f, 0f, 20f, 40f)));
        }

        [Test]
        public void WhereNoSideIsFree_OnlyTheFirstKindsStay_AndTheyLieOnADotBeforeTheyLieOnAName()
        {
            var around = new[] { Mark("r", 300f, 280f, 6), Mark("l", 260f, 280f, 6), Mark("a", 280f, 266f, 6), Mark("b", 280f, 294f, 6) };
            foreach (var mark in around) mark.Name = null;
            Assert.IsEmpty(Place(around.Append(Mark("one", 280f, 280f, 5, keeps: false)).ToArray()));
            Assert.AreEqual(TacSimChartSide.Right, Place(around.Append(Mark("one", 280f, 280f)).ToArray()).Single().Side);
            var first = Mark("first", 290f, 262f, 0);
            CollectionAssert.AreEqual(new[] { TacSimChartSide.Left, TacSimChartSide.Right }, Place(around.Concat(new[] { Mark("one", 280f, 280f), first, Mark("over", 280f, 275f, 1) }).ToArray()).Skip(1).Select(name => name.Side));
        }

        [Test]
        public void ANameInACornerIsPushedIn_AndADotOutsideHasNone()
        {
            var box = Place(Mark("one", 558f, 1f)).Single().Box;
            Assert.IsTrue(box.xMax <= Size && box.yMin >= 0f);
            Assert.IsEmpty(Place(Mark("one", 561f, 10f)));
        }

        [Test]
        public void TheDiamondStandsOnTheSideWithoutTheName()
        {
            var quest = Mark("one", 280f, 280f);
            quest.HasDiamond = true;
            Assert.AreEqual(263f, TacSimChartNames.DiamondOf(quest, TacSimChartSide.Right).center.x);
            Assert.AreEqual(297f, TacSimChartNames.DiamondOf(quest, TacSimChartSide.Left).center.x);
            quest.Reach = 12.75f;
            Assert.Less(TacSimChartNames.DiamondOf(quest, null).xMax, 280f - 12.75f, "outside of a wide ring too");
            // At the edge of the picture the name goes to another side, so that the diamond has room.
            (quest.Reach, quest.At) = (4f, new Vector2(22.3f, 280f));
            Assert.AreEqual(TacSimChartSide.Above, Place(quest).Single().Side);
            Assert.AreEqual(39.3f, TacSimChartNames.DiamondOf(quest, TacSimChartSide.Above).center.x, 0.001f);
        }

        [Test]
        public void WhileThePictureTurnsANameStaysAtItsSide_AsLongAsThatIsFree()
        {
            List<TacSimChartName> Again(params TacSimChartMark[] marks) => TacSimChartNames.Place(marks, Size, _ => 40f, key => key == "one" ? TacSimChartSide.Below : (TacSimChartSide?)null);
            Assert.AreEqual(TacSimChartSide.Below, Again(Mark("one", 280f, 280f))[0].Side);
            Assert.AreEqual(TacSimChartSide.Right, Again(Mark("one", 280f, 280f, 0), Mark("b", 280f, 294f))[0].Side);
        }

        // ---- A press ----------------------------------------------------------------------------------------

        [Test]
        public void APressTakesTheNameUnderTheMouse_ElseTheNearestDotWithinFourteen()
        {
            var marks = new List<TacSimChartMark> { Mark("one", 100f, 100f), Mark("two", 120f, 100f), new TacSimChartMark { At = new Vector2(100f, 112f), Reach = 6f }, Mark(TacSimChartNames.Ship, 300f, 300f) };
            var names = new List<TacSimChartName> { new TacSimChartName { Mark = marks[0], Box = new Rect(115f, 95f, 40f, 14f) }, new TacSimChartName { Mark = marks[3], Box = new Rect(310f, 293f, 40f, 14f) } };
            string At(float x, float y) => TacSimChartNames.At(new Vector2(x, y), names, marks);
            Assert.AreEqual("one", At(121f, 100f), "the name of the one lies over the dot of the other");
            Assert.AreEqual(("one", "two"), (At(105f, 92f), At(118f, 88f)));
            Assert.AreEqual(((string)null, "one"), (At(85f, 100f), At(86f, 100f)));
            Assert.AreEqual("one", At(100f, 111f), "the Sun is no dot to press");
            Assert.AreEqual(((string)null, TacSimChartNames.Ship), (At(300f, 300f), At(312f, 300f)));
        }
    }
}
