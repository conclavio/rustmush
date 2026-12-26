using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>Faults of the 3D scenes that players reported, from docs/design/53a, by their B number.</summary>
    [TestFixture]
    public sealed class TacSimSceneReportTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("SceneReportTests");

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private Transform Part(string name) =>
            _root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        // B-563
        [TestCase("neighborhood.ceres_freeport", 4)]
        [TestCase("neighborhood.aitken_highport", 4)]
        [TestCase("neighborhood.ligeia_terminal", 3)]
        [TestCase("neighborhood.stickney_yards", 2)]
        [TestCase("neighborhood.voltaire_anchorage", 2)]
        public void TheBeamsAndWallsOfARoomEndInsideTheSlabOfTheFloorAbove(string packId, int roomsBelowAFloor)
        {
            var station = _root.AddComponent<StationWorldController>();
            station.BuildStation(null, packId);
            int below = 0;
            foreach (var room in station.Pack.Rooms.Values)
            {
                float floor = station.Pack.GetFloorElevationY(room.FloorIndex);
                float height = station.Pack.GetFloorHeight(room.FloorIndex);
                bool covered = station.Pack.Rooms.Values.Any(o => o.FloorIndex == room.FloorIndex + 1 &&
                    o.MinX < room.MaxX && o.MaxX > room.MinX && o.MinY < room.MaxY && o.MaxY > room.MinY);
                if (covered) below++;

                float top = floor + height - (covered ? 0.05f : 0f);
                var parts = Part(room.EntryId).Cast<Transform>()
                    .Where(t => t.name.StartsWith("CeilingRim_") || t.name.StartsWith("Wall_")).ToList();
                Assert.That(parts.Count, Is.GreaterThan(2), room.EntryId);
                foreach (var part in parts)
                    Assert.AreEqual(top, part.position.y + part.localScale.y * 0.5f, 0.001f, $"{room.EntryId} {part.name}");
            }
            Assert.AreEqual(roomsBelowAFloor, below);
        }

        // B-570
        [Test]
        public void TheYardObservationGalleryShowsMarsThroughTwoWindowsAndLabelsTheView()
        {
            var mars = new Texture2D(2, 2);
            var catalog = ScriptableObject.CreateInstance<TacSimAssetCatalog>();
            catalog.marsSurfaceTex = mars;
            try
            {
                var station = _root.AddComponent<StationWorldController>();
                station.BuildStation(catalog, "neighborhood.stickney_yards");
                const string gallery = "room.p12_observation";
                float deck = station.Pack.GetFloorElevationY(1), height = station.Pack.GetFloorHeight(1);
                Vector3 At(float x, float y, float up) => station.AtlasToUnity(x, deck + up, y);
                List<Transform> Named(string start) => Part(gallery).GetComponentsInChildren<Transform>(true)
                    .Where(p => p.name.StartsWith(start)).ToList();

                // Glass from the floor to the ceiling where the pack says so, and rock only beside it.
                var glass = Named("Armourglass_Viewport");
                CollectionAssert.AreEquivalent(new[] { At(183f, 180f, 0f).x, At(194f, 180f, 0f).x }, glass.Select(g => g.position.x));
                foreach (var g in glass)
                {
                    Assert.AreEqual(At(0f, 180f, 0f).z, g.position.z, 0.001f);
                    Assert.AreEqual(height, g.localScale.y, 0.001f);
                    Assert.AreEqual(10f, g.localScale.x, 0.001f);
                    Assert.IsNotNull(g.GetComponent<Collider>(), "nobody walks through the glass");
                    Assert.IsFalse(Named("Wall_H").Any(p => Mathf.Abs(p.position.z - g.position.z) < 0.1f &&
                        Mathf.Abs(p.position.x - g.position.x) < (p.localScale.x + g.localScale.x) * 0.5f - 0.01f), "no wall in the window");
                }
                Assert.IsTrue(Named("Sign_").All(p => p.position.z < At(0f, 160f, 0f).z), "the name of the room does not hang before the view");

                // Outside: one planet with the texture of the bridge, 42 degrees wide, before the stars and behind the cradles.
                var planet = Named("WindowViewPlanet").Single();
                Vector3 eye = At(188.5f, 167.5f, 1.7f);
                float degrees = 2f * Mathf.Asin(planet.localScale.x * 0.5f / Vector3.Distance(eye, planet.position)) * Mathf.Rad2Deg;
                Assert.That(degrees, Is.InRange(38f, 46f));
                StringAssert.StartsWith("TacSim_Tex_BridgeVistaTex_", planet.GetComponent<MeshRenderer>().sharedMaterial.name, "the surface that the bridge shows");
                Assert.IsNull(planet.GetComponent<Collider>());
                Assert.AreEqual(4, Named("CradleKeel_").Count);
                Assert.IsTrue(Named("CradleKeel_").All(p => p.position.z < planet.position.z - 75f && p.position.z > At(0f, 185f, 0f).z));
                Assert.IsTrue(Named("Star_").All(p => p.position.z > planet.position.z + 75f));

                // Every detail of the room is a label at the glass that can be looked at. No console stands there.
                var labels = Named("Plaque_");
                CollectionAssert.AreEquivalent(new[] { "look Guard pad", "look Mars", "look drydocks", "look refinery" },
                    labels.Select(p => p.GetComponent<WorldInteractable>().commandOrKey));
                foreach (var label in labels)
                {
                    Assert.IsTrue(label.GetComponent<BoxCollider>().isTrigger);
                    Assert.AreEqual(1, label.childCount, "the words alone");
                    Assert.That(At(0f, 180f, 0f).z - label.position.z, Is.InRange(0.2f, 0.9f));
                    Assert.IsTrue(glass.Any(g => Mathf.Abs(g.position.x - label.position.x) < 5f));
                }
            }
            finally
            {
                Object.DestroyImmediate(catalog);
                Object.DestroyImmediate(mars);
            }
        }

        [Test]
        public void AWindowInAnyWallOfAnyPortHasAViewAndTheBerthGalleryKeepsItsOwn()
        {
            string Port(string window) => @"{ ""manifest"": { ""id"": ""neighborhood.window_test"", ""version"": 1 }, ""entries"": {
                ""structure.s"": { ""kind"": ""structure"", ""def"": { ""floors"": [ { ""index"": 0, ""height_m"": 4, ""z_offset_m"": 0 } ] } },
                ""room.a_berth_gallery"": { ""kind"": ""room"", ""def"": { ""name"": ""Berths"", ""footprint"": { ""rect"": [[0, 0], [40, 10]] },
                    ""surface"": { ""floor"": [""structure.s"", 0] }, ""details"": { ""ports"": ""Glass."" } } },
                ""room.b"": { ""kind"": ""room"", ""def"": { ""name"": ""Office"", ""footprint"": { ""rect"": [[0, 10], [20, 30]] },
                    ""surface"": { ""floor"": [""structure.s"", 0] }, ""details"": { ""far lamps"": ""Six of them."" } } }" + window + " } }";
            string withWindow = Port(@", ""feature.w"": { ""kind"": ""feature"", ""def"": { ""feature_kind"": ""window"", ""polyline"": [[0, 12], [0, 20]],
                ""room"": ""room.b"", ""surface"": { ""floor"": [""structure.s"", 0] }, ""z_range"": [1, 3] } }");
            try
            {
                var station = _root.AddComponent<StationWorldController>();
                TacSimContentLoader.RegisterDynamicPack("neighborhood.window_test", Port(""));
                station.BuildStation(null, "neighborhood.window_test");
                Assert.IsNull(Part("WindowView"));
                TacSimContentLoader.RegisterDynamicPack("neighborhood.window_test", withWindow);
                Assert.IsTrue(station.RebuildStationIfContentChanged(null, "neighborhood.window_test"), "a new window builds the station again");

                Transform In(string room, string name) => Part(room).GetComponentsInChildren<Transform>(true).Single(p => p.name == name);
                Transform glass = In("room.b", "Armourglass_Viewport");
                Assert.AreEqual(station.AtlasToUnity(0f, 2f, 16f), glass.position);
                Assert.AreEqual(new Vector3(0.08f, 2f, 8f), glass.localScale);
                Assert.AreEqual(1f, In("room.b", "ViewportSill").localScale.y, 0.001f);
                Assert.AreEqual(1f, In("room.b", "ViewportLintel").localScale.y, 0.001f);
                Assert.Less(In("room.b", "WindowViewPlanet").position.x, station.AtlasToUnity(-100f, 0f, 0f).x);

                glass = In("room.a_berth_gallery", "Armourglass_Viewport");
                Assert.AreEqual(new Vector3(40f, 3.45f, 0.08f), glass.localScale);
                Assert.AreEqual(0.55f, In("room.a_berth_gallery", "ViewportSill").localScale.y, 0.001f);
                Assert.Greater(In("room.a_berth_gallery", "Plaque_ports").childCount, 1, "the console stays");
            }
            finally
            {
                TacSimContentLoader.ClearDynamicPacks();
            }
        }

        // Playtest 32: the server tells the real throttle, and a frame comes every five seconds of a passage.
        [Test]
        public void AFrameOnAPassageLeavesTheFlameAndTheShipToThePhaseOfTheBurn()
        {
            var space = _root.AddComponent<SpaceFlightController>();
            space.BuildSpaceStage(null);
            Transform plume = Part("FusionDrivePlume");
            float LengthAfterAFrame(float progress)
            {
                space.SetOrbitalTransitCruise(true, "Stickney Yards", progress);
                space.StepDepartureAndCruise(0.05f);
                Vector3 size = plume.localScale;
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""ship"": { ""yaw_deg"": 65 }, ""yaw_deg"": 65, ""speed_mps"": 4000000, ""thrust_permille"": 1000 }"));
                Assert.AreEqual(1000f, space.ThrottlePermille);
                Assert.AreEqual(size, plume.localScale, "the frame does not set the full size again");
                Assert.AreEqual(0f, Quaternion.Angle(space.PlayerShipTransform.rotation, Quaternion.Euler(0f, space.CurrentOrbitalShipYawDeg, 0f)), 0.1f);
                space.StepDepartureAndCruise(0.05f);
                Assert.IsTrue(plume.gameObject.activeSelf);
                return plume.localScale.y;
            }

            float accel = LengthAfterAFrame(0.25f), turn = LengthAfterAFrame(0.5f), brake = LengthAfterAFrame(0.75f);
            Assert.Less(turn, accel * 0.8f, "she turns end for end on a small flame");
            Assert.Less(turn, brake * 0.8f);
        }

        // B-567
        [Test]
        public void TheDriveFlameIsAConeThatFadesToBlackAtItsTip()
        {
            var space = _root.AddComponent<SpaceFlightController>();
            space.BuildSpaceStage(null);
            Transform plume = Part("FusionDrivePlume");
            Mesh cone = plume.GetComponent<MeshFilter>().sharedMesh;

            float Radius(Vector3 v) => new Vector2(v.x, v.z).magnitude;
            Assert.IsTrue(cone.vertices.Zip(cone.uv, (v, uv) => (v, uv)).All(p =>
                p.uv.y == 0f ? p.v.y == 0f && Radius(p.v) > 0.5f : p.uv.y == 1f && p.v.y == -2f && Radius(p.v) == 0f),
                "wide at the nozzles, where v is 0, and a point at the tip, where v is 1");
            for (int t = 0; t < cone.triangles.Length; t += 3)
            {
                Vector3 a = cone.vertices[cone.triangles[t]], b = cone.vertices[cone.triangles[t + 1]], c = cone.vertices[cone.triangles[t + 2]];
                Vector3 face = Vector3.Cross(b - a, c - a), mid = (a + b) * 0.5f;
                Assert.Greater(face.x * mid.x + face.z * mid.z, 0f, "each side faces outward, or the shader culls it");
            }

            Material mat = plume.GetComponent<MeshRenderer>().sharedMaterial;
            Assert.AreEqual("Universal Render Pipeline/Unlit", mat.shader.name);
            var fade = (Texture2D)mat.mainTexture;
            Color32[] ramp = fade.GetPixels32();
            Assert.AreEqual(TextureWrapMode.Clamp, fade.wrapMode, "a repeat would light the tip");
            Assert.AreEqual(255, ramp[0].b);
            Assert.AreEqual(0, ramp[ramp.Length - 1].r + ramp[ramp.Length - 1].g + ramp[ramp.Length - 1].b);
            for (int i = 1; i < ramp.Length; i++) Assert.Less(ramp[i].b, ramp[i - 1].b);
        }

        // B-572: the front of this console is its side, so its long axis is z.
        [Test]
        public void TheConsolesOfTheShipAndThePowerUnitsShowTheirFaces()
        {
            var catalog = ScriptableObject.CreateInstance<TacSimAssetCatalog>();
            var console = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                console.GetComponent<MeshRenderer>().bounds = new Bounds(Vector3.zero, new Vector3(1f, 1f, 2f));
                catalog.stationConsoleProp = console;
                catalog.stationPowerConsoleProp = console;
                T Under<T>() where T : Component, new()
                {
                    var go = new GameObject(typeof(T).Name);
                    go.transform.SetParent(_root.transform, false);
                    return go.AddComponent<T>();
                }
                Under<ShipInteriorController>().BuildInterior(catalog);
                Under<StationWorldController>().BuildStation(catalog, "neighborhood.ceres_freeport");

                void LooksAlong(string name, float yaw) => Assert.AreEqual(0f,
                    Quaternion.Angle(Quaternion.Euler(0f, yaw - 90f, 0f), Part(name).rotation), 0.1f, name);
                LooksAlong("HelmFlightDesk", 180f);
                LooksAlong("OpsSensorDesk", 190f);
                LooksAlong("ReactorControlBus_P", 90f);
                LooksAlong("ReactorControlBus_S", -90f);
                LooksAlong("WallPowerUnit", 180f);
            }
            finally
            {
                Object.DestroyImmediate(console);
                Object.DestroyImmediate(catalog);
            }
        }

        // B-573
        [Test]
        public void ARouteFromAMoonStartsAtItsPlanetAndIsDrawnOnce()
        {
            const string leg = @"[{""from"":""phobos"",""to"":""ceres""}]";
            string Body(string id, double x, string more) =>
                $@"{{""id"":""{id}"",""r_au"":{x},""x_au"":{x},""y_au"":0,""z_au"":0{more}}}";
            string Route(string port, string body, string legs) =>
                $@"{{""to"":""{port}"",""venue"":""{port}"",""body"":""{body}"",""legs"":{legs}}}";
            string json = @"{""vantage"":{""port"":""Stickney Yards"",""body"":""phobos""},""scale"":{""kind"":""log"",""au_max"":10,""r0_au"":0.3},""bodies"":["
                + string.Join(",", Body("mars", 1.5, ""), Body("phobos", 1.5, @",""parent"":""mars"",""here"":true"), Body("ceres", -2.7, ""))
                + @"],""routes"":[" + string.Join(",", Route("freeport", "ceres", leg), Route("occator", "ceres", leg),
                    Route("deimos", "mars", @"[{""from"":""phobos"",""to"":""mars""}]")) + "]}";
            var chart = TacSimSolarChartFrame.FromJson(JsonNode.Parse(json));

            var ship = _root.AddComponent<ShipInteriorController>();
            ship.BuildInterior(null);
            ship.ApplySolarChartFrame(chart);

            List<Transform> beams = _root.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("HoloRoute_")).ToList();
            Assert.AreEqual(1, beams.Count, "one line, from Mars to Ceres");
            Vector3 mars = chart.ProjectBodyToBridgeHoloTank(chart.FindBody("mars"), 0.68f, 0.28f);
            Vector3 ceres = chart.ProjectBodyToBridgeHoloTank(chart.FindBody("ceres"), 0.68f, 0.28f);
            Assert.AreEqual(0f, ((mars + ceres) * 0.5f - beams[0].localPosition).magnitude, 0.001f);
            Assert.AreEqual((ceres - mars).magnitude, beams[0].localScale.z, 0.001f);

            // Under way from the moon, the arc starts at the planet too.
            ship.ApplyVoyageTransitToHolotank(true, "stickney", "freeport", 0.5f);
            Vector3 first = Part("HoloTransitArcSeg_0").localPosition;
            Assert.Less((first - mars).magnitude, (first - ceres).magnitude);
            Assert.Less((first - mars).magnitude, 0.2f);
        }
    }
}
