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
