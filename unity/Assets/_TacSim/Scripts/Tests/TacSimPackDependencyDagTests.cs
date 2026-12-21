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

        [Test]
        public void BuildDag_DetectsSelfCycleDuplicateRequiresLayerAndRepairsBoth()
        {
            var ws = new ContentWorkspaceChangeSet();
            var basePack = JsonNode.Parse(@"{""manifest"":{""id"":""pack.base"",""version"":2,""requires"":[]},""entries"":{}}");
            var selfPack = JsonNode.Parse(@"{""manifest"":{""id"":""pack.self"",""version"":1,""requires"":[{""id"":""pack.self"",""version"":1},{""id"":""pack.base"",""version"":1},{""id"":""pack.base"",""version"":2}]},""entries"":{}}");
            ws.StageEdit("pack.base", "base.json", basePack, basePack);
            ws.StageEdit("pack.self", "self.json", selfPack, selfPack);

            var dag = TacSimPackDependencyDagModel.BuildDag(ws.GetAllFiles());
            Assert.AreEqual(1, dag.SelfCycleCount);
            Assert.AreEqual(1, dag.DuplicateRequiresCount);
            CollectionAssert.AreEqual(new[] { "pack.self" }, dag.CyclePackIds);
            CollectionAssert.AreEqual(new[] { "pack.base" }, dag.PublishOrder);
            Assert.IsTrue(dag.Nodes.Find(n => n.Id == "pack.self").InCycle);
            Assert.IsTrue(dag.Edges.Exists(e => e.Status == DependencyEdgeStatus.SelfCycle));

            int touched = TacSimPackDependencyDagModel.SyncStagedRequiresVersions(ws, null, out int syncedPins);
            Assert.AreEqual(1, touched);
            Assert.GreaterOrEqual(syncedPins, 2);

            var clean = TacSimPackDependencyDagModel.BuildDag(ws.GetAllFiles());
            Assert.AreEqual(0, clean.SelfCycleCount);
            Assert.AreEqual(0, clean.DuplicateRequiresCount);
            Assert.AreEqual(0, clean.DriftCount);
            Assert.AreEqual(0, clean.CyclePackIds.Count);
            CollectionAssert.AreEqual(new[] { "pack.base", "pack.self" }, clean.PublishOrder);
            Assert.AreEqual(0, clean.Nodes.Find(n => n.Id == "pack.base").Layer);
            Assert.AreEqual(1, clean.Nodes.Find(n => n.Id == "pack.self").Layer);

            // Downstream pack blocked by an upstream cycle is excluded from publishOrder without false inCycle blame
            var wsCycle = new ContentWorkspaceChangeSet();
            var pa = JsonNode.Parse(@"{""manifest"":{""id"":""pack.a"",""version"":1,""requires"":[{""id"":""pack.b"",""version"":1}]},""entries"":{}}");
            var pb = JsonNode.Parse(@"{""manifest"":{""id"":""pack.b"",""version"":1,""requires"":[{""id"":""pack.a"",""version"":1}]},""entries"":{}}");
            var pc = JsonNode.Parse(@"{""manifest"":{""id"":""pack.c"",""version"":1,""requires"":[{""id"":""pack.a"",""version"":1}]},""entries"":{}}");
            var pSelf = JsonNode.Parse(@"{""manifest"":{""id"":""pack.solo_self"",""version"":1,""requires"":[{""id"":""pack.solo_self"",""version"":1}]},""entries"":{}}");
            wsCycle.StageEdit("pack.a", "a.json", pa, pa);
            wsCycle.StageEdit("pack.b", "b.json", pb, pb);
            wsCycle.StageEdit("pack.c", "c.json", pc, pc);
            wsCycle.StageEdit("pack.solo_self", "s.json", pSelf, pSelf);
            var cycDag = TacSimPackDependencyDagModel.BuildDag(wsCycle.GetAllFiles());
            CollectionAssert.AreEqual(new[] { "pack.a", "pack.b", "pack.solo_self" }, cycDag.CyclePackIds);
            Assert.IsFalse(cycDag.Nodes.Find(n => n.Id == "pack.c").InCycle);
            Assert.AreEqual(0, cycDag.Nodes.Find(n => n.Id == "pack.solo_self").Layer);
        }

        [Test]
        public void InspectNodeImpactAndFormatDagSummary_ComputeTransitiveSetsAndModalParity()
        {
            var modalGo = new UnityEngine.GameObject("DagImpactModalTest");
            try
            {
                var modal = modalGo.AddComponent<TacSimContentStudioModal>();
                var ammo = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.he_105"",""version"":1,""requires"":[]},""entries"":{}}");
                var cannon = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.cannon_105"",""version"":2,""requires"":[{""id"":""tacsim.pack.he_105"",""version"":1}]},""entries"":{}}");
                var tank = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.line_tank"",""version"":5,""requires"":[{""id"":""tacsim.pack.cannon_105"",""version"":1}]},""entries"":{}}");

                modal.Workspace.StageEdit("tacsim.pack.he_105", "ammunition/he_105.json", ammo, ammo);
                modal.Workspace.StageEdit("tacsim.pack.cannon_105", "weapons/cannon_105.json", cannon, cannon);
                modal.Workspace.StageEdit("tacsim.pack.line_tank", "units/line_tank.json", tank, tank);

                var impact = modal.InspectWorkspacePackImpact("tacsim.pack.cannon_105");
                Assert.IsNotNull(impact);
                CollectionAssert.AreEqual(new[] { "tacsim.pack.he_105" }, impact.TransitiveUpstream);
                CollectionAssert.AreEqual(new[] { "tacsim.pack.line_tank" }, impact.TransitiveDownstream);
                CollectionAssert.AreEqual(
                    new[] { "tacsim.pack.cannon_105", "tacsim.pack.he_105", "tacsim.pack.line_tank" },
                    impact.HighlightedNodeIds);
                Assert.AreEqual(1, impact.OutgoingEdges.Count);
                Assert.AreEqual(1, impact.IncomingEdges.Count);
                Assert.IsNull(modal.InspectWorkspacePackImpact("missing.pack"));

                string summary = modal.ExportWorkspaceDagSummary();
                Assert.That(summary, Does.Contain("Pack Dependency Graph (3 packs, 2 requires)"));
                Assert.That(summary, Does.Contain("Safe publish order"));
                Assert.That(summary, Does.Contain("Flagged Dependency Pins"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(modalGo);
            }
        }

        [Test]
        public void Modal_ReleaseWavePlannerAndCycleBreaker_WorksEndToEnd()
        {
            var modalGo = new UnityEngine.GameObject("DagWaveHealModalTest");
            try
            {
                var modal = modalGo.AddComponent<TacSimContentStudioModal>();
                var alpha = JsonNode.Parse(@"{""manifest"":{""id"":""pack.alpha"",""version"":2,""requires"":[]},""entries"":{}}");
                var beta = JsonNode.Parse(@"{""manifest"":{""id"":""pack.beta"",""version"":1,""requires"":[{""id"":""pack.gamma"",""version"":1},{""id"":""pack.alpha"",""version"":1}]},""entries"":{}}");
                var gamma = JsonNode.Parse(@"{""manifest"":{""id"":""pack.gamma"",""version"":1,""requires"":[{""id"":""pack.beta"",""version"":1},{""id"":""pack.alpha"",""version"":2}]},""entries"":{}}");

                modal.Workspace.StageEdit("pack.alpha", "packs/alpha.json", alpha, alpha);
                modal.Workspace.StageEdit("pack.beta", "packs/beta.json", beta, beta);
                modal.Workspace.StageEdit("pack.gamma", "packs/gamma.json", gamma, gamma);

                var before = modal.PlanWorkspaceReleaseWaves();
                Assert.AreEqual(1, before.DiamondConflicts.Count);
                Assert.AreEqual(1, before.CycleBackEdges.Count);
                Assert.AreEqual(2, before.BlockedPackIds.Count);
                Assert.IsTrue(before.NeedsHealing);

                string checklist = modal.ExportWorkspaceReleaseChecklist();
                Assert.That(checklist, Does.Contain("Staged Release Wave Plan"));
                Assert.That(checklist, Does.Contain("Diamond Version Conflicts"));
                Assert.That(checklist, Does.Contain("Cycle Back-Edges to Break"));

                int touched = modal.HealWorkspaceReleaseGraph(out var healRes, true);
                Assert.GreaterOrEqual(touched, 2);
                Assert.IsTrue(healRes.Healed);
                Assert.AreEqual(1, healRes.CyclesBroken);
                Assert.AreEqual(1, healRes.PinsSynced);
                Assert.AreEqual(100, healRes.ScoreAfter);
                Assert.That(modal.StatusMessage, Does.Contain("Healed release graph"));

                Assert.IsNotNull(modal.LastPackReleaseWavePlan);
                Assert.AreEqual(0, modal.LastPackReleaseWavePlan.BlockedPackIds.Count);
                Assert.AreEqual(0, modal.LastPackReleaseWavePlan.DiamondConflicts.Count);
                Assert.AreEqual(0, modal.LastPackReleaseWavePlan.CycleBackEdges.Count);
                Assert.AreEqual(100, modal.LastPackReleaseWavePlan.ReleaseReadinessScore);
                Assert.AreEqual("A", modal.LastPackReleaseWavePlan.ReleaseReadinessGrade);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(modalGo);
            }
        }

        [Test]
        public void WorkspaceBlastRadius_ScoresLatchedCascadesAndFormatsMarkdownMatrix()
        {
            var files = new List<StagedContentFile>
            {
                new StagedContentFile
                {
                    Id = "pack.core",
                    RepoPath = "core.json",
                    LatchedVersion = 2,
                    CurrentDoc = JsonNode.Parse(@"{""manifest"":{""id"":""pack.core"",""version"":3,""requires"":[]},""entries"":{}}"),
                },
                new StagedContentFile
                {
                    Id = "pack.mid",
                    RepoPath = "mid.json",
                    LatchedVersion = 1,
                    CurrentDoc = JsonNode.Parse(@"{""manifest"":{""id"":""pack.mid"",""version"":2,""requires"":[{""id"":""pack.core"",""version"":2}]},""entries"":{}}"),
                },
                new StagedContentFile
                {
                    Id = "pack.leaf",
                    RepoPath = "leaf.json",
                    CurrentDoc = JsonNode.Parse(@"{""manifest"":{""id"":""pack.leaf"",""version"":1,""requires"":[{""id"":""pack.mid"",""version"":2}]},""entries"":{}}"),
                },
            };
            var catalog = new List<StudioPackSummary>
            {
                new StudioPackSummary { Id = "pack.core", RepoPath = "core.json", Version = 2, LatchedVersion = 2 },
                new StudioPackSummary { Id = "pack.mid", RepoPath = "mid.json", Version = 1, LatchedVersion = 1 },
            };

            var rep = TacSimPackDependencyDagModel.AnalyzeWorkspaceBlastRadius(files, catalog);
            Assert.AreEqual("systemic", rep.OverallRiskTier);
            Assert.AreEqual("pack.core", rep.HighestRiskPackId);
            Assert.AreEqual(2, rep.MaxCascadeDepth);
            Assert.AreEqual(2, rep.LatchedImpactedCount);
            Assert.AreEqual(1, rep.Rows[0].DriftedIncomingCount);
            Assert.That(rep.MarkdownMatrix, Does.Contain("### Pack Blast-Radius Impact Matrix"));

            var empty = TacSimPackDependencyDagModel.AnalyzeWorkspaceBlastRadius(new List<StagedContentFile>(), null);
            Assert.AreEqual(0, empty.OverallRiskScore);
            Assert.AreEqual("isolated", empty.OverallRiskTier);
        }
    }
}
