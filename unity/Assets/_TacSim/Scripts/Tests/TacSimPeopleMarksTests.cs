using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using static TacSim.Tests.PeopleRig;
using Form = TacSim.UI.TacSimPeopleMarks.Form;
using Wanted = TacSim.UI.TacSimPeopleMarks.Wanted;

namespace TacSim.Tests
{
    /// <summary>The names over people, and which of them give way when they would lie over one another.</summary>
    [TestFixture]
    internal sealed class TacSimPeopleMarksTests
    {
        private const string Nadia = "Nadia Okafor-Sato", Visitor = "A visitor";
        private static readonly Vector2 Whole = new Vector2(200f, 40f), NameOnly = new Vector2(200f, 22f);

        // ---- Who gives way --------------------------------------------------------------------------------------

        private static Form[] Crowd(int people, bool haveMarks, out List<Rect> places)
        {
            var all = TacSimPeopleMarks.Arrange(Enumerable.Range(0, people).Select(_ => new Wanted(Vector2.zero, Whole, NameOnly, haveMarks)).ToList());
            places = all.Where(one => one.Form != Form.None).Select(one => one.At).ToList();
            return all.Select(one => one.Form).ToArray();
        }

        [Test]
        public void ALabelGoesUpTwice_ThenLosesItsSecondLine_ThenItsName_AndNeverItsMark()
        {
            CollectionAssert.AreEqual(new[] { Form.Whole, Form.Whole, Form.Whole, Form.None }, Crowd(4, false, out var places));
            CollectionAssert.AreEqual(new[] { 0f, 42f, 84f }, places.Select(one => one.yMin));
            CollectionAssert.AreEqual(new[] { Form.Whole, Form.Whole, Form.Whole, Form.MarkOnly, Form.MarkOnly }, Crowd(5, true, out places));
            Assert.AreEqual(22f, places.Last().width);
        }

        [Test]
        public void WhereOnlyALineHasRoomItKeepsTheName()
        {
            // Two stand so low and so high that a whole label fits nowhere, and a line between them does.
            var places = TacSimPeopleMarks.Arrange(new[]
            {
                new Wanted(new Vector2(0f, -40f), Whole, NameOnly, false), new Wanted(new Vector2(0f, 25f), new Vector2(200f, 120f), NameOnly, false), new Wanted(Vector2.zero, Whole, NameOnly, false),
            });
            Assert.AreEqual((Form.NameOnly, 0f), (places[2].Form, places[2].At.yMin));
        }

        [Test]
        public void WhoeverStandsApartKeepsTheirPlace()
        {
            var places = TacSimPeopleMarks.Arrange(new[] { new Wanted(Vector2.zero, Whole, NameOnly, false), new Wanted(new Vector2(210f, 0f), Whole, NameOnly, false) });
            Assert.IsTrue(places.All(one => one.Form == Form.Whole && one.At.yMin == 0f));
        }

        private static Wanted One(float x, bool hasMark = false, int was = TacSimPeopleMarks.Nowhere) => new Wanted(new Vector2(x, 0f), Whole, NameOnly, hasMark, was);
        private static (Form, float) At(IReadOnlyList<Rect> covered, params Wanted[] labels) => TacSimPeopleMarks.Arrange(labels, covered).Select(one => (one.Form, one.At.yMin)).Last();

        [Test]
        public void UnderAPanelALabelGoesUp_AndWhereEveryStepIsCoveredThereIsNone_AndItTakesNoPlace()
        {
            Assert.AreEqual((Form.Whole, 42f), At(new[] { new Rect(-300f, -20f, 600f, 30f) }, One(0f)));
            // Only the second line of the lowest place is covered, and the name would have room.
            var high = new[] { new Rect(-300f, 32f, 600f, 200f) };
            Assert.AreEqual((Form.None, 0f), At(high, One(0f)));
            Assert.AreEqual((Form.None, 0f), At(high, One(0f, hasMark: true)), "nor does the mark show through");
            // The one at the left has the panel over its end, and would else send up the one beside it.
            Assert.AreEqual((Form.Whole, 0f), At(new[] { new Rect(-300f, -20f, 110f, 300f) }, One(-150f, hasMark: true), One(0f)));
            // In a crowd a mark is not left out, but it keeps out of the panel too.
            var crowd = new[] { One(0f, true), One(0f, true), One(0f, true) };
            Assert.AreEqual((Form.MarkOnly, 24f), At(new[] { new Rect(-300f, -20f, 600f, 20f) }, crowd[0], crowd[1], crowd[2], One(0f, true)));
        }

