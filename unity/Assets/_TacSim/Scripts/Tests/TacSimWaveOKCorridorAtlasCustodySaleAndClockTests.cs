using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave OK: Corridor Hazard, Interdiction & Domain Promotion Atlas (@corridor/show|rules|domain),
    /// Direct Physical Asset Vendor Custody Sale (+market/sell <obj>=<vendor> + @contract/accept),
    /// and World Time Rate & Public Rules Pack Inspector (@tacsim/time show, @tacsim/pack list|show).
    /// </summary>
    public sealed class TacSimWaveOKCorridorAtlasCustodySaleAndClockTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntaxAndSanitizeInputs()
        {
            Assert.AreEqual("@corridor/show ceres_stickney", TacSimEconomyParsers.FormatCorridorShowCommand("ceres_stickney"));
            Assert.AreEqual("@corridor/rules ceres_stickney", TacSimEconomyParsers.FormatCorridorRulesCommand("ceres_stickney"));
            Assert.AreEqual("@corridor/domain ceres_stickney", TacSimEconomyParsers.FormatCorridorDomainCommand("ceres_stickney"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatCorridorShowCommand("bad route"));

            Assert.AreEqual("+market/sell #412=Freeport Exchange", TacSimEconomyParsers.FormatVendorCustodySellCommand("412", "Freeport Exchange"));
            Assert.AreEqual("+market/sell mining_drill=#88", TacSimEconomyParsers.FormatVendorCustodySellCommand("mining_drill", "#88"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatVendorCustodySellCommand("bad=obj", "vendor"));

            Assert.AreEqual("@tacsim/time show", TacSimEconomyParsers.FormatWorldTimeShowCommand());
            Assert.AreEqual("@tacsim/pack list", TacSimEconomyParsers.FormatRulesPackListCommand());
            Assert.AreEqual("@tacsim/pack show tacsim.lane.ceres_phobos@1 ceres_stickney",
                TacSimEconomyParsers.FormatRulesPackShowCommand("tacsim.lane.ceres_phobos@1", "ceres_stickney"));

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@corridor/show ceres_stickney"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@corridor/rules ceres_stickney"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@corridor/domain ceres_stickney"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@tacsim/time show"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@tacsim/pack list"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@tacsim/pack show tacsim.lane.ceres_phobos@1"));
        }

        [Test]
        public void Parser_TakesTheLastOfferOfAVendorAndNothingElse()
        {
            const string offer = "Offered. Contract #551 already holds the vendor's payment — the money is committed before the goods move. Accept it (@contract/accept #551), then hand the goods over with @vault/deposit. The vendor buys CUSTODY: your title record, and anything recorded against it, survives the sale.";
            var last = TacSimEconomyParsers.ParseVendorCustodyLines(new[] { offer.Replace("551", "88"), offer });
            Assert.AreEqual(("551", "@contract/accept #551", "@contract/show #551"), (last.ContractId, last.AcceptCommand, last.ShowCommand));

            Assert.IsNull(TacSimEconomyParsers.ParseVendorCustodyLines(new[]
            {
                "Corridor ceres_stickney: interdicted.",
                "World time: generation 3, 24 IC seconds per real second (anchored at IC 1796200000).",
                "tacsim.lane.ceres_phobos@1 [rules] 92 entries, digest deadbeef1234"
            }));
        }

        [Test]
        public void EconomyPanels_AsksForTheAtlasOnAPressAndShowsTheServersWords()
        {
            var root = new GameObject("WaveOKRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                hud.OpenTradeAndSailingModal("INDUSTRY", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
                emitted.Clear();
                System.Array.Find(root.GetComponentsInChildren<UnityEngine.UI.Button>(true),
                    b => b.GetComponentInChildren<UnityEngine.UI.Text>(true)?.text == "Atlas/Clock").onClick.Invoke();
                Assert.IsTrue(panels.IsCorridorAtlasOpen);
                CollectionAssert.IsEmpty(emitted, "the desk waits for a press");

                panels.SetCorridorAtlasInputsForTests(
                    routeId: "ceres_stickney",
                    custodyObj: "412",
                    custodyVendor: "Freeport Exchange",
                    packRef: "tacsim.lane.ceres_phobos@1 ceres_stickney_direct");

                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("rules"));
                Assert.AreEqual("@corridor/rules ceres_stickney", emitted[emitted.Count - 1]);
                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("time"));
                Assert.AreEqual("@tacsim/time show", emitted[emitted.Count - 1]);

                // 2-click armed direct physical asset custody sell
                int beforeSell = emitted.Count;
                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("custody_sell"));
                Assert.AreEqual(beforeSell, emitted.Count);
                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("custody_sell"));
                Assert.AreEqual("+market/sell #412=Freeport Exchange", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("pack_show"));
                Assert.AreEqual("@tacsim/pack show tacsim.lane.ceres_phobos@1 ceres_stickney_direct", emitted[emitted.Count - 1]);

                foreach (string line in new[]
                {
                    "Corridor ceres_stickney: interdicted.",
                    "  leg 1: hazard 4, interdiction 3 — crossing this boundary raises an interception",
                    "Offered. Contract #551 already holds the vendor's payment — the money is committed before the goods move. Accept it (@contract/accept #551), then hand the goods over with @vault/deposit."
                })
                    hud.AppendModalResponseLine(line);
                Assert.IsTrue(System.Array.Exists(root.GetComponentsInChildren<UnityEngine.UI.Text>(true),
                    x => x.text.Contains("Corridor ceres_stickney: interdicted.\n  leg 1: hazard 4")), "the reply shows as it came");
                Assert.IsTrue(panels.HasPendingVendorCustodyOffer);

                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("inspect_custody"));
                Assert.AreEqual("@contract/show #551", emitted[emitted.Count - 1]);

                int beforeAccept = emitted.Count;
                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("accept_custody"));
                Assert.AreEqual(beforeAccept, emitted.Count);
                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("accept_custody"));
                Assert.AreEqual("@contract/accept #551", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
