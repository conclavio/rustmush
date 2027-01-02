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
        public void APlan_NamesEachPocketOnce_AndNoField()
        {
            Assert.AreEqual("+tv/2 plan C117,C118,B family=volatiles go",
                TacSimEconomyParsers.FormatSurfaceRoutePlanCommand(2, new[] { "c117", "C118", "c117", "b" }, "volatiles", true));
            Assert.AreEqual("+tv/1 plan C117 go",
                TacSimEconomyParsers.FormatSurfaceRoutePlanCommand(1, new[] { "C117", "C-NW" }, "auto", true));
            Assert.AreEqual("+tv/forget occator go", TacSimEconomyParsers.FormatSurfaceForgetCommand("occator", true));
        }

        [Test]
        public void TheGroundChart_ForgetsTheChartOfASite()
        {
            var root = new GameObject("WaveOBGroundChartRoot");
            try
            {
                var modal = root.AddComponent<TacSimGroundChartModal>();
                var sent = new List<string>();
                modal.OnCommandRequested += cmd => sent.Add(cmd);
                modal.BuildModal(root.transform, null);
                modal.SelectSite("occator", "A");
                Assert.IsTrue(modal.TriggerForgetSiteChartForTests(confirm: false));
                Assert.IsTrue(modal.TriggerForgetSiteChartForTests(confirm: true));
                CollectionAssert.AreEqual(new[]
                {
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
