using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave OM: Station Control (+stations, @station/show, @station/release, @station/cancel).
    /// </summary>
    public sealed class TacSimWaveOMStationTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntax()
        {
            Assert.AreEqual("+stations", TacSimEconomyParsers.FormatStationsListCommand());
            Assert.AreEqual("@station/show", TacSimEconomyParsers.FormatStationShowCommand());
            Assert.AreEqual("@station/release #88/helm", TacSimEconomyParsers.FormatStationReleaseCommand("88", "helm"));
            Assert.AreEqual("@station/cancel #88/helm", TacSimEconomyParsers.FormatStationCancelCommand("88", "helm"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@station/show"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+sortie/plans"), "no window sends it by itself now");
        }

        [Test]
        public void Parser_ExtractsBilletsAndTheStationThePlayerDrives()
        {
            var desk = TacSimEconomyParsers.ParseStationLines(new[]
            {
                "Your billets:",
                "  Occator Rig (#88) — `helm` (operator) [FOCUSED]",
                "You are driving `helm` on Occator Rig (#88)."
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(1, desk.Billets.Count);
            Assert.IsTrue(desk.Billets[0].Focused);
            Assert.AreEqual("Occator Rig (#88)", desk.DrivingUnit);
            Assert.AreEqual("helm", desk.DrivingStation);

            Assert.IsFalse(TacSimEconomyParsers.ParseStationLines(new[]
            {
                "Draft 1, revision 2, organizer #42 — +sortie/plan 42:1",
                "+sortie/accept 42:1:2:abcdef1234"
            }).HasData, "nobody can use a sortie in the public game, so its lines are only shown");
        }

        [Test]
        public void EconomyPanels_AsksForTheBilletsOnOpenAndReleasesTheStationOnTheSecondPress()
        {
            var root = new GameObject("WaveOMRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetStationDeskOpen(true);
                Assert.IsTrue(panels.IsStationDeskOpen);

                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[] { "You are driving `helm` on Occator Rig (#88)." });

                int beforeRel = emitted.Count;
                Assert.IsTrue(panels.TriggerStationActionForTests("release_driving"));
                Assert.AreEqual(beforeRel, emitted.Count);
                Assert.IsTrue(panels.TriggerStationActionForTests("release_driving"));
                Assert.AreEqual("@station/release #88/helm", emitted[emitted.Count - 1]);
                Assert.IsTrue(panels.TriggerStationActionForTests("cancel_driving"));
                Assert.AreEqual("@station/cancel #88/helm", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
