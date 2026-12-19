using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimResourceToolAuditTests
    {
        [Test]
        public void ResourceTableAudit_FlagsDuplicatesAndOrphans_AndNormalizesCodes()
        {
            var doc = JsonNode.Parse(@"{
                ""version"": 1,
                ""resources"": [
                    { ""id"": ""tacsim.metals"", ""family"": ""metals"", ""code"": ""met"", ""label"": ""Metals"", ""scale"": 0 },
                    { ""id"": ""tacsim.volatiles"", ""family"": ""volatiles"", ""code"": ""MET"", ""label"": ""Volatiles"", ""scale"": 0 }
                ]
            }");
            var goods = new List<StudioGoodEntry> { new StudioGoodEntry { Id = "metals", Family = "metals", ReferenceMajor = 200 } };

            var rep = TacSimResourceToolAuditModel.AuditResourceTable(doc, goods);
            Assert.That(rep.ResourceCount, Is.EqualTo(2));
            Assert.That(rep.CoveredFamilyCount, Is.EqualTo(1));
            Assert.That(rep.OrphanFamilyCount, Is.EqualTo(1));
            Assert.That(rep.Findings.Exists(f => f.Code == "DUPLICATE_RESOURCE_CODE"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "INVALID_RESOURCE_CODE"), Is.True);

            var fixedDoc = TacSimResourceToolAuditModel.NormalizeResourceCodes(doc, out int fixedCount);
            Assert.That(fixedCount, Is.EqualTo(2));
            var after = TacSimResourceToolAuditModel.AuditResourceTable(fixedDoc, goods);
            Assert.That(after.ErrorCount, Is.EqualTo(0));
        }

        [Test]
        public void ToolSortieAnalysis_ComputesBatteryAndScannerMetrics_AndRepairsBounds()
        {
            var bat = JsonNode.Parse(@"{
                ""version"": 1, ""id"": ""tacsim.tool.battery_mk1"", ""label"": ""Mk1 rig battery"",
                ""role"": { ""battery"": { ""capacity_cu"": 100000, ""bay_recharge_cu_per_ic_hour"": 50000, ""drive_cu_per_nominal_cell"": 15, ""reserve_permille"": 400 } }
            }");
            var batRep = TacSimResourceToolAuditModel.AnalyzeToolSortie(bat);
            Assert.That(batRep.UsableCapacityCu, Is.EqualTo(60000L));
            Assert.That(batRep.Findings.Exists(f => f.Code == "RESERVE_TOO_HIGH"), Is.True);
            var batFixed = TacSimResourceToolAuditModel.NormalizeToolSortieParams(bat, out int bFix);
            Assert.That(bFix, Is.EqualTo(1));
            Assert.That(TacSimResourceToolAuditModel.AnalyzeToolSortie(batFixed).UsableCapacityCu, Is.EqualTo(75000L));

            var scan = JsonNode.Parse(@"{
                ""version"": 1, ""id"": ""tacsim.tool.scanner_mk1"", ""label"": ""Mk1 survey mast"",
                ""role"": { ""scanner"": { ""scan_s"": 600, ""scan_radius_cells"": 48, ""mast_cm"": 250, ""scan_cu"": 1000, ""sound_s"": 1200, ""sound_radius_cells"": 16, ""quiet_radius_cells"": 24, ""sound_cu"": 2000 } }
            }");
            var scanRep = TacSimResourceToolAuditModel.AnalyzeToolSortie(scan);
            Assert.That(scanRep.ScanSideM, Is.EqualTo(970));
            Assert.That(scanRep.Findings.Exists(f => f.Code == "QUIET_EXCEEDS_SOUND_RADIUS"), Is.True);
            var scanFixed = TacSimResourceToolAuditModel.NormalizeToolSortieParams(scan, out int sFix);
            Assert.That(sFix, Is.EqualTo(1));
            Assert.That(TacSimResourceToolAuditModel.AnalyzeToolSortie(scanFixed).ErrorCount, Is.EqualTo(0));
        }
    }
}
