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

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@corridor/show ceres_stickney"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@corridor/rules ceres_stickney"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@corridor/domain ceres_stickney"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@tacsim/time show"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@tacsim/time rate=12"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@tacsim/pack list"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@tacsim/pack show tacsim.lane.ceres_phobos@1"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@tacsim/pack verify"));
        }

        [Test]
        public void Parser_ExtractsCorridorLegsInterdictionCustodyOfferWorldClockAndPacks()
        {
            var desk = TacSimEconomyParsers.ParseCorridorAtlasAndClockLines(new[]
            {
                "Corridor ceres_stickney: #10 -> #20, 2 legs, drive class coast_hauler, propellant 0. Held by unclaimed.",
                "  direct chord at the epoch: 210000000 km (1.404 AU) between ceres and phobos; the kepler sky at epoch 2314-01-01 (doc 19).",
                "  leg 1: -> #15 (61776s unladen); ceres to kirkwood, 0.210 AU at the epoch.",
                "  leg 2: -> #20 (942997s unladen)",
                "Corridor ceres_stickney: interdicted.",
                "  leg 1: hazard 4, interdiction 3 — crossing this boundary raises an interception",
                "  leg 2: hazard 0, interdiction 0",
                "Corridor ceres_stickney: 2 legs.",
                "  leg 1: #15 is a domain host; an interception here can promote",
                "  leg 2: #20 hosts no domain; an interception here raises nothing",
                "Offered. Contract #551 already holds the vendor's payment — the money is committed before the goods move. Accept it (@contract/accept #551), then hand the goods over with @vault/deposit. The vendor buys CUSTODY: your title record, and anything recorded against it, survives the sale.",
                "World time: generation 3, 24 IC seconds per real second (anchored at IC 1796200000).",
                "  journeys: catch_up",
                "  production: catch_up",
                "tacsim.lane.ceres_phobos@1 [rules] 92 entries, digest deadbeef1234",
                "tacsim.lane.ceres_phobos@1 [rules]",
                "  ceres_stickney (route) ceres_freeport -> stickney_yards",
                "(60 more entries; @tacsim/pack show tacsim.lane.ceres_phobos@1 ceres_stickney_direct)"
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual("ceres_stickney", desk.CorridorId);
            Assert.AreEqual("interdicted", desk.InterdictedVerdict);
            Assert.AreEqual(2, desk.Legs.Count);
            Assert.AreEqual(4, desk.Legs[0].Hazard);
            Assert.AreEqual(3, desk.Legs[0].Interdiction);
            Assert.IsTrue(desk.Legs[0].RaisesInterception);
            Assert.AreEqual("promotes", desk.Legs[0].DomainStatus);
            Assert.AreEqual("no_domain", desk.Legs[1].DomainStatus);
            Assert.IsNotNull(desk.VendorCustodyOffer);
            Assert.AreEqual("551", desk.VendorCustodyOffer.ContractId);
            Assert.AreEqual("@contract/accept #551", desk.VendorCustodyOffer.AcceptCommand);
            Assert.IsTrue(desk.HasWorldTime);
            Assert.AreEqual(3, desk.WorldTimeGeneration);
            Assert.AreEqual(24, desk.WorldTimeRate);
            Assert.AreEqual(2, desk.WorldTimePolicies.Count);
            Assert.AreEqual(1, desk.Packs.Count);
            Assert.AreEqual("@tacsim/pack show tacsim.lane.ceres_phobos@1 ceres_stickney_direct", desk.PackNextShowCommand);
        }

        [Test]
        public void EconomyPanels_DispatchesCorridorAtlasCustodySaleAndPackPagination()
        {
            var root = new GameObject("WaveOKRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetCorridorAtlasOpen(true);
                Assert.IsTrue(panels.IsCorridorAtlasOpen);

                panels.SetCorridorAtlasInputsForTests(
                    routeId: "ceres_stickney",
                    custodyObj: "412",
                    custodyVendor: "Freeport Exchange",
                    packRef: "tacsim.lane.ceres_phobos@1");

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

                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Corridor ceres_stickney: interdicted.",
                    "  leg 1: hazard 4, interdiction 3 — crossing this boundary raises an interception",
                    "Offered. Contract #551 already holds the vendor's payment — the money is committed before the goods move. Accept it (@contract/accept #551), then hand the goods over with @vault/deposit.",
                    "tacsim.lane.ceres_phobos@1 [rules]",
                    "  ceres_stickney (route) ceres_freeport -> stickney_yards",
                    "(60 more entries; @tacsim/pack show tacsim.lane.ceres_phobos@1 ceres_stickney_direct)"
                });

                Assert.IsTrue(panels.IsInspectedCorridorInterdicted);
                Assert.IsTrue(panels.HasPendingVendorCustodyOffer);

                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("inspect_custody"));
                Assert.AreEqual("@contract/show #551", emitted[emitted.Count - 1]);

                int beforeAccept = emitted.Count;
                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("accept_custody"));
                Assert.AreEqual(beforeAccept, emitted.Count);
                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("accept_custody"));
                Assert.AreEqual("@contract/accept #551", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("pack_next"));
                Assert.AreEqual("@tacsim/pack show tacsim.lane.ceres_phobos@1 ceres_stickney_direct", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
