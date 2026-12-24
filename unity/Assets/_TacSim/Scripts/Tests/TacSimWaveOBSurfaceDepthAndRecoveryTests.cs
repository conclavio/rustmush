using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveOBSurfaceDepthAndRecoveryTests
    {
        [Test]
        public void Formatters_AndSurfaceCommandResolver_EmitExactWaveOBServerSyntax()
        {
            Assert.AreEqual("+tv/2 sound quiet", TacSimEconomyParsers.FormatSurfaceQuietSoundCommand(2, false));
            Assert.AreEqual("+tv/2 sound quiet go", TacSimEconomyParsers.FormatSurfaceQuietSoundCommand(2, true));
            Assert.AreEqual("+tv/quiet on", TacSimEconomyParsers.FormatSurfaceQuietAlertsCommand(true));
            Assert.AreEqual("+tv/quiet off", TacSimEconomyParsers.FormatSurfaceQuietAlertsCommand(false));
            Assert.AreEqual("+tv/1 mine metals 4 go", TacSimEconomyParsers.FormatSurfaceTargetedMineCommand(1, "metals", 4, true));
            Assert.AreEqual("+tv/1 mine 8", TacSimEconomyParsers.FormatSurfaceTargetedMineCommand(1, "auto", 12, false));
            Assert.AreEqual("+tv/2 plan C117,C118,B family=volatiles go",
                TacSimEconomyParsers.FormatSurfaceRoutePlanCommand(2, new[] { "c117", "C118", "c117", "b" }, "volatiles", true));
            Assert.AreEqual("+tv/1 plan C117 go",
                TacSimEconomyParsers.FormatSurfaceRoutePlanCommand(1, new[] { "C117", "C-NW" }, "auto", true));
            Assert.AreEqual("+tv/3 plan show", TacSimEconomyParsers.FormatSurfacePlanShowCommand(3));
            Assert.AreEqual("+tv/1/launch mind=filed:kestrel_1 org=house_kestrel go",
                TacSimEconomyParsers.FormatSurfaceMindLaunchCommand(1, "filed:kestrel_1", "house_kestrel", true));
            // The server takes no organization without a mind, and a name with a space is two words to it (53a B-247).
            Assert.AreEqual("+tv/1 launch go", TacSimEconomyParsers.FormatSurfaceMindLaunchCommand(1, " ", "house_kestrel", true));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatSurfaceMindLaunchCommand(1, "draft:my scout", string.Empty, true));
            Assert.AreEqual("+tv/2 posture guard", TacSimEconomyParsers.FormatSurfacePostureCommand(2, "guard"));
            Assert.AreEqual("+tv/1/permissions go", TacSimEconomyParsers.FormatSurfacePermissionsCommand(1, true));
            Assert.AreEqual("+tv/forget occator go", TacSimEconomyParsers.FormatSurfaceForgetCommand("occator", true));
            Assert.AreEqual("+tv/1 tow #801 go", TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(1, "tow", "801", true));
            Assert.AreEqual("+tv/1 release go", TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(1, "release", "", true));
            Assert.AreEqual("+tv/1 load go", TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(1, "load", "", true));
            Assert.AreEqual("+tv/1 pickup 44 go", TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(1, "pickup", "#44", true));
            Assert.AreEqual("+tv/1 scrap 44 go", TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(1, "scrap", "44", true));
            Assert.AreEqual("+claim/contest C", TacSimEconomyParsers.FormatClaimContestCommand("c", false));
            Assert.AreEqual("+claim/contest C go", TacSimEconomyParsers.FormatClaimContestCommand("C", true));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatClaimContestCommand("Z", true));

            // TacSimGameCoordinator.ResolveSurfaceCommand maps all Wave OB UI tokens cleanly.
            Assert.AreEqual("+tv/2 sound quiet go", TacSimGameCoordinator.ResolveSurfaceCommand("surface:sound_quiet", 2));
            Assert.AreEqual("+tv/quiet on", TacSimGameCoordinator.ResolveSurfaceCommand("surface:quiet_on", 1));
            Assert.AreEqual("+tv/quiet off", TacSimGameCoordinator.ResolveSurfaceCommand("surface:quiet_off", 1));
            Assert.AreEqual("+tv/2 plan show", TacSimGameCoordinator.ResolveSurfaceCommand("surface:plan_show", 2));
            Assert.AreEqual("+tv/2/permissions", TacSimGameCoordinator.ResolveSurfaceCommand("surface:permissions", 2));
            Assert.AreEqual("+tv/2 posture hold", TacSimGameCoordinator.ResolveSurfaceCommand("surface:posture:hold", 2));
            Assert.AreEqual("+tv/1 tow #801 go", TacSimGameCoordinator.ResolveSurfaceCommand("surface:tow:#801", 1));
            Assert.AreEqual("+tv/1 release go", TacSimGameCoordinator.ResolveSurfaceCommand("surface:release", 1));
            Assert.AreEqual("+tv/1 load go", TacSimGameCoordinator.ResolveSurfaceCommand("surface:load", 1));
            Assert.AreEqual("+tv/1 pickup 44 go", TacSimGameCoordinator.ResolveSurfaceCommand("surface:pickup:44", 1));
            Assert.AreEqual("+tv/1 scrap 44 go", TacSimGameCoordinator.ResolveSurfaceCommand("surface:scrap:44", 1));
            Assert.AreEqual("+tv/1 mine metals 4 go", TacSimGameCoordinator.ResolveSurfaceCommand("surface:mine_targeted:metals:4", 1));
            Assert.AreEqual("+tv/1/launch mind=filed:k1 org=kestrel go", TacSimGameCoordinator.ResolveSurfaceCommand("surface:launch_mind:filed:k1|kestrel", 1));
        }

        [Test]
        public void RegistryClaimsParser_AndGroundChartModal_SupportContestAndForgetChart()
        {
            var lines = new List<string>
            {
                "The Freeport Registry's claims at Occator Rim:",
                "  Block C: Maren; term to 2027-01-15; epoch 2; metals; first reading 04-10; worked 4 of 10 t; contestable until 2026-12-28.",
                "  Block D: Vex; term to 2027-01-01; epoch 1; volatiles; first reading 04-01; worked 10 of 10 t; contest window closed.",
                "  Block E: held by Occator Mining."
            };
            var portfolio = TacSimClaimsParsers.ParseClaimsAndRegistryLines(lines);
            Assert.AreEqual(3, portfolio.RegistryBlocks.Count);
            Assert.IsTrue(portfolio.RegistryBlocks[0].Contestable);
            Assert.AreEqual("+claim/contest C", portfolio.RegistryBlocks[0].ContestCommand);
            Assert.AreEqual("+claim/contest C go", portfolio.RegistryBlocks[0].ContestGoCommand);
            Assert.IsFalse(portfolio.RegistryBlocks[1].Contestable);
            Assert.IsFalse(portfolio.RegistryBlocks[2].Contestable);

            var root = new GameObject("WaveOBGroundChartRoot");
            try
            {
                var modal = root.AddComponent<TacSimGroundChartModal>();
                var sent = new List<string>();
                modal.OnCommandRequested += cmd => sent.Add(cmd);
                modal.BuildModal(root.transform, null);
                modal.SelectSite("occator", "A");
                Assert.IsTrue(modal.TriggerContestRegistryBlockForTests("C", confirm: false));
                Assert.IsTrue(modal.TriggerContestRegistryBlockForTests("C", confirm: true));
                Assert.IsTrue(modal.TriggerForgetSiteChartForTests(confirm: false));
                Assert.IsTrue(modal.TriggerForgetSiteChartForTests(confirm: true));
                CollectionAssert.AreEqual(new[]
                {
                    "+claim/contest C",
                    "+claim/contest C go",
                    "+tv/forget occator",
                    "+tv/forget occator go"
                }, sent);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
