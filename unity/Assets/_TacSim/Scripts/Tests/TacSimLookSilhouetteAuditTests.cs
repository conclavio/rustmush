using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimLookSilhouetteAuditTests
    {
        [Test]
        public void LookSilhouetteAudit_DetectsOffCenterAndEmptyFrame_AndAutoCenters()
        {
            var doc = JsonNode.Parse(@"{
                ""id"": ""test_tank"",
                ""label"": ""Test Tank"",
                ""short"": ""TNK"",
                ""size_cm"": [500, 300],
                ""doll"": {
                    ""view"": ""top"",
                    ""legend"": { ""F"": [""hull"", ""front""] },
                    ""rows"": [
                        ""FF........"",
                        ""FF........"",
                        "".........."",
                        "".........."",
                        "".........."",
                        ""..........""
                    ]
                },
                ""sprites"": {
                    ""size"": [8, 8],
                    ""anchor"": [4, 7],
                    ""palette"": { ""s"": ""steel"", ""d"": ""steel-dark"" },
                    ""facings"": {
                        ""front"": { ""still"": [""ss......"",""sd......"",""........"",""........"",""........"",""........"",""........"",""........""], ""moving"": [] },
                        ""rear"":  { ""still"": [""........"",""........"",""........"",""........"",""........"",""........"",""........"",""........""], ""moving"": [] },
                        ""right"": { ""still"": [""..ss...."",""..sd...."",""........"",""........"",""........"",""........"",""........"",""........""], ""moving"": [] }
                    }
                }
            }");

            var rep = TacSimLookSilhouetteAuditModel.Audit(doc);
            Assert.That(rep.HasDoll, Is.True);
            Assert.That(rep.HasSprites, Is.True);
            Assert.That(rep.TeamPixelSharePct, Is.EqualTo(0));
            Assert.That(rep.Findings.Exists(f => f.Code == "OFF_CENTER_DOLL"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "OFF_CENTER_SPRITE"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "EMPTY_SPRITE_FRAME"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "LOW_TEAM_LIVERY_SHARE"), Is.True);

            var centered = TacSimLookSilhouetteAuditModel.AutoCenterLookFrames(doc, out int fixedCount);
            Assert.That(fixedCount, Is.GreaterThanOrEqualTo(2));
            var after = TacSimLookSilhouetteAuditModel.Audit(centered);
            Assert.That(after.DollOffsetX, Is.EqualTo(0));
            Assert.That(after.DollOffsetY, Is.EqualTo(0));
            Assert.That(after.Findings.Exists(f => f.Code == "OFF_CENTER_DOLL"), Is.False);
            Assert.That(after.Findings.Exists(f => f.Code == "OFF_CENTER_SPRITE"), Is.False);
        }
    }
}
