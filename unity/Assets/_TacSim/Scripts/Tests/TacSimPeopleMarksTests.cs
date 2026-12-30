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

        // ---- In the room ----------------------------------------------------------------------------------------

        private static void With(System.Action<PeopleRig> check)
        {
            using var rig = new PeopleRig();
            // The player looks north. One meter is 40 units, so that nobody stands before another.
            rig.Hud.PeopleMarks.ProjectForTests = at =>
            {
                var from = at - rig.Player.transform.position;
                return new Vector3(800f + from.x * 40f, 450f + from.y * 40f, from.z + 3.6f);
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
            Assert.AreEqual(TacSimPeopleMarks.OverFeetM * 40f, at.yMin, 1f);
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