        [Test]
        public void AtTheEdgeOfAPanelALabelDoesNotComeAndGo()
        {
            // It keeps its place until the panel touches it, and has it again when it is well away.
            Rect[] Panel(float edge) => new[] { new Rect(100f + edge, -20f, 300f, 300f) };
            Assert.AreEqual((Form.Whole, 0f), At(Panel(0.5f), One(0f, was: 0)));
            Assert.AreEqual((Form.None, 0f), At(Panel(-0.5f), One(0f, was: 0)));
            Assert.AreEqual((Form.None, 0f), At(Panel(TacSimPeopleMarks.BackFrom - 0.5f), One(0f)));
            Assert.AreEqual((Form.Whole, 0f), At(Panel(TacSimPeopleMarks.BackFrom + 0.5f), One(0f)));
            // The same for one that the panel sent up.
            Rect[] Low(float edge) => new[] { new Rect(-300f, -100f, 600f, 100f + edge) };
            Assert.AreEqual((Form.Whole, 42f), At(Low(0.5f), One(0f, was: 0)));
            Assert.AreEqual((Form.Whole, 42f), At(Low(-0.5f), One(0f, was: 1)));
            Assert.AreEqual((Form.Whole, 0f), At(Low(-TacSimPeopleMarks.BackFrom - 0.5f), One(0f, was: 1)));
        }

        // ---- Behind the panels ----------------------------------------------------------------------------------

