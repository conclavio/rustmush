using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave OP: Fleet Order of Battle (@formation/*, @force/*) & Declared Operations (@op/*).
    /// </summary>
    public sealed class TacSimWaveOPForcesAndOperationsTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntaxAndSanitizerClassifiesQueries()
        {
            Assert.AreEqual("@formation/list", TacSimEconomyParsers.FormatFormationListCommand());
            Assert.AreEqual("@formation/show fm7", TacSimEconomyParsers.FormatFormationShowCommand("7"));
            Assert.AreEqual("@force/create lance=3", TacSimEconomyParsers.FormatForceCreateCommand("lance", "3"));
            Assert.AreEqual("@force/attach fm7=fm2", TacSimEconomyParsers.FormatForceAttachCommand("fm7", "fm2"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatForceAttachCommand("fm7", "fm7"));
            Assert.AreEqual("@force/detach fm7", TacSimEconomyParsers.FormatForceDetachCommand("7"));
            Assert.AreEqual("@force/assign fm7=#88", TacSimEconomyParsers.FormatForceAssignCommand("fm7", "88", false));
            Assert.AreEqual("@force/assign fm7=-#88", TacSimEconomyParsers.FormatForceAssignCommand("fm7", "#88", true));
            Assert.AreEqual("@op/list", TacSimEconomyParsers.FormatOpListCommand());
            Assert.AreEqual("@op/full op4", TacSimEconomyParsers.FormatOpShowCommand("4", "full"));
            Assert.AreEqual("@op/declare Secure Kirkwood Relay", TacSimEconomyParsers.FormatOpDeclareCommand("Secure Kirkwood Relay"));
            Assert.AreEqual("@op/terms op4/bond=12:50000", TacSimEconomyParsers.FormatOpTermsCommand("op4", "bond", "12:50000"));
            Assert.AreEqual("@op/activate op4", TacSimEconomyParsers.FormatOpActivateCommand("4"));
            Assert.AreEqual("@op/join op4=fm7", TacSimEconomyParsers.FormatOpJoinCommand("op4", "fm7"));
            Assert.AreEqual("@op/join op4=#88", TacSimEconomyParsers.FormatOpJoinCommand("op4", "88"));
            Assert.AreEqual("@op/withdraw op4=#88", TacSimEconomyParsers.FormatOpWithdrawCommand("op4", "88"));
            Assert.AreEqual("@op/resolve op4=failure", TacSimEconomyParsers.FormatOpConcedeFailureCommand("op4"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@formation/list"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@formation/show fm7"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@op/list"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@op/full op4"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@force/create lance=3"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@op/activate op4"));
        }

        [Test]
        public void Parser_ExtractsFormationsQualificationsDeclaredOpsAndDefenderNotice()
        {
            var desk = TacSimEconomyParsers.ParseCampaignForcesAndOpsLines(new[]
            {
                "Formation fm7: lance in scope 3, 2 member(s), parent fm2.",
                "  creation: understrength (2 of 4) — it still exists and still deploys",
                "  doctrine: understrength (2 of 4) — it still exists and still deploys",
                "Operation op4 declared by #42: window 1000-2000, notice 500.",
                "State: Declared.",
                "Objective: Secure Kirkwood Relay.",
                "Participants: 2 of 32.",
                "Legal targets: relay, escort.",
                "Stakes: 1.",
                "Bond: reserved on account #12 (not yet placed).",
                "Operation op5: window 3000-4000, notice 2500.",
                "You are entitled to defend within that window. No further detail is disclosed."
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(1, desk.Formations.Count);
            Assert.AreEqual("fm2", desk.Formations[0].ParentId);
            Assert.AreEqual("@force/detach fm7", desk.Formations[0].DetachCommand);
            Assert.AreEqual(2, desk.Formations[0].Qualifications.Count);
            Assert.AreEqual(2, desk.Operations.Count);
            Assert.AreEqual("@op/activate op4", desk.Operations[0].ActivateCommand);
            Assert.AreEqual(string.Empty, desk.Operations[0].ConcedeCommand);
            Assert.IsTrue(desk.Operations[0].BondText.Contains("account #12"));
            Assert.IsTrue(desk.Operations[1].NoticeOnly);
        }

        [Test]
        public void EconomyPanels_DispatchesFormationsAndOpsWithTwoClickConfirms()
        {
            var root = new GameObject("WaveOPRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetCampaignForcesOpsOpen(true);
                Assert.IsTrue(panels.IsCampaignForcesOpsOpen);

                panels.SetCampaignForcesOpsInputsForTests(
                    forceKind: "lance",
                    forceScope: "3",
                    forceId: "fm7",
                    forceParent: "fm2",
                    forceUnit: "88",
                    opObjective: "Secure Kirkwood Relay",
                    opId: "op4",
                    opTermFieldIndex: 7, // bond
                    opTermValue: "12:50000",
                    opJoinTarget: "fm7",
                    opWithdrawUnit: "88");

                int beforeCreate = emitted.Count;
                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("force_create"));
                Assert.AreEqual(beforeCreate, emitted.Count);
                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("force_create"));
                Assert.AreEqual("@force/create lance=3", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("force_assign"));
                Assert.AreEqual("@force/assign fm7=#88", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("op_set_term"));
                Assert.AreEqual("@op/terms op4/bond=12:50000", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("op_join"));
                Assert.AreEqual("@op/join op4=fm7", emitted[emitted.Count - 1]);

                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Formation fm7: lance in scope 3, 2 member(s), parent fm2.",
                    "Operation op4 declared by #42: window 1000-2000, notice 500.",
                    "State: Declared.",
                    "Objective: Secure Kirkwood Relay.",
                    "Operation op6 declared by #42: window 5000-6000, notice 4000.",
                    "State: Running."
                });

                Assert.AreEqual(1, panels.ParsedFormationCount);
                Assert.AreEqual(2, panels.ParsedCampaignOperationCount);

                int beforeDet = emitted.Count;
                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("formation_card_detach", "fm7"));
                Assert.AreEqual(beforeDet, emitted.Count);
                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("formation_card_detach", "fm7"));
                Assert.AreEqual("@force/detach fm7", emitted[emitted.Count - 1]);

                int beforeAct = emitted.Count;
                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("op_card_activate", "op4"));
                Assert.AreEqual(beforeAct, emitted.Count);
                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("op_card_activate", "op4"));
                Assert.AreEqual("@op/activate op4", emitted[emitted.Count - 1]);

                int beforeCon = emitted.Count;
                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("op_card_concede", "op6"));
                Assert.AreEqual(beforeCon, emitted.Count);
                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("op_card_concede", "op6"));
                Assert.AreEqual("@op/resolve op6=failure", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
