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

        private SpaceFlightController Stage(TacSimAssetCatalog catalog = null)
        {
            var space = _root.AddComponent<SpaceFlightController>();
            space.BuildSpaceStage(catalog);
            return space;
        }

        /// <summary>The bought planets are not in the repository, so these stand in for them.</summary>
        private static TacSimAssetCatalog Planets()
        {
            var catalog = ScriptableObject.CreateInstance<TacSimAssetCatalog>();
            catalog.ceresSurfaceTex = new Texture2D(2, 2);
            catalog.marsSurfaceTex = new Texture2D(2, 2);
            catalog.moonSurfaceTex = new Texture2D(2, 2);
            return catalog;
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
            game.Hud.SetActivePortHint("ceres");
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

        private string Beacon() => Part("TransitDestinationBeacon").GetComponentInChildren<TMPro.TextMeshPro>(true).text;

        private static readonly string[] Sites = TacSimReference.SiteIds.ToArray();
        private static readonly string[] Ports = TacSimReference.MarketPortIds.ToArray();

        [TestCaseSource(nameof(Sites))]
        public void AMiningSiteHasNoStation(string site)
        {
            string name = TacSimReference.PortName(site);
            var space = Stage();
            foreach (float progress in new[] { 0.75f, 0.91f, 0.99f })
            {
                space.SetOrbitalTransitCruise(true, name, progress, "Ceres Freeport");
                space.StepDepartureAndCruise(0.1f);
                Assert.IsFalse(space.ApproachStationVisible, $"{progress}");
            }
            Assert.AreEqual($"FINAL APPROACH -> {name.ToUpperInvariant()} · PREPARING TO LAND (99%)", Beacon());
            space.SetOrbitalTransitCruise(false, string.Empty, 0f);

            bool told = false;
            space.OnStationClearedLineOfSight += _ => told = true;
            // Her room names the pad by its entry, when the feed has not told of the passage yet.
            space.BeginStationDepartureSequence($"{site}_port", "Ceres Freeport");
            Assert.AreEqual($"LIFTING FROM {name.ToUpperInvariant()} -> CERES FREEPORT", Beacon());
            for (int s = 0; s < 40; s++)
            {
                space.SetOrbitalTransitCruise(true, "Ceres Freeport", 0.02f, name);
                space.StepDepartureAndCruise(1f);
                Assert.IsFalse(space.DepartureStationVisible, $"{s} s");
                Assert.IsFalse(space.OriginStationLightVisible, "a light is what is left of a station");
            }
            Assert.IsFalse(space.IsDepartureSequenceActive);
            Assert.IsFalse(told, "she has cleared no station");
        }

        [TestCaseSource(nameof(Ports))]
        public void AStationGrowsOutOfAPoint_AndNeverJumps(string port)
        {
            string name = TacSimReference.PortName(port);
            var space = Stage();
            var station = Part("DestinationStationComplex");
            float last = 0f;
            for (int percent = 74; percent <= 100; percent++)
            {
                space.SetOrbitalTransitCruise(true, name, percent / 100f, "Ahuna Flank");
                space.StepDepartureAndCruise(0.1f);
                Assert.AreEqual(percent >= 75, space.ApproachStationVisible, $"{percent}%");
                if (percent < 75) continue;
                float now = SizeToTheEye(station);
                if (percent == 75) Assert.Less(now * 60f, 0.01f, "the whole of it is a point");
                else Assert.That(now / last, Is.InRange(1f, 1.5f), $"{percent}%");
                last = now;
                Assert.AreEqual(percent >= 90, space.IsDestinationApproachActive);
            }
            Assert.AreEqual(1f, station.localScale.x, 0.0001f);
            Assert.AreEqual($"FINAL APPROACH -> {name.ToUpperInvariant()} · PREPARING TO DOCK (100%)", Beacon());
            space.SetOrbitalTransitCruise(false, string.Empty, 0f);
            space.BeginStationDepartureSequence(name, "Ahuna Flank");
            Assert.IsTrue(space.DepartureStationVisible);
            Assert.AreEqual($"CLEARING {name.ToUpperInvariant()} -> AHUNA FLANK", Beacon());
        }

        [Test]
        public void APortThatTheLaneDoesNotHaveShowsNoStation_UntilTheFeedNamesIt()
        {
            var space = Stage();
            space.BeginStationDepartureSequence(null, null);
            Assert.IsFalse(space.DepartureStationVisible);
            space.SetOrbitalTransitCruise(true, "Stickney Yards", 0.01f, "Ceres Freeport");
            Assert.IsTrue(space.DepartureStationVisible);
        }

        [Test]
        public void EachBallHasTheSurfaceOfItsBodyFromTheFirstFrame()
        {
            var catalog = Planets();
            var space = Stage(catalog);
            Material Of(string ball) => Part(ball).GetComponent<MeshRenderer>().sharedMaterial;
            var surfaces = new[]
            {
                ("ceres", catalog.ceresSurfaceTex), ("stickney", catalog.marsSurfaceTex), ("isidis", catalog.marsSurfaceTex),
                ("luna", catalog.moonSurfaceTex), ("ahuna", catalog.ceresSurfaceTex), ("titan", null),
            };
            foreach (var (port, surface) in surfaces)
            {
                string name = TacSimReference.PortName(port), from = port == "ceres" ? "Stickney Yards" : "Ceres Freeport";
                space.SetOrbitalTransitCruise(true, name, 0.04f, from);
                var ahead = Of("DestinationBodyGlobe");
                Assert.AreSame(surface, ahead.GetTexture("_BaseMap"), port);
                space.SetOrbitalTransitCruise(true, name, 0.05f, from);
                Assert.AreSame(ahead, Of("DestinationBodyGlobe"), "each frame would make a new material");
                Assert.AreSame(port == "ceres" ? catalog.marsSurfaceTex : catalog.ceresSurfaceTex, Of("CeresGlobe").GetTexture("_BaseMap"));
                space.SetOrbitalTransitCruise(false, $"{port}_port", 0f);
                Assert.AreSame(surface, Of("CeresGlobe").GetTexture("_BaseMap"), "she is there now");
            }
        }

        [Test]
        public void AShipThatLeavesTheLaneKeepsTheBodyThatSheLeft()
        {
            var catalog = Planets();
            var space = Stage(catalog);
            space.SetOrbitalTransitCruise(true, "Stickney Yards", 0.07f, "Aitken Highport");
            space.SetOrbitalTransitCruise(false, string.Empty, 0f);
            Assert.AreSame(catalog.moonSurfaceTex, Part("CeresGlobe").GetComponent<MeshRenderer>().sharedMaterial.GetTexture("_BaseMap"));
        }

        [TestCase("ahuna_port", "Ceres Freeport")]
        [TestCase("Ceres Freeport", "Ahuna Flank")]
        public void TheCameraThatLooksBackSeesTheBody_AlsoOnATripOnOneBody(string from, string to)
        {
            var space = Stage();
            var behind = Part("CeresGlobe").GetComponent<MeshRenderer>();
            space.BeginStationDepartureSequence(from, to);
            for (int s = 0; s < 10; s++)
            {
                Assert.IsTrue(behind.enabled, $"{s} s");
                space.StepDepartureAndCruise(1f);
            }
            Assert.IsTrue(space.IsDepartureSequenceActive);
            space.StepDepartureAndCruise(1f);
            Assert.IsFalse(space.IsDepartureSequenceActive);
            Assert.IsFalse(behind.enabled, "now the ball ahead is the only one");
        }

        [Test]
        public void ATripOnOneBodyShowsTheBodyOnce()
        {
            var space = Stage();
            var behind = Part("CeresGlobe");
            var ahead = Part("DestinationBodyGlobe");
            space.SetOrbitalTransitCruise(true, "Ahuna Flank", 0f, "Ceres Freeport");
            Assert.IsFalse(behind.GetComponent<MeshRenderer>().enabled);
            Assert.IsTrue(behind.gameObject.activeSelf, "the light of the station goes by it");
            Assert.IsTrue(space.OriginStationLightVisible);
            Assert.AreEqual(700f, space.DestinationBodyStageOffset.z, 0.01f);
            Assert.AreEqual(110f, ahead.localScale.x, 0.01f);
            space.SetOrbitalTransitCruise(true, "Stickney Yards", 0f, "Ceres Freeport");
            Assert.IsTrue(behind.GetComponent<MeshRenderer>().enabled);
            Assert.AreEqual(1580f, space.DestinationBodyStageOffset.z, 0.01f);
            space.SetOrbitalTransitCruise(true, "Ahuna Flank", 0f, "Ceres Freeport");
            space.SetOrbitalTransitCruise(false, string.Empty, 0f);
            Assert.IsTrue(behind.GetComponent<MeshRenderer>().enabled, "at a berth it is there again");
        }

        private static MushRoomView Aboard(string unit, string place) => MushProtocol.ParseRoomView(JsonNode.Parse(@"{ ""id"": ""#201"", ""name"": ""Salt Moth"",
            ""ambient"": { ""tacsim"": { ""mode"": ""interior"", ""unit"": ""tacsim.unit." + unit + @""", ""room"": ""airlock"", ""hull_id"": ""#200"",
            ""hull_name"": ""Salt Moth"", " + place + " } } }"));

        [Test]
        public void TheLockIsSealedOnAPad_AndOpensAtABerth()
        {
            var ship = _root.AddComponent<ShipInteriorController>();
            ship.BuildInterior(null, "dray_p");
            WorldInteractable Lock() => Part("OuterAirlockDoor").GetComponent<WorldInteractable>();
            const string Pad = @"""docked"": true, ""settled_pad"": true, ""port"": ""ahuna_port""";
            ship.ApplyRoomView(Aboard("dray_p", Pad));
            Assert.AreEqual("Outer lock sealed", Lock().promptTitle);
            Assert.AreEqual("You are on the pad at Ahuna Flank. The crew stays aboard. Work the rig from the vehicle bay.", Lock().promptSubtitle);
            Assert.IsEmpty(Lock().commandOrKey);

            ship.ApplyRoomView(Aboard("dray_p", @"""docked"": true, ""settled_pad"": false, ""port"": ""ceres_port"""));
            StringAssert.StartsWith("Disembark Salt Moth", Lock().promptTitle);
            Assert.AreEqual("Step out into the Berth Gallery (+ship/leave)", Lock().promptSubtitle);
            Assert.AreEqual("+ship/leave", Lock().commandOrKey);
        }

        [Test]
        public void TheLockOfAShipWithNoBaySpeaksOfNoRig()
        {
            var ship = _root.AddComponent<ShipInteriorController>();
            ship.BuildInterior(null, "dray");
            ship.ApplyRoomView(Aboard("dray", @"""docked"": true, ""settled_pad"": true, ""port"": ""ahuna_port"""));
            Assert.AreEqual("You are on the pad at Ahuna Flank. The crew stays aboard.", Part("OuterAirlockDoor").GetComponent<WorldInteractable>().promptSubtitle);
        }

        [Test]
        public void TheWindowOfTheBridgeShowsTheBodyOfThePort_AndMakesItsMaterialOnce()
        {
            var catalog = Planets();
            var ship = _root.AddComponent<ShipInteriorController>();
            ship.BuildInterior(catalog, "dray");
            Material Planet() => Part("BridgeVistaPrimaryBody").GetComponent<MeshRenderer>().sharedMaterial;
            ship.ApplyVistaPortTheme("ahuna_port");
            var ceres = Planet();
            Assert.AreSame(catalog.ceresSurfaceTex, ceres.GetTexture("_BaseMap"));
            ship.ApplyVistaPortTheme("Ceres Freeport");
            Assert.AreSame(ceres, Planet(), "the same body");
            ship.ApplyVistaPortTheme("isidis_port");
            Assert.AreSame(catalog.marsSurfaceTex, Planet().GetTexture("_BaseMap"));
            ship.ApplyVistaPortTheme("titan_port");
            Assert.IsNull(Planet().GetTexture("_BaseMap"), "there is no picture of Titan, and it is not Ceres");
        }
    }
}