        private static void Follow(ScreenStage stage) =>
            typeof(TacSimHudController).GetMethod("FollowPeople", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(stage.Hud, null);

        /// <summary>The people of the hall stand behind one point of the view after another, over all of it.</summary>
        private static int NoNameLiesUnder(ScreenStage stage, params string[] parts)
        {
            var screen = new Vector2(1600f, 900f);
            var room = stage.Hud.Room;
            room.Arrange(screen, false);
            Follow(stage);
            var places = parts.Select(name =>
            {
                var part = stage.Hud.GetComponentsInChildren<RectTransform>().Single(one => one.name == name);
                Assert.IsTrue(part.GetComponent<CanvasGroup>() == null || part.GetComponent<CanvasGroup>().alpha > 0f, name);
                // A window has its place by its middle, and is made smaller where it has no room.
                var size = room.MadeSize(part) * part.localScale.x;
                var at = room.Place(part, screen);
                return (name, at: room.Windows.Contains(part) && part.anchorMin == part.anchorMax ? new Rect(part.anchoredPosition - size * 0.5f, size) : new Rect(at.x - 800f, at.y - 450f, at.width, at.height));
            }).ToList();
            int shown = 0;
            for (float x = 10f; x < 1600f; x += 60f)
                for (float y = 10f; y < 900f; y += 22f)
                {
                    stage.Hud.PeopleMarks.ProjectForTests = _ => new Vector3(x, y, 5f);
                    Follow(stage);
                    foreach (var label in stage.Hud.PeopleMarks.Shown)
                    {
                        shown++;
                        foreach (var (name, at) in places) Assert.IsFalse(at.Overlaps(label.At), $"{label.Name} at {label.At} and {name} at {at}");
                    }
                }
            return shown;
        }

        private static void Picture(string id, System.Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            check(stage);
        }

        [Test]
        public void NoNameShowsThroughAPartOfTheHud() => Picture("main-target-crew", stage =>
        {
            stage.Hud.FloatingCallouts.ShowMilestoneBanner("QUEST COMPLETED: FIRST PAPERS", Color.green, 60f);
            int shown = NoNameLiesUnder(stage, "DeckMap", "CommsDrawer", "PinnedObjectiveTracker", "TargetFrame", "RoomQuestActionBanner", "ActiveRpSceneBanner",
                "StatusStrip", "PanelBar", "ArenaMilestoneBanner", "InteractBanner", "QuickActionBar");
            Assert.Greater(shown, 100, "and in the open view there are names");
        });

        [TestCase("main-ask-confirm", TacSimHudController.QuestionPanelName)]
        [TestCase("detail-note", "ModalInspector")]
        public void NoNameShowsThroughAWindow(string id, string window) => Picture(id, stage => Assert.Greater(NoNameLiesUnder(stage, window, "DeckMap", "CommsDrawer"), 0));

        [Test]
        public void TheCardOfTheOptionsHidesNames_AndAPartThatSteppedBackDoesNot() => Picture("options-display", stage =>
        {
            var screen = new Vector2(1600f, 900f);
            var room = stage.Hud.Room;
            room.Arrange(screen, false);
            Rect From(Rect at) => new Rect(at.x - 800f, at.y - 450f, at.width, at.height);
            ((RectTransform)room.Named("DeckMap").parent).sizeDelta = screen;
            var card = stage.Hud.DisplayOptions.Card;
            room.FitCard(card);
            var size = room.MadeSize(card) * card.localScale.x;
            var at = new Rect(card.anchoredPosition - size * 0.5f, size);
            Assert.IsTrue(room.Covered(screen).Any(one => one.Overlaps(at) && one.Contains(at.center) && one.width >= at.width - 0.01f));
            stage.Hud.DisplayOptions.SetOpen(false);
            room.FitCard(card);
            Assert.IsFalse(room.Covered(screen).Any(one => one.Contains(at.center)), "it is closed");

            var map = From(room.Place(room.Named("DeckMap"), screen));
            CollectionAssert.Contains(room.Covered(screen), map);
            TacSimWindowRoom.StepBack(room.Named("DeckMap").gameObject, true);
            CollectionAssert.DoesNotContain(room.Covered(screen), map);
        });

        [Test]
        public void TheCameraMovesBeforeTheNamesArePut()
        {
            int Order(System.Type type) => type.GetCustomAttributes(typeof(DefaultExecutionOrder), true).Cast<DefaultExecutionOrder>().Select(one => one.order).FirstOrDefault();
            Assert.Less(Order(typeof(TacSim.Character.TacSimCameraRig)), Order(typeof(TacSimHudController)));
        }

        // ---- In the room ----------------------------------------------------------------------------------------

        private static void With(System.Action<PeopleRig> check)
        {
            using var rig = new PeopleRig();
            // The player looks north. One meter is 25 units, so that nobody stands before another or behind a panel.
            rig.Hud.PeopleMarks.ProjectForTests = at =>
            {
                var from = at - rig.Player.transform.position;
                return new Vector3(800f + from.x * 25f, 450f + from.y * 25f, from.z + 3.6f);
            };
            check(rig);
        }

        private static string[] Labels(PeopleRig rig)
        {
            rig.Tick();
            rig.Draw();
            return rig.Hud.PeopleMarks.Shown.OrderBy(one => one.Name).Select(one => $"{one.Mark} {one.Name}: {one.Under}{(one.IsPicked ? " (picked)" : string.Empty)}").ToArray();
        }

        /// <summary>Everybody stands on a line that runs west to east before the player.</summary>
        private static void Line(PeopleRig rig, float metresNorth, params string[] names)
        {
            for (int i = 0; i < names.Length; i++) rig.Person(names[i]).transform.position = rig.Player.transform.position + new Vector3((i - (names.Length - 1) * 0.5f) * 9f, 0f, metresNorth);
        }

        [Test]
        public void EachPersonOfTheRoomHasTheirNameTheirMarkAndWhatTheyAre() => With(rig =>
        {
            rig.Shows(Exchange, Rosalind, Nadia, Visitor);
            rig.Marks(Mark(Rosalind, "turn_in"), Mark(Nadia, "passenger"));
            Line(rig, 4f, Rosalind, Visitor, Nadia);
            CollectionAssert.AreEqual(new[] { "None A visitor: 4.0 m", "Passenger Nadia Okafor-Sato: Passenger · 9.8 m", "TurnIn Rosalind Qureshi-Mbeki: Ice and fuel · 9.8 m" }, Labels(rig));

            rig.Player.SelectTarget(rig.Person(Visitor));
            CollectionAssert.Contains(Labels(rig), "None A visitor: 4.0 m (picked)");
            var at = rig.Hud.PeopleMarks.Shown.Single(one => one.IsPicked).At;
            Assert.AreEqual(0f, at.center.x, 1f, "over the head");
            Assert.AreEqual(TacSimPeopleMarks.OverFeetM * 25f, at.yMin, 1f);
        });

        [Test]
        public void InACrowdThePickedOneComesFirst_ThenAMark_ThenTheNearest() => With(rig =>
        {
            rig.Shows(Concourse, "Near", "Farther", "Marked", "Picked");
            rig.Marks(Mark("Marked", "passenger"));
            // All in one line of sight, so that each name wants the same place.
            foreach (var (name, metres) in new[] { ("Near", 3f), ("Farther", 4f), ("Marked", 5f), ("Picked", 6f) })
                rig.Person(name).transform.position = rig.Player.transform.position + new Vector3(0f, 0f, metres);
            rig.Player.SelectTarget(rig.Person("Picked"));
            CollectionAssert.AreEqual(new[] { "None Near: ", "None Picked: 6.0 m (picked)", "Passenger Marked: Passenger · 5.0 m" }, Labels(rig).OrderBy(one => one, System.StringComparer.Ordinal),
                "the nearest lost its second line, and there is no room for the fourth");
            Assert.AreEqual("Picked", rig.Hud.PeopleMarks.Shown.OrderBy(one => one.At.yMin).First().Name, "it stands over the head");
        });

        [Test]
        public void ANameThatAPanelTookAwayComesBackWhenItIsClearOfIt() => With(rig =>
        {
            rig.Shows(Exchange, Nadia);
            Line(rig, 4f, Nadia);
            Assert.AreEqual(1, Labels(rig).Length);
            var marks = rig.Hud.PeopleMarks;
            float end = marks.Shown.Single().At.xMax;
            int Beside(float away)
            {
                marks.Draw(null, rig.Player.transform.position, new Vector2(1600f, 900f), new[] { new Rect(end + away, -450f, 300f, 900f) });
                return marks.Shown.Count();
            }
            CollectionAssert.AreEqual(new[] { 1, 0, 0, 1, 1 }, new[] { Beside(0.5f), Beside(-0.5f), Beside(0.5f), Beside(TacSimPeopleMarks.BackFrom + 0.5f), Beside(0.5f) });
            // Whoever was out of the view is new there, and has no place to keep.
            Line(rig, -5f, Nadia);
            Assert.AreEqual(0, Beside(0.5f));
            Line(rig, 4f, Nadia);
            Assert.AreEqual(0, Beside(0.5f));
        });

        [Test]
        public void ThePilotAndThePersonForHireSaySo() => With(rig =>
        {
            rig.Shows(Exchange, "Pilot Aria", Visitor);
            rig.Marks(Mark(Visitor, "crew_hire"));
            Line(rig, 4f, "Pilot Aria", Visitor);
            CollectionAssert.AreEqual(new[] { "Crew A visitor: For hire · 6.0 m", "None Pilot Aria: Pilot · 6.0 m" }, Labels(rig));
        });

        [Test]
        public void WhoIsBehindTheCameraFarAwayOrGoneHasNoName() => With(rig =>
        {
            rig.Shows(Exchange, Nadia);
            Line(rig, 4f, Nadia);
            Assert.AreEqual(1, Labels(rig).Length);
            Line(rig, -5f, Nadia);
            Assert.IsEmpty(Labels(rig), "behind the camera");
            Line(rig, 28.5f, Nadia);
            Assert.IsEmpty(Labels(rig), "farther than a click reaches");
            Line(rig, 4f, Nadia);
            rig.Person(Nadia).enabled = false;
            rig.Draw();
            Assert.IsEmpty(rig.Hud.PeopleMarks.Shown, "in the next room, and at once");
            rig.Shows(Exchange, Nadia);
            Line(rig, 4f, Nadia);
            Assert.AreEqual(1, Labels(rig).Length);
            rig.Shows(Exchange);
            Assert.IsEmpty(Labels(rig));
            Assert.AreEqual(0, rig.Hud.GetComponentsInChildren<Transform>(true).Count(one => one.name == "Person"), "nothing of them stays");
        });

        [Test]
        public void TheNamesGoWithTheHudAndWithTheWalk_AndNotWithAnotherCharacter() => With(rig =>
        {
            rig.Shows(Exchange, Nadia);
            Line(rig, 4f, Nadia);
            Assert.AreEqual(1, Labels(rig).Length);
            rig.Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Cinematic);
            Assert.IsEmpty(Labels(rig));
            rig.Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Standard);
            Assert.AreEqual(1, Labels(rig).Length);
            rig.Tick(TacSimActiveStage.ShipHelmSeated);
            rig.Draw();
            Assert.IsEmpty(rig.Hud.PeopleMarks.Shown);
            rig.Tick(TacSimActiveStage.StationWalk);
            rig.Hud.ResetSessionState();
            rig.Draw();
            Assert.IsEmpty(rig.Hud.PeopleMarks.Shown);
        });

        [Test]
        public void TheLayerLiesUnderEveryPart_AndTakesNoPress() => With(rig =>
        {
            var layer = rig.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == "PeopleMarks");
            foreach (string name in TacSimWindowRoom.PartNames.Where(name => rig.Hud.Room.Named(name) is { } part && part.parent == layer.parent && name != "TargetUnitFrame"))
                Assert.Less(layer.GetSiblingIndex(), rig.Hud.Room.Named(name).GetSiblingIndex(), name);
            var canvas = layer.GetComponent<Canvas>();
            Assert.IsFalse(canvas.overrideSorting);
            Assert.IsTrue(canvas.vertexColorAlwaysGammaSpace);
            Assert.IsNull(layer.GetComponent<UnityEngine.UI.GraphicRaycaster>());
            Assert.IsEmpty(rig.Station.GetComponentsInChildren<Transform>(true).Where(one => one.name == "Nameplate" || one.name == "QuestMarker"), "the world has no names of its own");
        });
    }
}
