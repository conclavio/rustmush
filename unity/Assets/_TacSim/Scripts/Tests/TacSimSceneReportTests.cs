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
    }
}
