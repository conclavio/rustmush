using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The recover command names the rig that is out, and not always rig 1 (53a B-469). The twin of `recoverRig.test.ts`.</summary>
    public sealed class TacSimRecoverRigTests
    {
        private static JsonNode Rig(int slot, string state) => JsonNode.Parse($@"{{ ""rig"": {{ ""slot"": {slot}, ""state"": ""{state}"" }} }}");

        [Test]
        public void TheCommandNamesTheRigThatIsOut()
        {
            var root = new GameObject("RecoverRig");
            TacSimQuestJournal journal = null;
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                hud.ShowLoginOverlay(false);
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                string sent = string.Empty;
                hud.GroundChart.OnCommandRequested += command => sent = command;
                hud.GroundChart.SetOpen(true);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""commons"", ""listings"": [], ""ship"": { ""hull_id"": ""#99"",
                    ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""tank_kg"": 10000, ""tank_limit_kg"": 80000, ""stores_days"": 10, ""stores_limit_days"": 120, ""items"": [] } } }"));
                journal = hud.QuestJournal;
                journal.ObserveRigStatus(Rig(3, "parked"));
                journal.ObserveRigStatus(Rig(2, "out"));
                journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{ ""schema"": 1, ""available"": [], ""completed"": [], ""active"": [{
                    ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"", ""title"": ""Mine"",
                    ""checkpoints"": [
                        { ""id"": ""scan_landing_site"", ""title"": ""Scan"", ""checked"": true, ""live_ready"": true },
                        { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""checked"": true, ""live_ready"": true }] }] }")));
                Assert.AreEqual("+tv/2 recover go", TacSimRecoverRig.Command);
                Assert.IsTrue(journal.TryGetStowageAwareSuggestedCommand(journal.LatestPanel.Active[0], out _, out string next));
                Assert.AreEqual("+tv/2 recover go", next);
                Assert.IsTrue(hud.GroundChart.TriggerQuestBannerAction());
                Assert.AreEqual("+tv/2 recover go", sent);

                journal.ObserveRigStatus(Rig(1, "parked"));
                Assert.AreEqual("+tv/2 recover go", TacSimRecoverRig.Command, "a parked rig cannot drive home");
                journal.ObserveRigStatus(Rig(1, "out"));
                Assert.AreEqual("+tv/1 recover go", TacSimRecoverRig.Command);
                journal.ObserveRigStatus(Rig(1, "bay"));

                journal.ObserveRigStatus(Rig(2, "bay"));
                Assert.AreEqual("+tv/3 recover go", TacSimRecoverRig.Command, "the other one is out still");
                Assert.IsTrue(journal.LatestPanel.Active[0].RigOut);
                journal.ObserveRigStatus(Rig(3, "bay"));
                Assert.IsFalse(journal.LatestPanel.Active[0].RigOut);
            }
            finally
            {
                foreach (int slot in new[] { 1, 2, 3 }) journal?.ObserveRigStatus(Rig(slot, "bay"));
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheCommandIsWrittenOutNowhereInTheClient()
        {
            var files = Directory.GetFiles(Path.Combine(Path.GetDirectoryName(TacSimDeadControlTests.RepoPath("unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimRecoverRig.cs")), ".."), "*.cs", SearchOption.AllDirectories);
            Assert.Greater(files.Length, 100);
            CollectionAssert.IsEmpty(files.Where(file => File.ReadAllText(file).Contains("+tv/1 recover")).Select(Path.GetFileName));
        }
    }
}
