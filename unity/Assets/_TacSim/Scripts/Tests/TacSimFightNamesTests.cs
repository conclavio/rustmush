#if !UNITY_5_3_OR_NEWER
using System.Linq;
using NUnit.Framework;
using TacSim.Arena;
using TacSim.Character;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The view of a fight: names, rings and the zone, and what no longer stands over it.</summary>
    public sealed class TacSimFightNamesTests : FightSeat
    {
        private OocArenaController Arena => Game.ArenaStage;
        private TacSimFightNames Names => ((TacSimFightHeader)Fight.PartOf(TacSimFightPlace.Header)).Names;

        private void Crowd() => Push(ScreenPictures.Crowd(), FightFrames.Ground);

        // ---- Names -------------------------------------------------------------------------------------------

        [Test]
        public void ANameHasADistanceAndNoChanceAndNoHealth()
        {
            Push(FightFrames.Tank, FightFrames.Yard);
            string[] words = TacSimFightNames.Of(Fight, null).Select(one => one.Words).ToArray();
            CollectionAssert.AreEqual(new[] { "BA · 440 m", "X3 · 200 m", "X4 · 600 m", "RB · 100 m", "The Roof · 85 m", "The Ford · 190 m", "The Woods · 488 m" }, words);
            Assert.IsFalse(words.Any(one => one.Contains("%")));
            Assert.AreEqual("BA", TacSimFightNames.Of(Fight, null).Single(one => one.IsLock).Contact);
        }

        /// <summary>The lock has a finer distance than the others, and the view, the map, the card and the list all say that one, in the same unit.</summary>
        [Test]
        public void AContactHasOneDistanceOnTheWholeScreen()
        {
            foreach (var (fine, says) in new[] { (260, "260 m"), (1_640, "1.6 km") })
            {
                var frame = FightFrames.Mk2();
                frame["lock_range_m"] = JsonNode.FromLong(fine);
                frame["contacts"][0]["range_m"] = JsonNode.FromLong(250);
                frame["contacts"][0]["cell"] = JsonNode.Parse("[90, 20]");
                Push(frame, FightFrames.Yard);
                var lockNow = Fight.Frame.Lock;
                Assert.AreEqual($"BA · {says}", TacSimFightNames.Of(Fight, null).Single(one => one.IsLock).Words);
                Assert.AreEqual($"BA · {says}", TacSimFightMapCard.Things(Fight.Frame, Fight.Ground, Fight.Contacts, Fight.At, 0f).Single(one => one.Key == lockNow.Id).NameAtEdge);
                Fight.Point(lockNow.Id);
                StringAssert.EndsWith($" · {says}", ((TacSimFightMapCard)Fight.PartOf(TacSimFightPlace.Map)).Under);
                StringAssert.StartsWith(says, TacSimFightParts.FactsOf(Fight.Frame).First());
                StringAssert.StartsWith(says, TacSimContactList.Far(Fight.Frame, lockNow));
            }
        }

        [Test]
        public void TheZoneAndTheGoalStandInTheWords()
        {
            Crowd();
            var names = TacSimFightNames.Of(Fight, (106, 194));
            Assert.AreEqual("W2 · wreck · 345 m", names.Single(one => one.Key == "W2").Words);
            StringAssert.StartsWith("keep The Crossroads · ", names.Single(one => one.Letter == "B").Words);
            Assert.IsTrue(names.Single(one => one.IsLit).Letter == "C");
            StringAssert.StartsWith("goal · ", TacSimFightNames.Of(Fight, (100, 100)).Single(one => one.Key == "goal").Words);
        }

        [Test]
        public void WithoutTheRealGroundNoPlaceHasAName()
        {
            Push(FightFrames.Hold);
            Assert.IsFalse(TacSimFightNames.Of(Fight, null).Any(one => one.Letter != null));
            Assert.IsFalse(Arena.GetComponentsInChildren<Transform>(true).Any(one => one.name.StartsWith("KeySpot_") && one.gameObject.activeInHierarchy), "nor a pole to press");
            Push(FightFrames.Hold, FightFrames.Ground);
            Assert.AreEqual(5, Arena.GetComponentsInChildren<Transform>(true).Count(one => one.name.StartsWith("KeySpot_") && one.gameObject.activeInHierarchy));
        }

        /// <summary>A name behind a card or on another name is left out. The first ones keep their place, and the lock is the first.</summary>
        [Test]
        public void ANameThatIsCoveredIsLeftOut()
        {
            Crowd();
            Names.PlaceForTests = key => key switch { "BA" => new Vector2(0f, 0f), "RC" => new Vector2(10f, 5f), "X3" => new Vector2(0f, 100f), "BK" => new Vector2(700f, 100f), _ => (Vector2?)null };
            Tick();
            CollectionAssert.AreEqual(new[] { "BA · 158 m", "X3 · 261 m" }, Names.Seen.ToArray(), "RC lies on BA, and BK behind the right column");
            Names.PlaceForTests = key => key == "RC" ? new Vector2(10f, 5f) : (Vector2?)null;
            Tick();
            CollectionAssert.AreEqual(new[] { "RC · 318 m" }, Names.Seen.ToArray());
            Push(JsonNode.Parse(@"{ ""seated"": false }"));
            CollectionAssert.IsEmpty(Names.Seen);
        }

        [Test]
        public void ANameSlidesDownItsPoleAndTakesNoPress()
        {
            Assert.AreEqual(new Vector2(0f, 50f), TacSimFightNames.OnPole(new Vector2(0f, 50f), new Vector2(0f, 0f), 100f));
            Assert.AreEqual(new Vector2(10f, 100f), TacSimFightNames.OnPole(new Vector2(20f, 200f), new Vector2(0f, 0f), 100f));
            Assert.IsNull(TacSimFightNames.OnPole(new Vector2(0f, 200f), new Vector2(0f, 150f), 100f));
            Crowd();
            Assert.IsFalse(Hud.GetComponentsInChildren<CanvasGroup>(true).Single(one => one.name == TacSimFightNames.LayerName).blocksRaycasts);
        }

        // ---- Rings and the zone ------------------------------------------------------------------------------

        [Test]
        public void OnlyTheLockHasARingAndNoUnitHasWordsOrADisk()
        {
            Crowd();
            Arena.SyncArenaTacticalVisuals();
            Assert.IsTrue(Arena.IsLockedTargetGroundRingVisible);
            foreach (string name in new[] { "BA", "RB", "X3", "W2" })
            {
                Assert.IsFalse(Arena.HasOldWordsOver(name), name);
                Assert.IsTrue(Arena.TryGetContactRig(name, out var rig));
                Assert.IsFalse(rig.GroundIffRingRenderer.enabled, name);
            }
            Assert.IsFalse(Arena.PlayerRig.Billboard.gameObject.activeSelf);
            Push(ScreenPictures.Crowd().With(@"{ ""lock"": null, ""lock_designator"": null }"));
            Arena.SyncArenaTacticalVisuals();
            Assert.IsFalse(Arena.IsLockedTargetGroundRingVisible);
        }

        /// <summary>A sight of 600 m has a ring of 600 m. One of 0 has none.</summary>
        [Test]
        public void TheRingOfTheSightHasItsTrueSize()
        {
            Crowd();
            Arena.SyncArenaTacticalVisuals();
            Assert.AreEqual(600, Arena.SightToldM);
            Assert.IsTrue(Arena.IsArenaRangeRingVisible);
            foreach (string sight in new[] { "0", "null" })
            {
                Push(ScreenPictures.Crowd().With($@"{{ ""sight_m"": {sight} }}"));
                Arena.SyncArenaTacticalVisuals();
                Assert.IsFalse(Arena.IsArenaRangeRingVisible, sight);
            }
        }

        [Test]
        public void TheReachOfTheJammerIsDrawnOnlyWhenItWasTold()
        {
            Push(FightFrames.Tank.With(@"{ ""ecm"": ""on"", ""notices"": [] }"), FightFrames.Yard);
            Arena.SyncArenaTacticalVisuals();
            Assert.IsFalse(Arena.IsEcmJammerRingVisible);
            Push(FightFrames.Tank.With(@"{ ""ecm"": ""on"", ""notices"": [{ ""kind"": ""emcon_on"", ""detail"": { ""radius_m"": 140 } }] }"));
            Arena.SyncArenaTacticalVisuals();
            Assert.IsTrue(Arena.IsEcmJammerRingVisible);
        }

        [Test]
        public void TheZoneIsASquareOnTheGround()
        {
            Crowd();
            Assert.IsTrue(Arena.IsZoneFenced);
            var edge = Arena.FenceEdge;
            Assert.AreEqual(130f, edge.Max(at => at.x) - edge.Min(at => at.x), 0.01f);
            Assert.AreEqual(130f, edge.Max(at => at.z) - edge.Min(at => at.z), 0.01f);
            var middle = Arena.InView((129, 97), 0f).Value;
            Assert.AreEqual(middle.x, (edge.Max(at => at.x) + edge.Min(at => at.x)) / 2f, 0.01f);
            Assert.IsFalse(Arena.GetComponentsInChildren<Transform>(true).Any(one => one.name == "DynamicObjectiveZone" && one.gameObject.activeInHierarchy), "no round disk beside it");
            Push(ScreenPictures.Crowd().With(@"{ ""objective"": null }"));
            Assert.IsFalse(Arena.IsZoneFenced);
        }

        [Test]
        public void TheGoalIsTheOneOfTheServer()
        {
            Crowd();
            Assert.AreEqual((106, 194), Arena.GoalInView.Value);
            Push(ScreenPictures.Crowd().With(@"{ ""motor"": { ""goal"": [106, 194], ""outcome"": ""arrived"" } }"));
            Assert.IsNull(Arena.GoalInView);
            Arena.ExecuteCockpitAction("drive 120,88");
            Assert.AreEqual((120, 88), Arena.GoalInView.Value, "ordered here a moment ago");
        }

        /// <summary>A press on the pole of B drives there, by the act of the strip and of the map.</summary>
        [Test]
        public void APressOnAPoleDrivesThere()
        {
            Crowd();
            Sent.Clear();
            Assert.IsTrue(Arena.ScreenTakesVerb("drive B"));
            CollectionAssert.AreEqual(new[] { "drive B" }, Sent);
            var pole = Arena.GetComponentsInChildren<Transform>(true).Single(one => one.name == "KeySpot_B");
            Assert.IsTrue(pole.gameObject.activeInHierarchy && pole.GetComponent<SphereCollider>() != null);
        }

        [Test]
        public void AReplayHasItsMarkersAsBefore()
        {
            Crowd();
            TMPro.TextMeshPro Label() => Arena.GetComponentsInChildren<TMPro.TextMeshPro>(true).First(one => one.text.Contains("THE CROSSROADS"));
            Assert.IsFalse(Label().gameObject.activeSelf);
            Push(JsonNode.Parse(@"{ ""seated"": false }"));
            Arena.HandleReplayPanelFrame(ScreenStage.Fixture("replay/replay.json"));
            Assert.IsTrue(Arena.IsReplayModeActive);
            Assert.IsTrue(Label().gameObject.activeSelf);
            Assert.IsFalse(Arena.IsZoneFenced);
        }

        // ---- What happens ------------------------------------------------------------------------------------

        private const string Notice = @"{{ ""notices"": [{{ ""kind"": ""{0}"", ""designator"": ""BA"", ""section"": ""left_arm"", ""text"": ""x"", ""weapon"": ""cannon"", ""refusal"": ""cycling"", ""detail"": {{ ""radius_m"": 90 }} }}] }}";

        [Test]
        public void NothingIsCalledOutOverTheView([Values("kill", "target_section_lost", "locked", "hit", "miss", "struck", "struck_spent", "emcon_on", "emcon_off", "section_lost", "destroyed", "disabled", "refused", "blocked", "receiver_degraded", "drive_arrived", "slot_fired")] string kind)
        {
            Crowd();
            Push(ScreenPictures.Crowd().With(string.Format(Notice, kind)));
            Assert.AreEqual(0, Hud.FloatingCallouts.ActivePopupCount, Hud.FloatingCallouts.LastShownText);
            Assert.IsFalse(Hud.FloatingCallouts.IsMilestoneBannerVisible);
        }

        [Test]
        public void CameraOpticsAnOrderAndAHeldShotAreNotCalledOut()
        {
            Push(FightFrames.Detachment);
            Game.ToggleGroundVehicleCameraMode();
            Game.CycleArenaOpticsZoom();
            Push(FightFrames.Tank.With(@"{ ""lock"": ""2222222222222222"", ""lock_designator"": ""RB"" }"));
            Assert.IsFalse(Arena.MayFireAtLock());
            Assert.AreEqual(0, Hud.FloatingCallouts.ActivePopupCount, Hud.FloatingCallouts.LastShownText);
        }

        [Test]
        public void AReplayStillTellsOfTheCamera()
        {
            Arena.ApplyLiveArenaMap(FightFrames.Yard);
            Arena.HandleReplayPanelFrame(ScreenStage.Fixture("replay/replay.json"));
            Assert.IsTrue(Arena.IsReplayModeActive);
            Game.ToggleGroundVehicleCameraMode();
            StringAssert.StartsWith("CAMERA: ", Hud.FloatingCallouts.LastShownText);
            Game.CycleArenaOpticsZoom();
            StringAssert.StartsWith("OPTICS: ", Hud.FloatingCallouts.LastShownText);
        }

        [TestCase("hit", "turret", "Hit: turret"), TestCase("hit", "", "Hit"), TestCase("miss", "", "Miss"), TestCase("target_section_lost", "left_arm", "Left arm destroyed"), TestCase("kill", "", "BA destroyed")]
        public void TheWordAtTheTarget(string kind, string section, string says)
        {
            Assert.AreEqual(says, OocArenaController.HitWords(kind, section, "BA"));
            Crowd();
            Push(ScreenPictures.Crowd().With($@"{{ ""notices"": [{{ ""kind"": ""{kind}"", ""designator"": ""BA"", ""section"": ""{section}"", ""text"": ""x"" }}] }}"));
            Assert.AreEqual(says, Arena.LastWorldPopupText);
            Assert.AreEqual(kind != "target_section_lost", Arena.ActiveShotTracerCount == 1);
        }

        // ---- The own machine is hit --------------------------------------------------------------------------

        private static string Hull(int front, int rear, int inside = 60) => $@"{{ ""sections"": [{{ ""id"": ""hull"", ""condition"": ""intact"", ""internals"": {inside}, ""internals_max"": 60, ""facets"": [{{ ""id"": ""front"", ""armor"": {front}, ""armor_max"": 80 }}, {{ ""id"": ""rear"", ""armor"": {rear}, ""armor_max"": 30 }}] }}] }}";

        private (float Front, float Rear, float Left) Arcs()
        {
            var at = Hud.TacticalBrackets;
            return (at.GetDamageArcAlpha("FRONT"), at.GetDamageArcAlpha("REAR"), at.GetDamageArcAlpha("LEFT"));
        }

        /// <summary>The server names no shooter, so nothing is drawn from one. The side is that of the plate that has less now.</summary>
        [Test]
        public void AHitLightsTheSideOfThePlateAndDrawsNoShot()
        {
            Push(FightFrames.Tank.With(Hull(80, 30)), FightFrames.Yard);
            Push(FightFrames.Tank.With(Hull(80, 29)).With(@"{ ""notices"": [{ ""kind"": ""struck"", ""section"": ""hull"", ""text"": ""x"" }] }"));
            Assert.AreEqual(0, Arena.ActiveShotTracerCount);
            Assert.Greater(Arcs().Rear, 0.5f);
            Assert.AreEqual((0f, 0f), (Arcs().Front, Arcs().Left));
        }

        [Test]
        public void AHitInsideHasNoSide()
        {
            Push(FightFrames.Tank.With(Hull(80, 30)), FightFrames.Yard);
            Push(FightFrames.Tank.With(Hull(80, 30, inside: 20)));
            Assert.IsTrue(Arcs().Front > 0.5f && Arcs().Rear > 0.5f && Arcs().Left > 0.5f);
        }

        [Test]
        public void AnotherMatchOrAMendedPlateIsNoHit()
        {
            TacSimFightFrame Frame(string hull, string more = "{}") => TacSimFightFrame.Read(FightFrames.Tank.With(hull).With(more));
            Assert.IsFalse(TacSimFightHits.Between(Frame(Hull(80, 30)), Frame(Hull(10, 30), @"{ ""match"": 8 }")).IsHurt);
            Assert.IsFalse(TacSimFightHits.Between(Frame(Hull(10, 30)), Frame(Hull(80, 30))).IsHurt);
            Assert.IsFalse(TacSimFightHits.Between(null, Frame(Hull(80, 30))).IsHurt);
            CollectionAssert.AreEqual(new[] { "front", "rear" }, TacSimFightHits.Between(Frame(Hull(80, 30)), Frame(Hull(70, 20))).Sides);
        }

        // ---- The middle of the screen ------------------------------------------------------------------------

        [Test]
        public void OnlyTheHitMarkAndTheCrossStayInTheMiddle()
        {
            Crowd();
            var marks = Hud.TacticalBrackets;
            Assert.IsTrue(marks.StepsBack && marks.OnlyHits);
            marks.TriggerArenaHitmarker(ArenaHitmarkerKind.Hit);
            marks.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
            Assert.IsTrue(marks.IsHitmarkerVisible);
            Assert.IsFalse(marks.IsGunnerOpticsReticleVisible);
            marks.SyncBrackets(TacSimActiveStage.SimulatorArena, null, arenaOpticsZoomLevel: 1);
            Assert.IsTrue(marks.IsGunnerOpticsReticleVisible);
            var sight = Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == "ArenaGunnerOpticsReticle");
            Assert.IsFalse(sight.GetComponentsInChildren<UnityEngine.UI.Text>(false).Any(), "no words");
            Assert.AreEqual(4, sight.GetComponentsInChildren<UnityEngine.UI.Image>(false).Length);
            marks.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: true, arenaOpticsZoomLevel: 1);
            Assert.IsFalse(marks.IsGunnerOpticsReticleVisible);
            Push(JsonNode.Parse(@"{ ""seated"": false }"));
            Assert.IsFalse(marks.OnlyHits);
        }

        /// <summary>Amber is the quest's. Here a lost part is told by its strokes, and not by a color.</summary>
        [Test]
        public void TheMarkOfALostPartHasLongerStrokesAndNoAmber()
        {
            Crowd();
            (float Length, Color Ink) Of(ArenaHitmarkerKind kind)
            {
                Hud.TacticalBrackets.TriggerArenaHitmarker(kind);
                Hud.TacticalBrackets.StepCombatFeedbackForTests(0.01f);
                var stroke = Hud.GetComponentsInChildren<UnityEngine.UI.Image>(true).First(one => one.name == "HitTick_0");
                return (stroke.rectTransform.sizeDelta.x * stroke.rectTransform.sizeDelta.y, stroke.color);
            }
            var (hit, lost) = (Of(ArenaHitmarkerKind.Hit), Of(ArenaHitmarkerKind.SectionCrit));
            Assert.Greater(lost.Length, 1.5f * hit.Length);
            Assert.Greater(lost.Ink.b, 0.7f);
            Assert.AreEqual(1.0f, Of(ArenaHitmarkerKind.Kill).Ink.r);
        }

        [Test]
        public void FarThingsAreInKilometersAsOnTheMap()
        {
            Assert.AreEqual("440 m", TacSimFightWords.Distance(440.4f));
            Assert.AreEqual("1.1 km", TacSimFightWords.Distance(1_087f));
        }
    }
}
#endif
