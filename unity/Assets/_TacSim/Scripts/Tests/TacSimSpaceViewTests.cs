using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Character;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>What the player sees outside the ship on a passage (the playtest of 2026-12-25).</summary>
    [TestFixture]
    public sealed class TacSimSpaceViewTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("SpaceViewTests");

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private SpaceFlightController Stage()
        {
            var space = _root.AddComponent<SpaceFlightController>();
            space.BuildSpaceStage(null);
            return space;
        }

        private Transform Part(string name) => _root.GetComponentsInChildren<Transform>(true).Single(one => one.name == name);

        [Test]
        public void TheGlowOfTheSunFadesToNothingAtItsRim()
        {
            Stage();
            var glow = (Texture2D)Part("SolarCoronaHalo").GetComponent<MeshRenderer>().sharedMaterial.mainTexture;
            var px = glow.GetPixels32();
            int size = glow.width, middle = size / 2;
            byte At(int x) => px[middle * size + x].r;
            Assert.Greater(At(middle), 240);
            for (int x = middle; x < size - 1; x++) Assert.GreaterOrEqual(At(x), At(x + 1), "no edge inside the glow");
            Assert.LessOrEqual(At(size - 1), 1);
            Assert.AreEqual(0, px[0].r, "the corners of the square are not seen");
        }

        [Test]
        public void TheCameraStandsBehindTheShip_AndLooksForward()
        {
            var ship = new GameObject("Ship").transform;
            ship.SetParent(_root.transform, false);
            var rigGo = new GameObject("Rig", typeof(Camera));
            rigGo.transform.SetParent(_root.transform, false);
            var rig = rigGo.AddComponent<TacSimCameraRig>();
            rig.ControlledCamera = rigGo.GetComponent<Camera>();
            rig.LoadCameraPreferences();
            rig.OrbitalShipTarget = ship;
            rig.AmbientOrbitalDriftEnabled = true;
            const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var update = typeof(TacSimCameraRig).GetMethod("UpdateOrbitalChase", Hidden);
            for (int s = 0; s < 60; s++) update.Invoke(rig, new object[] { 1f });
            Assert.AreEqual(0f, typeof(TacSimCameraRig).GetField("_orbitalYawDeg", Hidden).GetValue(rig), "straight behind, a minute later too");
        }

        [Test]
        public void TheLaunchLooksBackAtTheStation_ThenForwardFromBehindTheShip()
        {
            const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var game = Launched();
            var rig = game.CameraRig;
            var station = game.SpaceStage.GetComponentsInChildren<Transform>(true).Single(one => one.name == "DepartureStationComplex");
            var update = typeof(TacSimCameraRig).GetMethod("UpdateOrbitalChase", Hidden);
            for (int tick = 0; tick <= 100; tick++)
            {
                update.Invoke(rig, new object[] { 0.1f });
                game.SpaceStage.StepDepartureAndCruise(0.1f);
                // The place of the camera by hand: the engine of the CI build turns no vector.
                float yaw = Yaw(rig) * Mathf.Deg2Rad, pitch = 16f * Mathf.Deg2Rad;
                Vector3 back = new Vector3(-Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), -Mathf.Cos(yaw) * Mathf.Cos(pitch));
                Vector3 eye = SpaceFlightController.OrbitalStageOrigin + back * rig.orbitalDistance + Vector3.up * 2.2f;
                if (tick <= 50) Assert.Less(Vector3.Angle(SpaceFlightController.OrbitalStageOrigin - eye, station.position - eye), 31f, $"the station is in the view at tick {tick}");
                Vector3 off = eye - (station.position + new Vector3(0f, 0f, -10f));
                float fromRim = new Vector2(new Vector2(off.x, off.y).magnitude - 26f, off.z).magnitude;
                Assert.Greater(fromRim, 15f, $"clear of the ring of the station at tick {tick}");
            }
            Assert.AreEqual(0f, Yaw(rig), "at rest behind the ship");
        }

        private static float Yaw(TacSimCameraRig rig) =>
            (float)typeof(TacSimCameraRig).GetField("_orbitalYawDeg", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(rig);

        [Test]
        public void TheShotOfTheLaunchEndsWhenThePlayerTurnsTheView_OrLeavesIt()
        {
            const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var rig = Launched().CameraRig;
            var update = typeof(TacSimCameraRig).GetMethod("UpdateOrbitalChase", Hidden);
            var turn = typeof(TacSimCameraRig).GetMethod("TurnOrbitalView", Hidden);
            turn.Invoke(rig, new object[] { 0f, 0f });
            update.Invoke(rig, new object[] { 7f });
            Assert.Greater(Yaw(rig), -179f, "a press without a move does not stop it");
            turn.Invoke(rig, new object[] { 5f, 0f });
            float theirs = Yaw(rig);
            update.Invoke(rig, new object[] { 9f });
            Assert.AreEqual(theirs, Yaw(rig));

            rig.StartLaunchLookBack();
            rig.SetMode(CameraRigMode.ShipBridgeHolo);
            rig.SetMode(CameraRigMode.OrbitalExterior);
            Assert.AreEqual(0f, Yaw(rig), "one who comes back looks forward");
        }

        private TacSimGameCoordinator Launched()
        {
            var game = _root.AddComponent<TacSimGameCoordinator>();
            // A rig of its own: the one of the main camera would stay outside for the tests that follow.
            var rigGo = new GameObject("Rig", typeof(Camera));
            rigGo.transform.SetParent(_root.transform, false);
            game.CameraRig = rigGo.AddComponent<TacSimCameraRig>();
            game.CameraRig.ControlledCamera = rigGo.GetComponent<Camera>();
            game.EnsureSubsystems();
            const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(TacSimGameCoordinator).GetField("_isAboardShip", Hidden).SetValue(game, true);
            typeof(TacSimGameCoordinator).GetField("_hullIsDocked", Hidden).SetValue(game, false);
            typeof(TacSimGameCoordinator).GetMethod("FollowShip", Hidden).Invoke(game, new object[] { true, true });
            Assert.IsTrue(game.SpaceStage.IsDepartureSequenceActive);
            return game;
        }

        [Test]
        public void TheLineAtTheHelmSaysWhenTheShipTurnsToBrake()
        {
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            var trade = new TacSimTradeAndShipState();
            hud.BindTradeState(trade);
            void At(int permille, int left) => trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""ship"": {
                ""hull_id"": ""#99"", ""hull_name"": ""Salt Moth"", ""docked"": false, ""berth_state"": ""under_way"",
                ""voyage"": { ""status"": ""under_way"", ""origin"": ""Ceres Freeport"", ""destination"": ""Stickney Yards"", ""leg"": 1, ""legs"": 1,
                    ""eta_ic_days"": ""5.9"", ""eta_real_seconds"": " + left + @", ""progress_permille"": " + permille + @" },
                ""stowage"": { ""tank_kg"": 38000, ""tank_limit_kg"": 80000 } } }"));
            string Line()
            {
                hud.UpdateVoyageTransitBar(trade, isOrbitalCamera: true, unscaledTimeS: trade.VoyageCapturedAtUnscaledTime);
                return System.Text.RegularExpressions.Regex.Replace(hud.HelmPrimarySummarySnapshot, "<[^>]*>", string.Empty);
            }

            hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
            At(100, 19440);
            Assert.AreEqual("ACCEL BURN (10%)  ·  Stickney Yards in 05:24:00  ·  turns to brake in 02:24:00", Line());
            var turn = _root.GetComponentsInChildren<Text>(true).Single(one => one.text == "turn and brake");
            Assert.IsTrue(turn.gameObject.activeSelf);
            At(720, 2880);
            Assert.AreEqual("BRAKING BURN (72%)  ·  Stickney Yards in 48:00", Line());
            Assert.IsFalse(turn.gameObject.activeSelf);
        }

        /// <summary>How large a part is to an eye at the ship.</summary>
        private static float SizeToTheEye(Transform part) => part.localScale.x / (part.position - SpaceFlightController.OrbitalStageOrigin).magnitude;

        [Test]
        public void TheStationShrinksAway_AndItsLightStaysUntilTheBodyIsGone()
        {
            var space = Stage();
            space.BeginStationDepartureSequence("Ceres Freeport", "Stickney Yards");
            space.StepDepartureAndCruise(11f);
            var station = Part("DepartureStationComplex");
            var body = Part("CeresGlobe");
            float last = SizeToTheEye(station);
            for (int s = 0; s < 140; s += 10)
            {
                space.SetOrbitalTransitCruise(true, "Stickney Yards", 0.001f);
                space.StepDepartureAndCruise(10f);
                Assert.IsTrue(space.DepartureStationVisible, $"{s} s");
                Assert.IsFalse(space.OriginStationLightVisible);
                Assert.Less(SizeToTheEye(station), last, $"{s} s");
                last = SizeToTheEye(station);
                Assert.Greater((station.position - body.position).magnitude, body.localScale.x * 0.5f + 30f * station.localScale.x, "it does not pass through the body");
            }
            space.StepDepartureAndCruise(20f);
            Assert.IsFalse(space.DepartureStationVisible);
            Assert.IsTrue(space.OriginStationLightVisible);
            Assert.AreEqual("CERES FREEPORT", Part("OriginStationLight").GetComponentInChildren<TMPro.TextMeshPro>(true).text);

            space.SetOrbitalTransitCruise(true, "Stickney Yards", 0.67f);
            Assert.IsTrue(space.OriginStationLightVisible);
            space.SetOrbitalTransitCruise(true, "Stickney Yards", 0.69f);
            Assert.IsFalse(space.OriginStationLightVisible, "the body is gone, and the light with it");
        }

        [Test]
        public void TheDustPassesOnlyDuringTheDeparture()
        {
            var space = Stage();
            space.BeginStationDepartureSequence("Ceres Freeport", "Stickney Yards");
            space.StepDepartureAndCruise(5f);
            Assert.Greater(space.ActiveTransitDustStreakCount, 0);
            Assert.IsTrue(Part("TransitDust_0").gameObject.activeSelf);
            space.StepDepartureAndCruise(6f);
            Assert.AreEqual(0, space.ActiveTransitDustStreakCount);
            Assert.IsFalse(Part("TransitDust_0").gameObject.activeSelf);
        }

        [Test]
        public void OneWhoComesDuringThePassageSeesTheLight_AndNoneAfterTheArrival()
        {
            var space = Stage();
            space.SetOrbitalTransitCruise(true, "Stickney Yards", 0.3f, "Ceres Freeport");
            Assert.IsFalse(space.DepartureStationVisible);
            Assert.IsTrue(space.OriginStationLightVisible);
            space.SetOrbitalTransitCruise(false, string.Empty, 0f);
            Assert.IsFalse(space.OriginStationLightVisible);
            space.SetOrbitalTransitCruise(true, "Ceres Freeport", 0.3f);
            Assert.IsFalse(space.OriginStationLightVisible, "no name of the passage before");
        }
    }
}
