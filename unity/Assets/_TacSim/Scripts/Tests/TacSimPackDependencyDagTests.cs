using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimPackDependencyDagTests
    {
        [Test]
        public void BuildDag_ComputesPublishOrderBlastRadiusAndSyncsDriftedPins()
        {
            var ws = new ContentWorkspaceChangeSet();
            var ammo = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.he_105"",""version"":1,""kind"":""rules_definition"",""requires"":[]},""entries"":{}}");
            var cannon = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.cannon_105"",""version"":2,""kind"":""rules_definition"",""requires"":[{""id"":""tacsim.pack.he_105"",""version"":1}]},""entries"":{}}");
            var tank = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.line_tank"",""version"":5,""kind"":""rules_definition"",""requires"":[{""id"":""tacsim.pack.cannon_105"",""version"":1},{""id"":""tacsim.pack.plants"",""version"":1}]},""entries"":{}}");

            ws.StageEdit("tacsim.pack.line_tank", "units/line_tank.json", tank, tank);
            ws.StageEdit("tacsim.pack.cannon_105", "weapons/cannon_105.json", cannon, cannon);
            ws.StageEdit("tacsim.pack.he_105", "ammunition/he_105.json", ammo, ammo);

            var catalog = new List<StudioPackSummary>
            {
                new StudioPackSummary { Id = "tacsim.pack.plants", RepoPath = "plants/plants.json", Version = 1 },
            };

            var dag = TacSimPackDependencyDagModel.BuildDag(ws.GetAllFiles(), catalog);
            Assert.AreEqual(0, dag.CyclePackIds.Count);
            Assert.AreEqual(0, dag.MissingCount);
            Assert.AreEqual(1, dag.DriftCount);
            CollectionAssert.AreEqual(
                new[] { "tacsim.pack.he_105", "tacsim.pack.cannon_105", "tacsim.pack.line_tank" },
                dag.PublishOrder);

            var ammoNode = dag.Nodes.Find(n => n.Id == "tacsim.pack.he_105");
            CollectionAssert.AreEqual(
                new[] { "tacsim.pack.cannon_105", "tacsim.pack.line_tank" },
                ammoNode.TransitiveBlastRadius);

            int touched = TacSimPackDependencyDagModel.SyncStagedRequiresVersions(ws, catalog, out int syncedPins);
            Assert.AreEqual(1, touched);
            Assert.AreEqual(1, syncedPins);

            var after = TacSimPackDependencyDagModel.BuildDag(ws.GetAllFiles(), catalog);
            Assert.AreEqual(0, after.DriftCount);
        }

        [Test]
        public void BuildDag_DetectsCircularDependencies()
        {
            var ws = new ContentWorkspaceChangeSet();
            var a = JsonNode.Parse(@"{""manifest"":{""id"":""pack.a"",""version"":1,""requires"":[{""id"":""pack.b"",""version"":1}]},""entries"":{}}");
            var b = JsonNode.Parse(@"{""manifest"":{""id"":""pack.b"",""version"":1,""requires"":[{""id"":""pack.a"",""version"":1}]},""entries"":{}}");
            ws.StageEdit("pack.a", "a.json", a, a);
            ws.StageEdit("pack.b", "b.json", b, b);

            var dag = TacSimPackDependencyDagModel.BuildDag(ws.GetAllFiles());
            CollectionAssert.AreEqual(new[] { "pack.a", "pack.b" }, dag.CyclePackIds);
            Assert.AreEqual(0, dag.PublishOrder.Count);
        }
    }
}
