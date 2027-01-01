using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.Tests.TacSimChartDataTests;

namespace TacSim.Tests
{
    /// <summary>The picture of the sky in the solar chart: what it draws, its words, and what the mouse and the pills do in it.</summary>
    [TestFixture]
    internal sealed class TacSimChartSkyTests
    {
        private GameObject _root;
        private TacSimChartPick _pick;
        private TacSimChartSky _sky;
        private TacSimSolarChartFrame _frame;
        private TacSimTradeAndShipState _trade;
        private string _quest;
        private int _asked;
        private float _size = 560f;

        [SetUp]
        public void SetUp()
        {
            TacSimOwnTime.ZoneMinutesForTests = 0;
            _root = new GameObject("ChartSky", typeof(RectTransform), typeof(Canvas));
            (_pick, _frame, _trade, _quest, _asked, _size) = (new TacSimChartPick(), Recorded(), null, null, 0, 560f);
            _pick.Frame(_frame);
            _sky = new TacSimChartSky((RectTransform)_root.transform, null, how =>
            {
                how(_pick);
                Draw();
            }, () => _asked++);
            Draw();
        }

        [TearDown]
        public void TearDown()
        {
            TacSimOwnTime.ZoneMinutesForTests = null;
            UnityEngine.Object.DestroyImmediate(_root);
        }

        private void Draw() => _sky.Draw(new TacSimChartState { View = PortSectionView.Loading, Frame = _frame, Pick = _pick, Trade = _trade, QuestBody = _quest }, new Vector2(_size, _size + 143f));

        private void Show(TacSimSolarChartFrame frame)
        {
            _frame = frame;
            _pick.Frame(frame);
            Draw();
        }

        private TacSimChartName NameOf(string body) => _sky.Names.First(name => name.Mark.Key == body);
        private Vector2 PlaceOf(string body) => _sky.Marks.First(mark => mark.Key == body).At;
        private string SecondOf(string body) => NameOf(body).Mark.Second;
        /// <summary>A whole press on this point.</summary>
        private void PressOn(Vector2 at)
        {
            _sky.Press(at);
            _sky.Release(at);
        }
        private void PressOn(string body) => PressOn(NameOf(body).Box.center);
        private void Row(string id) => _root.GetComponentsInChildren<Button>(true).First(button => button.name == $"ChartSkyList_{id}").onClick.Invoke();
        private string Legend => string.Join(" | ", _sky.Legend);
        private string Says => string.Join("\n", _sky.Says);
        private List<TacSimChartLines.Line> Ways(bool whole) =>
            _sky.Lines.Lines.Where(line => line.Points.Length == 2 && line.IsWhole == whole && line.Ink.Equals(whole ? TacSimPalette.Cyan : TacSimPalette.QuietRule)).ToList();
        private List<TacSimChartLines.Line> RingsAt(Vector2 at) => _sky.Lines.Lines.Where(line => line.Points.Length == 49 && Vector2.Distance((line.Points[0] + line.Points[24]) / 2f, at) < 0.01f).ToList();
        private static float RadiusOf(TacSimChartLines.Line ring) => Mathf.Round(Vector2.Distance(ring.Points[0], ring.Points[24]) * 5f) / 10f;

