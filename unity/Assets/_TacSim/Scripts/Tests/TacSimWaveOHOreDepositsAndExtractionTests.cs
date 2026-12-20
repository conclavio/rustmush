using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveOHOreDepositsAndExtractionTests
    {
        [Test]
        public void Parsers_FormatDepositSurveyClaimExtractAndLicenseCommands_AndParseServerReplies()
        {
            Assert.AreEqual("deposit#00000000000000f1", TacSimEconomyParsers.NormalizeOreDepositId("00000000000000f1"));
            Assert.AreEqual("claim#00000000000000c2", TacSimEconomyParsers.NormalizeIndustryClaimId("CLAIM#00000000000000C2"));

            Assert.AreEqual("@deposit/list", TacSimEconomyParsers.FormatDepositListCommand());
            Assert.AreEqual("@deposit/list #305=deposit#00000000000000f1", TacSimEconomyParsers.FormatDepositListCommand("#305", "00000000000000f1"));
            Assert.AreEqual("@deposit/show deposit#00000000000000f1", TacSimEconomyParsers.FormatDepositShowCommand("00000000000000f1"));
            Assert.AreEqual("@survey deposit#00000000000000f1", TacSimEconomyParsers.FormatDepositSurveyCommand("deposit#00000000000000f1"));
            Assert.AreEqual("@license/show", TacSimEconomyParsers.FormatLicenseShowCommand());
            Assert.AreEqual("@license/show org:3", TacSimEconomyParsers.FormatLicenseShowCommand("org:3"));

            Assert.AreEqual("@extract/start deposit#00000000000000f1=12", TacSimEconomyParsers.FormatExtractStartCommand("00000000000000f1", "#12"));
            Assert.AreEqual("@extract/cycle deposit#00000000000000f1", TacSimEconomyParsers.FormatExtractCycleCommand("deposit#00000000000000f1"));
            Assert.AreEqual("@extract/stop deposit#00000000000000f1", TacSimEconomyParsers.FormatExtractStopCommand("deposit#00000000000000f1"));

            Assert.AreEqual("@claim/show claim#00000000000000c2", TacSimEconomyParsers.FormatIndustryClaimShowCommand("00000000000000c2"));
            Assert.AreEqual(
                "@claim/file deposit#00000000000000f1=sys:ceres_registry/org:3/exclusive/2/604800/transferable",
                TacSimEconomyParsers.FormatIndustryClaimFileCommand("deposit#00000000000000f1", "sys:ceres_registry", "org:3", "exclusive", 2, 604800L, "transferable"));
            Assert.AreEqual("@claim/transfer claim#00000000000000c2=obj:88", TacSimEconomyParsers.FormatIndustryClaimTransferCommand("00000000000000c2", "obj:88"));
            Assert.AreEqual("@claim/pledge claim#00000000000000c2=14", TacSimEconomyParsers.FormatIndustryClaimPledgeCommand("claim#00000000000000c2", "#14"));
            Assert.AreEqual("@claim/contest claim#00000000000000c2=14", TacSimEconomyParsers.FormatIndustryClaimEnforceCommand("claim#00000000000000c2", "contest", "14"));

            var desk = TacSimEconomyParsers.ParseExtractionDeskLines(new[]
            {
                "deposit#00000000000000f1 - metal_ore at #305",
                "  grade band high | reserve band rich",
                "(more: @deposit/list #305=deposit#00000000000000f1)",
                "claim#00000000000000c2 - an ore body | issuer sys:ceres_registry | holder org:3 | priority 2 | uncontested",
                "claim#00000000000000c2 is pledged.",
                "Extraction license in tacsim:extract: Active."
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(1, desk.Deposits.Count);
            Assert.AreEqual("high", desk.Deposits[0].GradeBand);
            Assert.AreEqual("rich", desk.Deposits[0].ReserveBand);
            Assert.AreEqual("deposit#00000000000000f1", desk.DepositsNextAfter);
            Assert.AreEqual(1, desk.Claims.Count);
            Assert.AreEqual("org:3", desk.Claims[0].Holder);
            Assert.IsTrue(desk.Claims[0].IsPledged);
            Assert.AreEqual("Extraction license in tacsim:extract: Active.", desk.LicenseStatus);
        }

        [Test]
        public void Sanitizer_ClassifiesDepositClaimLicenseReadOnlyVsMutatingCommands()
        {
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@deposit/list"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@deposit/show deposit#00000000000000f1"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@claim/show claim#00000000000000c2"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@license/show"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@license"));

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@survey deposit#00000000000000f1"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@extract/start deposit#00000000000000f1=12"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@extract/cycle deposit#00000000000000f1"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@extract/stop deposit#00000000000000f1"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@claim/transfer claim#00000000000000c2=obj:88"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@claim/pledge claim#00000000000000c2=14"));
        }

        [Test]
        public void EconomyPanels_DispatchesWaveOHDepositExtractionAndClaimWorkflows()
        {
            var root = new GameObject("WaveOHExtractionHudTestRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var sent = new List<string>();
                hud.OnCommandSubmitted += cmd => sent.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetExtractionDeskOpen(true);
                Assert.IsTrue(panels.IsExtractionDeskOpen);

                panels.SetExtractionDeskInputsForTests(
                    "00000000000000f1",
                    endpointVaultId: "12",
                    claimId: "00000000000000c2",
                    principal: "obj:88",
                    contractId: "14",
                    enforceAction: "contest");

                Assert.IsTrue(panels.TriggerExtractionActionForTests("survey"));
                Assert.AreEqual("@survey deposit#00000000000000f1", sent[sent.Count - 1]);
                Assert.IsTrue(panels.TriggerExtractionActionForTests("start"));
                Assert.AreEqual("@extract/start deposit#00000000000000f1=12", sent[sent.Count - 1]);
                Assert.IsTrue(panels.TriggerExtractionActionForTests("cycle"));
                Assert.AreEqual("@extract/cycle deposit#00000000000000f1", sent[sent.Count - 1]);
                Assert.IsTrue(panels.TriggerExtractionActionForTests("stop"));
                Assert.AreEqual("@extract/stop deposit#00000000000000f1", sent[sent.Count - 1]);

                // 2-click armed transfer, pledge, and contest
                int beforeXfer = sent.Count;
                Assert.IsTrue(panels.TriggerExtractionActionForTests("claim_transfer"));
                Assert.AreEqual(beforeXfer, sent.Count);
                Assert.IsTrue(panels.TriggerExtractionActionForTests("claim_transfer"));
                Assert.AreEqual("@claim/transfer claim#00000000000000c2=obj:88", sent[sent.Count - 1]);

                int beforePledge = sent.Count;
                Assert.IsTrue(panels.TriggerExtractionActionForTests("claim_pledge"));
                Assert.AreEqual(beforePledge, sent.Count);
                Assert.IsTrue(panels.TriggerExtractionActionForTests("claim_pledge"));
                Assert.AreEqual("@claim/pledge claim#00000000000000c2=14", sent[sent.Count - 1]);

                int beforeEnforce = sent.Count;
                Assert.IsTrue(panels.TriggerExtractionActionForTests("claim_enforce"));
                Assert.AreEqual(beforeEnforce, sent.Count);
                Assert.IsTrue(panels.TriggerExtractionActionForTests("claim_enforce"));
                Assert.AreEqual("@claim/contest claim#00000000000000c2=14", sent[sent.Count - 1]);

                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "deposit#00000000000000f1 - metal_ore at #305",
                    "  grade band high | reserve band rich",
                    "claim#00000000000000c2 - an ore body | issuer sys:ceres_registry | holder org:3 | priority 2 | uncontested",
                    "Extraction license in tacsim:extract: Active."
                });

                Assert.AreEqual(1, panels.ParsedOreDepositCount);
                Assert.AreEqual(1, panels.ParsedIndustryClaimCount);
                Assert.IsTrue(panels.ExtractionDeskSummarySnapshot.Contains("Active"), panels.ExtractionDeskSummarySnapshot);

                panels.ResetSessionState();
                Assert.IsFalse(panels.IsExtractionDeskOpen);
                Assert.AreEqual(0, panels.ParsedOreDepositCount);
                Assert.AreEqual(0, panels.ParsedIndustryClaimCount);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
