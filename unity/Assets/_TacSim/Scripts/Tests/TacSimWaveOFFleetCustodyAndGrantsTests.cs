using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveOFFleetCustodyAndGrantsTests
    {
        [Test]
        public void Parsers_FormatAssetVaultAndUnitGrantCommands_AndParseServerReplies()
        {
            Assert.AreEqual(
                "@asset/list owner=org:house_kestrel scope=4 after=#100",
                TacSimEconomyParsers.FormatAssetListCommand("org:house_kestrel", "4", "#100"));
            Assert.AreEqual("@asset/show #412", TacSimEconomyParsers.FormatAssetShowCommand("412"));
            Assert.AreEqual("@asset/transfer #412=org:house_kestrel scope=9", TacSimEconomyParsers.FormatAssetTransferCommand("412", "org:house_kestrel", "9"));
            Assert.AreEqual("@asset/assign #412=#88 mining charter until=1800000000", TacSimEconomyParsers.FormatAssetAssignCommand("#412", "#88", "mining charter", 1800000000L));
            Assert.AreEqual("@asset/unassign #412", TacSimEconomyParsers.FormatAssetUnassignCommand("412"));
            Assert.AreEqual("@asset/maintenance #412=#12", TacSimEconomyParsers.FormatAssetMaintenanceCommand("412", "#12"));
            Assert.AreEqual("@asset/maintenance #412=none", TacSimEconomyParsers.FormatAssetMaintenanceCommand("412", "none"));
            Assert.AreEqual("@asset/stolen #412=restricted boarded at kirkwood", TacSimEconomyParsers.FormatAssetStolenCommand("412", "restricted", "boarded at kirkwood"));
            Assert.AreEqual("@asset/release #412=2", TacSimEconomyParsers.FormatAssetReleaseCommand("412", 2));
            Assert.AreEqual("@asset/writeoff #412=total hull loss", TacSimEconomyParsers.FormatAssetWriteoffCommand("412", "total hull loss"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatAssetWriteoffCommand("412", "   "));

            Assert.AreEqual("@vault/list", TacSimEconomyParsers.FormatVaultListCommand());
            Assert.AreEqual("@vault/show #7", TacSimEconomyParsers.FormatVaultShowCommand("7"));
            Assert.AreEqual("@vault/deposit #55=#7", TacSimEconomyParsers.FormatVaultDepositCommand("#55", "#7"));
            Assert.AreEqual("@vault/withdraw #55=#7", TacSimEconomyParsers.FormatVaultWithdrawCommand("55", "7", false));
            Assert.AreEqual("@vault/withdraw #55=#7 to=here", TacSimEconomyParsers.FormatVaultWithdrawCommand("55", "7", true));
            Assert.AreEqual("@vault/close #7", TacSimEconomyParsers.FormatVaultCloseCommand("7"));

            Assert.AreEqual("@unitgrant/list", TacSimEconomyParsers.FormatUnitGrantListCommand());
            Assert.AreEqual("@unitgrant/list 19", TacSimEconomyParsers.FormatUnitGrantListCommand("19"));
            Assert.AreEqual("@unitgrant/check #412=operate_crew delegate", TacSimEconomyParsers.FormatUnitGrantCheckCommand("412", "unit.operate_crew", true));
            Assert.AreEqual(
                "@unitgrant/issue #412=#88 maintain_refit delegate until=1900000000 parent=5 return-only",
                TacSimEconomyParsers.FormatUnitGrantIssueCommand("#412", "#88", "maintain_refit", true, 1900000000L, "5", true));
            Assert.AreEqual("@unitgrant/revoke 19", TacSimEconomyParsers.FormatUnitGrantRevokeCommand("#19"));

            var desk = TacSimEconomyParsers.ParseFleetCustodyLines(new[]
            {
                "#412 M/V Kestrel — org:house_kestrel [Active] FROZEN",
                "(more — @asset/list after=#412)",
                "asset #412 — title org:house_kestrel [Active]",
                "  assigned to Alice (mining charter)",
                "  encumbrances: 1",
                "  REPORTED STOLEN (public) by Alice at 1796226000 — hijacked",
                "#7 Main Locker — owner Alice [Active]",
                "vault #7 \"Main Locker\" — owner Alice [Active]",
                "  backing #201 (Ceres Bay Locker)",
                "  holds #55 (Core Module)",
                "{\"id\":19,\"revision\":1,\"grantor\":42,\"grantee\":{\"Character\":88},\"capability\":\"maintain_refit\",\"scope\":{\"Units\":{\"units\":[412]}},\"valid_from\":null,\"valid_until\":1900000000,\"delegable\":true,\"recovery\":\"return_only\",\"parent\":{\"PersonalTitle\":{\"unit\":412,\"owner\":42,\"lineage\":{\"journal_seq\":1,\"effect_index\":0}}},\"status\":\"active\"}",
                "More: @unitgrant/list 19",
                "Unit permission is currently allowed."
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(1, desk.Assets.Count);
            Assert.IsTrue(desk.Assets[0].Frozen);
            Assert.AreEqual("412", desk.AssetsNextAfter);
            Assert.IsNotNull(desk.AssetDetail);
            Assert.AreEqual(1, desk.AssetDetail.EncumbranceCount);
            Assert.IsTrue(desk.AssetDetail.StolenText.Contains("hijacked"));

            Assert.AreEqual(1, desk.Vaults.Count);
            Assert.IsTrue(desk.Vaults[0].IsActive);
            Assert.IsNotNull(desk.VaultDetail);
            Assert.AreEqual(1, desk.VaultDetail.HeldObjects.Count);
            Assert.AreEqual("@vault/withdraw #55=#7 to=here", desk.VaultDetail.HeldObjects[0].WithdrawHereCommand);

            Assert.AreEqual(1, desk.UnitGrants.Count);
            Assert.AreEqual("maintain_refit", desk.UnitGrants[0].Capability);
            Assert.AreEqual("#88", desk.UnitGrants[0].GranteeLabel);
            Assert.AreEqual("#412", desk.UnitGrants[0].ScopeLabel);
            Assert.IsTrue(desk.UnitGrants[0].Delegable);
            Assert.IsTrue(desk.UnitGrants[0].ReturnOnly);
            Assert.AreEqual("19", desk.GrantsNextAfter);
            Assert.AreEqual("Unit permission is currently allowed.", desk.PermissionCheckNotice);
        }

        [Test]
        public void Sanitizer_ClassifiesCustodyReadOnlyVsMutatingCommands()
        {
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@asset/list"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@asset/show #412"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@vault/list"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@vault/show #7"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@unitgrant/list 19"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@unitgrant/check #412=operate_crew"));

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@asset/transfer #412=org:house_kestrel"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@asset/writeoff #412=loss"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@vault/deposit #55=#7"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@vault/withdraw #55=#7"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@unitgrant/issue #412=#88 operate_crew"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@unitgrant/revoke 19"));
        }

        [Test]
        public void EconomyPanels_DispatchesWaveOFCustodyVaultAndGrantWorkflows()
        {
            var root = new GameObject("WaveOFCustodyHudTestRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var sent = new List<string>();
                hud.OnCommandSubmitted += cmd => sent.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetFleetCustodyOpen(true);
                Assert.IsTrue(panels.IsFleetCustodyOpen);

                // 2-click armed title transfer & 1-click deposit
                panels.SetFleetCustodyInputsForTests("412", "org:house_kestrel", "charter", "12", "7", "covert");
                int beforeXfer = sent.Count;
                Assert.IsTrue(panels.TriggerFleetCustodyActionForTests("transfer"));
                Assert.AreEqual(beforeXfer, sent.Count);
                Assert.IsTrue(panels.TriggerFleetCustodyActionForTests("transfer"));
                Assert.AreEqual("@asset/transfer #412=org:house_kestrel", sent[sent.Count - 1]);

                Assert.IsTrue(panels.TriggerFleetCustodyActionForTests("deposit"));
                Assert.AreEqual("@vault/deposit #412=#7", sent[sent.Count - 1]);

                // Unit grant check + 2-click armed issue
                panels.SetUnitGrantInputsForTests("412", "88", "maintain_refit", delegable: true, returnOnly: true);
                Assert.IsTrue(panels.TriggerFleetCustodyActionForTests("check_grant"));
                Assert.AreEqual("@unitgrant/check #412=maintain_refit delegate", sent[sent.Count - 1]);

                int beforeGrant = sent.Count;
                Assert.IsTrue(panels.TriggerFleetCustodyActionForTests("issue_grant"));
                Assert.AreEqual(beforeGrant, sent.Count);
                Assert.IsTrue(panels.TriggerFleetCustodyActionForTests("issue_grant"));
                Assert.AreEqual("@unitgrant/issue #412=#88 maintain_refit delegate return-only", sent[sent.Count - 1]);

                // Feed authoritative server lines and test vault withdraw + 2-click grant revoke
                panels.IngestTabEchoLines(TradeTerminalTab.History, new[]
                {
                    "#412 M/V Kestrel — org:house_kestrel [Active]",
                    "#7 Main Locker — owner Alice [Active]",
                    "vault #7 \"Main Locker\" — owner Alice [Active]",
                    "  holds #55 (Core Module)",
                    "{\"id\":19,\"revision\":1,\"grantor\":42,\"grantee\":{\"Character\":88},\"capability\":\"maintain_refit\",\"scope\":{\"Units\":{\"units\":[412]}},\"valid_from\":null,\"valid_until\":null,\"delegable\":true,\"recovery\":\"return_only\",\"parent\":{\"PersonalTitle\":{\"unit\":412,\"owner\":42,\"lineage\":{\"journal_seq\":1,\"effect_index\":0}}},\"status\":\"active\"}"
                });

                Assert.AreEqual(1, panels.ParsedFleetAssetCount);
                Assert.AreEqual(1, panels.ParsedFleetVaultCount);
                Assert.AreEqual(1, panels.ParsedUnitGrantCount);

                Assert.IsTrue(panels.ClickCustodyCardButtonForTests("vault_withdraw", "55"));
                Assert.AreEqual("@vault/withdraw #55=#7", sent[sent.Count - 1]);

                int beforeRev = sent.Count;
                Assert.IsTrue(panels.ClickCustodyCardButtonForTests("grant_revoke", "19"));
                Assert.AreEqual(beforeRev, sent.Count);
                Assert.IsTrue(panels.ClickCustodyCardButtonForTests("grant_revoke", "19"));
                Assert.AreEqual("@unitgrant/revoke 19", sent[sent.Count - 1]);

                panels.ResetSessionState();
                Assert.IsFalse(panels.IsFleetCustodyOpen);
                Assert.AreEqual(0, panels.ParsedFleetAssetCount);
                Assert.AreEqual(string.Empty, panels.FleetCustodySummarySnapshot);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