        private void Ship(string voyage, string state = "under_way", string venue = null)
        {
            _trade ??= new TacSimTradeAndShipState();
            string port = state == "docked" ? "ceres_port" : null;
            _trade.ApplyPortTradeFeed(TacSimSpreadsTests.Frame(TacSimSpreadsTests.Ship(port).Replace(@"""under_way""", $@"""{state}""").Replace(@"""voyage"":null", $@"""voyage"":{voyage ?? "null"}"), venue));
            Draw();
        }

        private static string Voyage(string from, string to, int permille, int? secs) =>
            $@"{{""status"":""under_way"",""origin"":""{from}"",""destination"":""{to}"",""progress_permille"":{permille},""eta_real_seconds"":{(secs == null ? "null" : secs.ToString())}}}";

        // ---- What it draws ----------------------------------------------------------------------------------

        [Test]
        public void AtFirstItIsSeenFromAboveWithTheRoutes_AndNothingIsPicked()
        {
            Assert.AreEqual((true, false, false), (_sky.PillOf("routes").IsOn, _sky.PillOf("rings").IsOn, _sky.PillOf("tilt").IsOn));
            Assert.AreEqual((false, 1f), (_sky.IsTilted, _sky.Zoom));
            Assert.AreEqual("You are here", SecondOf("ceres"));
            Assert.AreEqual(("3 ports", "Aitken Highport", "Ligeia Terminal", "1 site", (string)null), (SecondOf("mars"), SecondOf("earth"), SecondOf("saturn"), SecondOf("vesta"), SecondOf("jupiter")));
            Assert.AreEqual("You are here | Has a port | No port | A route from here", Legend);
            Assert.AreEqual(// In CI a letter is 8 wide, and the three names have no room.
                "3 bodies share one dot. Press the name to open the list.\nDistances are on a log scale beyond 0.3 AU. Drag to turn, scroll to zoom.", Says);
            // To the Earth, to Vesta and to Mars. The sites on Ceres have no way in the picture.
            Assert.AreEqual((3, 0), (Ways(false).Count, Ways(true).Count));
            Assert.AreEqual(12, _sky.Lines.Lines.Count(line => line.Points.Length > 49), "one orbit for each body that goes around the Sun");
            Assert.IsFalse(_sky.HasQuest);
        }

        [Test]
        public void TheNameOfThePickLeavesItsRouteInSight()
        {
            Show(TacSimChartNamesTests.Live());
            _pick.PickPort("stickney");
            Draw();
            var way = Ways(true).Single();
            Assert.AreEqual(TacSimChartSide.Left, NameOf("mars").Side, "as on the board: the route goes down to the right");
            foreach (var name in _sky.Names.Where(name => name.Mark.Rank <= 1)) Assert.IsFalse(TacSimChartNames.Meets(way.Points[0], way.Points[1], name.Box), name.Mark.Name);
        }

        [TestCase(560f)]
        [TestCase(740f)]
        public void AnOrbitIsRound_AndTheSunIsInItsMiddle(float size)
        {
            _size = size;
            Draw();
            var middle = new Vector2(size, size) / 2f;
            foreach (var orbit in _sky.Lines.Lines.Where(line => line.Points.Length > 49))
            {
                float radius = Vector2.Distance(orbit.Points[0], middle);
                foreach (var point in orbit.Points) Assert.AreEqual(radius, Vector2.Distance(point, middle), 0.01f);
                Assert.AreEqual(orbit.Points[0], orbit.Points[orbit.Points.Length - 1]);
            }
            Assert.AreEqual(middle, _sky.Lines.Lines.First(line => line.Points.Length == 1).Points[0]);
        }

        [Test]
        public void ThePickedPlaceHasTheRingAndItsWholeRoute_AndTheQuestItsDiamond()
        {
            _quest = "mars";
            _pick.PickPort("stickney");
            Draw();
            Assert.AreEqual("Stickney Yards · 2 more", SecondOf("mars"));
            CollectionAssert.AreEqual(new[] { 9f }, RingsAt(PlaceOf("mars")).Select(RadiusOf));
            Assert.AreEqual((1, 2), (Ways(true).Count, Ways(false).Count));
            Assert.AreEqual((PlaceOf("ceres"), PlaceOf("mars")), (Ways(true)[0].Points[0], Ways(true)[0].Points[1]));
            Assert.IsTrue(_sky.HasQuest);
            StringAssert.Contains("The quest's place", Legend);
            // Around "here" the ring of the pick is the wider one.
            _pick.PickPort("ahuna");
            Draw();
            CollectionAssert.AreEqual(new[] { 8f, 12f }, RingsAt(PlaceOf("ceres")).Select(RadiusOf));
            Assert.AreEqual("You are here", SecondOf("ceres"));
            Assert.AreEqual(0, Ways(true).Count);
        }

        [Test]
        public void WithoutAQuestNothingIsAmber()
        {
            bool IsAmber(Color ink) => ink.r == TacSimPalette.Amber.r && ink.g == TacSimPalette.Amber.g && ink.b == TacSimPalette.Amber.b;
            bool Any() => _sky.Lines.Lines.Any(line => IsAmber(line.Ink)) || _root.GetComponentsInChildren<Graphic>().Any(part => IsAmber(part.color));
            _pick.PickPort("stickney");
            Draw();
            Assert.IsFalse(Any());
            _quest = "mars";
            Draw();
            Assert.IsTrue(Any());
        }

        [Test]
        public void TwoDrawsOfOneStateWriteTheMeshOnce()
        {
            int written = _sky.Lines.Written;
            Draw();
            Draw();
            Assert.AreEqual(written, _sky.Lines.Written);
            _pick.PickPort("stickney");
            Draw();
            Assert.AreEqual(written + 1, _sky.Lines.Written);
        }

        [Test]
        public void ALineFadesOutAtBothSides_AndItsBrightnessIsItsWidth()
        {
            var mesh = new VertexHelper();
            _sky.Lines.ModifyMesh(mesh);
            Assert.Less(mesh.currentVertCount, 65_000, "the engine takes no more in one mesh");
            int orbit = _sky.Lines.Lines.ToList().FindIndex(line => line.Points.Length > 49);
            Assert.AreEqual(0, orbit);
            var across = new UIVertex[4];
            for (int i = 0; i < 4; i++) mesh.PopulateUIVertex(ref across[i], i);
            CollectionAssert.AreEqual(new[] { 0, 255, 255, 0 }, across.Select(vertex => (int)vertex.color.a));
            float[] strips = { TacSimChartLines.Soft, 1f - TacSimChartLines.Soft, TacSimChartLines.Soft };
            for (int i = 0; i < 3; i++) Assert.AreEqual(strips[i], Vector3.Distance(across[i].position, across[i + 1].position), 0.001f, $"strip {i} of a line of one pixel");
        }

        [Test]
        public void ALineIsCutIntoDashes_AlsoAroundACorner()
        {
            var dashes = TacSimChartLines.Dashes(new[] { Vector2.zero, new Vector2(10f, 0f), new Vector2(10f, 10f) }, 3f, 5f).ToList();
            Assert.AreEqual(3, dashes.Count);
            CollectionAssert.AreEqual(new[] { Vector2.zero, new Vector2(3f, 0f) }, dashes[0]);
            CollectionAssert.AreEqual(new[] { new Vector2(8f, 0f), new Vector2(10f, 0f), new Vector2(10f, 1f) }, dashes[1]);
            CollectionAssert.AreEqual(new[] { new Vector2(10f, 6f), new Vector2(10f, 9f) }, dashes[2]);
        }

        [Test]
        public void WithoutAChartTheSquareIsEmpty()
        {
            _frame = null;
            Draw();
            Assert.AreEqual((0, 0, string.Empty), (_sky.Names.Count, _sky.Lines.Lines.Count, _sky.Words));
            PressOn(new Vector2(280f, 280f));
            Assert.AreEqual(TacSimChartPicks.Here, _pick.Kind);
        }

        // ---- A press ----------------------------------------------------------------------------------------

        [Test]
        public void ADotOfSeveralBodiesOpensItsList_AndARowPicks()
        {
            PressOn("ceres");
            Assert.AreEqual("3 BODIES SHARE THIS DOT\n✓ Ceres | you are here\nKirkwood | no port\nPallas | no port", _sky.List.Shown);
            Assert.IsFalse(_pick.IsOfThePlayer, "the press picks none of them");
            Row("kirkwood");
            Assert.AreEqual((TacSimChartPicks.Body, "kirkwood", string.Empty), (_pick.Kind, _pick.Body, _sky.List.Shown));
            PressOn("ceres");
            StringAssert.Contains("✓ Kirkwood", _sky.List.Shown);
            Row("ceres");
            Assert.AreEqual((TacSimChartPicks.Here, true), (_pick.Kind, _pick.IsOfThePlayer));
        }

        [Test]
        public void ABodyWithSeveralPlacesOpensTheirList_AndOneWithOneIsPicked()
        {
            PressOn("earth");
            Assert.AreEqual(("luna", string.Empty), (_pick.Port, _sky.List.Shown));
            PressOn("mars");
            Assert.AreEqual("3 PLACES AT MARS\nStickney Yards | port\nVoltaire Anchorage | port · no route\nIsidis Concession | port · no route", _sky.List.Shown);
            Row("isidis");
            Assert.AreEqual("isidis", _pick.Port);
            Assert.AreEqual("Isidis Concession · 2 more", SecondOf("mars"));
            PressOn("mars");
            StringAssert.Contains("✓ Isidis Concession", _sky.List.Shown);
            _sky.Leaves();
            PressOn(PlaceOf("juno") + new Vector2(0f, 13f));
            Assert.AreEqual((TacSimChartPicks.Body, "juno"), (_pick.Kind, _pick.Body));
        }

        [Test]
        public void ABodyOfAListThatHasSeveralPlacesIsPickedWhole()
        {
            // From Luna, with Ceres and its seven places beside Kirkwood.
            Show(TacSimChartPickTests.From("luna", "ceres"));
            PressOn("ceres");
            StringAssert.StartsWith("3 BODIES SHARE THIS DOT\nCeres | 1 port · 6 sites\n", _sky.List.Shown);
            Row("ceres");
            Assert.AreEqual((TacSimChartPicks.Body, "ceres"), (_pick.Kind, _pick.Body));
        }

        [Test]
        public void TheListStandsWholeInThePicture_AndNotOnItsName()
        {
            foreach (string body in new[] { "ceres", "mars" })
            {
                PressOn(body);
                var root = _sky.List.Root;
                var list = new Rect(root.anchoredPosition.x, -root.anchoredPosition.y - TacSimChartSky.PictureTop, root.sizeDelta.x, root.sizeDelta.y);
                Assert.IsTrue(list.xMin >= 0f && list.yMin >= 0f && list.xMax <= 560f && list.yMax <= 560f, body);
                Assert.IsFalse(list.Overlaps(NameOf(body).Box), body);
                _sky.Leaves();
            }
        }

        [Test]
        public void ANewChart_AZoom_ATurnAndAPillCloseTheList_AndNewsDoesNot()
        {
            void Closes(string what, Action how)
            {
                PressOn("mars");
                Assert.IsTrue(_sky.List.IsOpen, what);
                how();
                Assert.IsFalse(_sky.List.IsOpen, what);
                _sky.ResetView();
            }
            Closes("a zoom", () => _sky.ZoomBy(0.25f));
            Closes("a turn", () =>
            {
                _sky.Press(Vector2.zero);
                _sky.Move(new Vector2(9f, 0f), new Vector2(9f, 0f));
            });
            Closes("a pill", () => _sky.Toggle(TacSimChartSky.Rings));
            Closes("a new chart", () => Show(Recorded()));
            Closes("the chart closes", () => _sky.SetShown(false));
            PressOn("mars");
            Draw();
            Assert.IsTrue(_sky.List.IsOpen);
            Assert.IsTrue(_sky.Leaves());
            Assert.IsFalse(_sky.Leaves());
            Assert.IsFalse(_pick.IsOfThePlayer);
        }

        [Test]
        public void InAWindowOfAnotherSizeTheListGoesWithItsDot_AsLongAsThatIsShared()
        {
            PressOn("ceres");
            float was = _sky.List.Root.anchoredPosition.y;
            _size = 620f;
            Draw();
            StringAssert.StartsWith("3 BODIES SHARE THIS DOT", _sky.List.Shown);
            Assert.AreNotEqual(was, _sky.List.Root.anchoredPosition.y);
            _size = 1_500f;
            Draw();
            Assert.IsFalse(_sky.Shared.First(dot => dot.IsHere).IsShared);
            Assert.IsFalse(_sky.List.IsOpen);
        }

        [Test]
        public void EscClosesTheListAndNotTheWindow()
        {
            using var stage = new ScreenStage(new ScreenPicture());
            stage.Pass(1000);
            stage.Hud.SolarMap.SetOpen(true);
            stage.Pass(1000);
            var sky = (TacSimChartSky)stage.Hud.SolarMap.SkyView;
            sky.PressAt(sky.Names.First(name => name.Mark.Key == "mars").Box.center);
            Assert.IsTrue(sky.List.IsOpen);
            Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
            Assert.AreEqual((false, true), (sky.List.IsOpen, stage.Hud.SolarMap.IsOpen));
            // A press in the sky goes to the other side as well.
            sky.PressAt(sky.Names.First(name => name.Mark.Key == "earth").Box.center);
            Assert.AreEqual("luna", stage.Hud.SolarMap.SelectedPortId);
            stage.SetConnection(MushWsConnectionState.Disconnected, 0);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Hud.SolarMap.AskToDraw();
            Assert.IsTrue(sky.PillOf("refresh").Off, "nobody can be asked");
        }

        // ---- The view ---------------------------------------------------------------------------------------

        [Test]
        public void ADragTurnsAndPicksNothing_AndItTiltsOnlyWithThePill()
        {
            var was = PlaceOf("mars");
            var at = PlaceOf("juno");
            _sky.Press(at - new Vector2(60f, 0f));
            _sky.Move(at, new Vector2(60f, -40f));
            Assert.AreNotEqual(was, PlaceOf("mars"));
            Assert.AreEqual(Vector2.Distance(was, new Vector2(280f, 280f)), Vector2.Distance(PlaceOf("mars"), new Vector2(280f, 280f)), 0.01f, "from above it only goes around");
            _sky.Release(PlaceOf("juno"));
            Assert.IsFalse(_pick.IsOfThePlayer);
            // A hand that trembles still presses.
            _sky.Press(PlaceOf("juno"));
            _sky.Move(PlaceOf("juno") + new Vector2(3f, 0f), new Vector2(3f, 0f));
            _sky.Release(PlaceOf("juno") + new Vector2(3f, 0f));
            Assert.AreEqual("juno", _pick.Body);

            _sky.Toggle(TacSimChartSky.Tilt);
            var tilted = PlaceOf("mars");
            _sky.Press(Vector2.zero);
            _sky.Move(new Vector2(0f, 40f), new Vector2(0f, -40f));
            Assert.AreNotEqual(tilted, PlaceOf("mars"));
            StringAssert.Contains("Drag to turn and to tilt", Says);
        }

        [Test]
        public void ANameThatFindsItsSideAgainDoesNotJumpBackDuringADrag()
        {
            // All the way around once, a little at a time: names that met others have gone to other sides.
            _sky.Press(Vector2.zero);
            string Moved() => string.Join(" ", _sky.Names.Where(name => name.Side != TacSimChartSide.Right).Select(name => name.Mark.Key).OrderBy(key => key));
            for (int i = 1; i <= 120; i++) _sky.Move(new Vector2(6f * i, 0f), new Vector2(6f, 0f));
            string kept = Moved();
            _sky.Release(new Vector2(720f, 0f));
            string after = Moved();
            Assert.AreNotEqual(string.Empty, kept);
            Assert.Less(after.Length, kept.Length, "when the mouse comes up the names go to their first free side");
        }

        [Test]
        public void TheWheelKeepsThePointUnderTheMouse_AndThePillsWhatIsPicked()
        {
            var mars = PlaceOf("mars");
            for (int i = 0; i < 6; i++) _sky.Wheel(mars, 1f);
            Assert.AreEqual(1.72f, _sky.Zoom, 0.001f);
            Assert.Less(Vector2.Distance(mars, PlaceOf("mars")), 0.05f);
            _sky.ResetView();
            Assert.AreEqual((mars, 1f), (PlaceOf("mars"), _sky.Zoom));
            _pick.PickPort("titan");
            Draw();
            var saturn = PlaceOf("saturn");
            _sky.ZoomBy(1f);
            Assert.Less(Vector2.Distance(saturn, PlaceOf("saturn")), 0.05f);
            // All the way out nothing is left aside, wherever the mouse is.
            for (int i = 0; i < 30; i++) _sky.Wheel(new Vector2(500f, 30f), -1f);
            Assert.AreEqual(0.7f, _sky.Zoom);
            Assert.AreEqual(new Vector2(280f, 280f), _sky.Marks[0].At, "the Sun is in the middle again");
            for (int i = 0; i < 40; i++) _sky.Wheel(mars, 1f);
            Assert.AreEqual(3f, _sky.Zoom);
        }

        [Test]
        public void EachPillSwitchesItsOwnThing_AndResetLeavesRoutesAndRings()
        {
            _sky.Toggle(TacSimChartSky.Routes);
            Assert.AreEqual(0, Ways(false).Count);
            StringAssert.DoesNotContain("A route from here", Legend);
            _sky.Toggle(TacSimChartSky.Rings);
            Assert.AreEqual(4, _sky.Lines.Lines.Count(line => line.Points.Length > 49 && !line.IsWhole));
            StringAssert.EndsWith("\nRings: as far as a signal gets in 8, 15, 30 and 60 s (3, 6, 12 and 24 min of game time).", Says);
            _sky.Toggle(TacSimChartSky.Tilt);
            Assert.IsTrue(_sky.IsTilted);
            Assert.Greater(_sky.Lines.Lines.Count(line => line.Points.Length == 2), 0, "the stems");
            _sky.ResetView();
            Assert.AreEqual((false, true, false), (_sky.PillOf("routes").IsOn, _sky.PillOf("rings").IsOn, _sky.PillOf("tilt").IsOn));
            _root.GetComponentsInChildren<Button>().First(button => button.name == "ChartSky_refresh").onClick.Invoke();
            Assert.AreEqual(1, _asked);
            Assert.IsFalse(_sky.PillOf("refresh").Off);
        }

        [Test]
        public void EachBodyHasItsOwnDotFromNearby()
        {
            for (int i = 0; i < 8; i++) _sky.ZoomBy(0.25f);
            Assert.IsFalse(_sky.Shared.Any(dot => dot.IsShared));
            Assert.IsFalse(NameOf("ceres").Mark.Opens);
            PressOn(PlaceOf("pallas"));
            Assert.AreEqual("pallas", _pick.Body);
            StringAssert.DoesNotContain("share", Says);
            // Of the bodies outside the picture the legend says nothing.
            StringAssert.DoesNotContain("Has a port", Legend);
        }

        // ---- Under way --------------------------------------------------------------------------------------

        [Test]
        public void HalfOfTheWayPutsTheShipInTheMiddle_AndNoRouteIsDrawn()
        {
            Ship(Voyage("Ceres Freeport", "Stickney Yards", 500, 14_430));
            var ship = NameOf(TacSimChartNames.Ship);
            Assert.Less(Vector2.Distance((PlaceOf("ceres") + PlaceOf("mars")) / 2f, ship.Mark.At), 0.5f);
            Assert.AreEqual(("Starling", "4 h 00 min left"), (ship.Mark.Name, ship.Mark.Second));
            Assert.AreEqual(("Stickney Yards, the port ahead", "The chart starts here"), (SecondOf("mars"), SecondOf("ceres")));
            Assert.AreEqual((1, 1), (Ways(true).Count, Ways(false).Count));
            Assert.AreEqual((PlaceOf("ceres"), ship.Mark.At, PlaceOf("mars")), (Ways(true)[0].Points[0], Ways(true)[0].Points[1], Ways(false)[0].Points[1]));
            Assert.IsEmpty(RingsAt(PlaceOf("ceres")), "nobody is here");
            Assert.IsFalse(RingsAt(PlaceOf("mars")).Single().IsWhole);
            Assert.AreEqual("The ship | The port ahead | Has a port | No port | Flown so far", Legend);
            StringAssert.IsMatch(@"^Under way for Stickney Yards · 4 h 00 min left · there \d\d:\d\d UTC\n", Says);
            _pick.PickPort("stickney");
            Draw();
            CollectionAssert.AreEqual(new[] { 9f, 12f }, RingsAt(PlaceOf("mars")).Select(RadiusOf), "the pick is around the port ahead");
            _sky.Toggle(TacSimChartSky.Routes);
            Assert.AreEqual((0, 0), (Ways(true).Count, Ways(false).Count));
            StringAssert.StartsWith("The ship | ", Legend);
        }

        /// <summary>Also the way that is still ahead: the name of the ship stands beside all of it, in a corner when no side is free.</summary>
        [Test]
        public void TheNameOfTheShipLeavesItsWayInSight()
        {
            // At three quarters the Earth is close, and the wide letters of CI leave no corner free there.
            foreach (int part in new[] { 100, 250, 500, 900 })
            {
                Ship(Voyage("Ceres Freeport", "Stickney Yards", part, 14_430));
                var (from, to) = (PlaceOf("ceres"), PlaceOf("mars"));
                Assert.IsFalse(TacSimChartNames.Meets(from, to, NameOf(TacSimChartNames.Ship).Box), $"at {part}");
            }
        }

        [Test]
        public void AFlightHomeEndsWhereTheChartIsOf_AndARingSaysSo()
        {
            Ship(Voyage("Stickney Yards", "Ceres Freeport", 250, null));
            var ship = _sky.Marks.First(mark => mark.Key == TacSimChartNames.Ship);
            Assert.Less(Vector2.Distance(Vector2.Lerp(PlaceOf("mars"), PlaceOf("ceres"), 0.25f), ship.At), 0.5f);
            Assert.AreEqual("Ceres Freeport, the port ahead", SecondOf("ceres"));
            StringAssert.StartsWith("Under way for Ceres Freeport · arrival time unknown\n", Says);
            Assert.IsFalse(RingsAt(PlaceOf("ceres")).Single().IsWhole);
        }

        [Test]
        public void WithoutABodyForOneEnd_OrOnOneBody_OnlyTheLineSaysIt()
        {
            Ship(Voyage("Ceres Freeport", "Nowhere at all", 500, 60));
            Assert.IsFalse(_sky.Marks.Any(mark => mark.Key == TacSimChartNames.Ship));
            StringAssert.StartsWith("Under way for Nowhere at all · 1 min left · there ", Says);
            Assert.AreEqual((0, 0), (Ways(true).Count, Ways(false).Count));
            Ship(Voyage("Ceres Freeport", "Freeport Commons", 500, 60));
            Assert.IsFalse(_sky.Marks.Any(mark => mark.Key == TacSimChartNames.Ship));
            Assert.AreEqual("Freeport Commons, the site ahead", SecondOf("ceres"));
            Ship(Voyage("Ceres Freeport", "Saturn B-Ring Edge", 500, 0));
            Assert.AreEqual("Saturn B-Ring Edge, the belt ahead", SecondOf("saturn"));
            StringAssert.StartsWith("Under way for Saturn B-Ring Edge · due now\n", Says);
        }

        [Test]
        public void HereIsWhereThePlayerOrTheShipIs_AndInFreeFlightNobody()
        {
            Ship(null, "docked", "ceres");
            Assert.AreEqual("You are here", SecondOf("ceres"));
            Ship(null, "docked", "stickney");
            Assert.AreEqual("The ship lies here", SecondOf("ceres"));
            StringAssert.StartsWith("The ship lies here | ", Legend);
            Ship(null, "docked");
            Assert.AreEqual("You are here", SecondOf("ceres"), "aboard at the berth");
            Ship(@"{""status"":""departing"",""destination"":""Stickney Yards""}", "docked");
            Assert.AreEqual(("You are here", 3), (SecondOf("ceres"), Ways(false).Count), "a ship that is cleared lies at its berth still");
            Ship(Voyage("Ceres Freeport", "Stickney Yards", 500, 60), "free_flight");
            Assert.AreEqual(("The chart starts here", 0), (SecondOf("ceres"), Ways(false).Count));
            Assert.IsFalse(_sky.Marks.Any(mark => mark.Key == TacSimChartNames.Ship), "nobody says where it is");
            StringAssert.DoesNotContain("Under way", Says);
            Ship(Voyage("Ceres Freeport", "Stickney Yards", 500, 60), "under_way", "ceres");
            Assert.AreEqual("You are here", SecondOf("ceres"), "the ship is under way without the player");
            _sky.Toggle(TacSimChartSky.Rings);
            Ship(Voyage("Ceres Freeport", "Stickney Yards", 500, 60));
            StringAssert.EndsWith("\nRings around Ceres: 8, 15, 30 and 60 s of signal (3, 6, 12 and 24 min of game time).", Says);
        }

        // ---- The lines under it -----------------------------------------------------------------------------

        [Test]
        public void OnAPadTheLineSaysWhoseSkyItIs()
        {
            Show(TacSimChartPickTests.From("ahuna", "ceres"));
            StringAssert.StartsWith("The ship stands on Ceres: the sky is the one of Ceres Freeport.\n", Says);
            Assert.AreEqual("You are here", SecondOf("ceres"));
            Assert.AreEqual((0, 0), (Ways(true).Count, Ways(false).Count), "the home port is on the same body");
            StringAssert.DoesNotContain("route", Legend);
            Show(TacSimChartPickTests.From("rheasilvia", "ceres"));
            StringAssert.StartsWith("The ship stands on Vesta.\n", Says);
        }

        [Test]
        public void UnderALegendOfTwoLinesTheLineAboutTheScaleGoes()
        {
            // In CI a letter is 8 wide, so the six signs of a flight take two lines.
            _quest = "mars";
            _sky.Toggle(TacSimChartSky.Rings);
            Ship(Voyage("Ceres Freeport", "Stickney Yards", 500, 14_430));
            Assert.AreEqual(3, _sky.Says.Count());
            StringAssert.DoesNotContain("log scale", Says);
            Assert.AreEqual("The ship | The port ahead | Has a port | No port | Flown so far | The quest's place", Legend);
            _trade = null;
            Draw();
            StringAssert.Contains("log scale", Says);
        }

        [Test]
        public void SeveralSharedDotsAreCounted()
        {
            for (int i = 0; i < 3; i++) _sky.ZoomBy(-0.25f);
            _sky.Toggle(TacSimChartSky.Tilt);
            _sky.Press(Vector2.zero);
            _sky.Move(new Vector2(0f, 200f), new Vector2(0f, -200f));
            _sky.Move(new Vector2(0f, 200f), new Vector2(0f, 400f));
            int shared = _sky.Shared.Count(dot => dot.IsShared);
            if (shared > 1) StringAssert.Contains($"{shared} dots stand for several bodies each.", Says);
            var two = new[] { "A", "B" }.Select(name => new TacSimChartDot { Stars = { new TacSimChartStar { Name = name }, new TacSimChartStar { Name = $"{name}2" } } }).ToList();
            Assert.AreEqual("2 dots stand for several bodies each. Press the name of one to open its list.", TacSimChartSkyWords.Shared(two, _ => true));
            Assert.AreEqual("A and A2 share one dot. Press the name to open the list.", TacSimChartSkyWords.Shared(two.Take(1).ToList(), _ => true));
            Assert.AreEqual("2 bodies share one dot. Press the name to open the list.", TacSimChartSkyWords.Shared(two.Take(1).ToList(), _ => false));
            Assert.IsNull(TacSimChartSkyWords.Shared(new List<TacSimChartDot>(), _ => true));
        }

        [TestCase(24.0, "8, 15, 30 and 60 s")]
        [TestCase(1.0, "3, 6, 12 and 24 min")]
        [TestCase(3_600.0, "0.05, 0.1, 0.2 and 0.4 s")]
        public void TheRingsGoByTheRateOfTheClock(double rate, string own) =>
            Assert.AreEqual($"Rings: as far as a signal gets in {own} (3, 6, 12 and 24 min of game time).", TacSimChartSkyWords.Rings(TacSimSolarChartFrame.LagRingMinutes, rate, null));

        [Test]
        public void TheLinesFitUnderThePicture_AndTheSignOfThePillsIsInTheFont()
        {
            var plain = new FontFile("IBMPlexSans-Regular");
            foreach (string line in new[]
            {
                TacSimChartSkyWords.Scale(0.3, true), TacSimChartSkyWords.Rings(TacSimSolarChartFrame.LagRingMinutes, 24.0, null), TacSimChartSkyWords.Rings(TacSimSolarChartFrame.LagRingMinutes, 24.0, "Ceres"),
                "Ceres, Kirkwood and Pallas share one dot. Press the name to open the list.", "2 dots stand for several bodies each. Press the name of one to open its list.",
            }) Assert.LessOrEqual(plain.Width(line, 12), 560f, line);
            Assert.LessOrEqual(plain.Width("Under way for Rheasilvia Commons · 11 h 59 min left · there 11:29 (18:29 UTC)", 13), 560f);
            Assert.IsTrue(plain.Has('−'));
        }
    }
}
