using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWorldgenBuilderTests
    {
        [Test]
        public void ParsesProposalStatusDetailQuestionsAndFindings()
        {
            var state = new TacSimWorldgenBuilderState();
            Assert.IsTrue(state.IngestOutput(
                "2 proposal(s):\n" +
                "  14 — needs answers — a cantina (Dim dockside noodle bar)\n" +
                "  11 — ready — a shop (Tool crib near Bay 4)"));
            Assert.AreEqual(2, state.Snapshot.Proposals.Count);
            Assert.AreEqual("14", state.Snapshot.Proposals[0].Id);
            Assert.AreEqual("needs answers", state.Snapshot.Proposals[0].Status);

            Assert.IsTrue(state.IngestOutput(
                "Proposal 14 — ready — by Nick — $0.12 over 2 call(s) (gemini)\n" +
                "  request 7: a cantina — Dim dockside noodle bar\n" +
                "  pack site.noodle@1 (site): 2 room, 1 npc\n" +
                "  findings (0 blocking):\n" +
                "    warn: narrow exit\n" +
                "  questions:\n" +
                "    1. What is the house special? — (unanswered)\n" +
                "    2. Is smoking allowed? — No\n" +
                "  next: +build/go 14"));

            Assert.IsNotNull(state.Snapshot.Selected);
            Assert.AreEqual("14", state.Snapshot.Selected.Id);
            Assert.AreEqual("ready", state.Snapshot.Selected.Status);
            Assert.AreEqual(2, state.Snapshot.Selected.Questions.Count);
            Assert.IsTrue(state.Snapshot.Selected.Questions[0].IsUnanswered);
            Assert.IsFalse(state.Snapshot.Selected.Questions[1].IsUnanswered);
            Assert.AreEqual(1, state.Snapshot.Selected.Findings.Count);
        }

        [Test]
        public void BuildsSafeCommandsAndRespectsSilentAllowlist()
        {
            Assert.AreEqual("+build/place cantina=Warm ramen stall", TacSimWorldgenBuilderState.BuildPlaceCommand("cantina", null, "Warm\nramen stall"));
            Assert.AreEqual("+build/place shop Ceres=Parts shop", TacSimWorldgenBuilderState.BuildPlaceCommand("shop", "Ceres=", "Parts shop"));
            Assert.AreEqual("+build/show 14", TacSimWorldgenBuilderState.BuildShowCommand("#14"));
            Assert.AreEqual("+build/answer 14/1=Spicy miso", TacSimWorldgenBuilderState.BuildAnswerCommand("14", 1, "Spicy miso"));
            Assert.AreEqual("+build/feedback 14=Add a back alley", TacSimWorldgenBuilderState.BuildFeedbackCommand("14", "Add a back alley"));
            Assert.AreEqual("+build/go 14", TacSimWorldgenBuilderState.BuildGoCommand("14"));
            Assert.AreEqual("+build/withdraw 14", TacSimWorldgenBuilderState.BuildWithdrawCommand("14"));
            Assert.IsNull(TacSimWorldgenBuilderState.BuildAnswerCommand("14", 0, "bad"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+build"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+build/status"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+build/show 14"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+build/place shop=Hi"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+build/go 14"));
        }

        [Test]
        public void SceneIntelModalTab7RendersSiteBuilder()
        {
            var host = new GameObject("WaveWModalHost");
            try
            {
                var modal = host.AddComponent<TacSimSceneAndIntelModal>();
                var sent = new List<string>();
                modal.OnCommandRequested += cmd => sent.Add(cmd);
                modal.BuildUi(host.transform, null);
                modal.SetOpen(true);
                modal.SelectTab(SceneIntelTab.SiteBuilder);

                modal.IngestServerOutput(
                    "Proposal 14 — ready — by Nick — $0.10 over 1 call(s)\n" +
                    "  request 7: a cantina — Dockside noodle bar",
                    null);
                Assert.IsTrue(modal.BuildDetailSnapshot.Contains("Proposal #14"));

                sent.Clear();
                Assert.IsTrue(modal.TriggerBuildGoForTests());
                Assert.AreEqual("+build/go 14", sent[0]);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
