using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimCharterContractAuditTests
    {
        [Test]
        public void CharterContractAudit_FlagsInvertedFareBandAndEmptyDuties_AndRepairs()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.passengers.broken"", ""version"": 1 },
                ""entries"": {
                    ""npc.nadia"": { ""kind"": ""npc"", ""def"": { ""name"": ""Nadia"", ""profile"": { ""command_refs"": [] } } },
                    ""passenger.nadia"": {
                        ""kind"": ""passenger"",
                        ""def"": { ""npc"": ""npc.nadia"", ""origin"": ""ceres"", ""destination"": ""ceres"", ""opening_fare_minor"": 60000, ""max_fare_minor"": 40000, ""funding_minor"": 30000 }
                    },
                    ""npc.ilya"": { ""kind"": ""npc"", ""def"": { ""name"": ""Ilya"", ""profile"": { ""command_refs"": [] } } },
                    ""crew.ilya"": { ""kind"": ""crew_offer"", ""def"": { ""npc"": ""npc.ilya"", ""terms"": { ""schema"": 1, ""port"": ""ceres"", ""duties"": [] } } }
                }
            }");

            var rep = TacSimCharterContractAuditModel.Audit(doc);
            Assert.That(rep.CrewCount, Is.EqualTo(1));
            Assert.That(rep.PassengerCount, Is.EqualTo(1));
            Assert.That(rep.Findings.Exists(f => f.Code == "SAME_ORIGIN_DESTINATION"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "INVERTED_FARE_BAND"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "UNFUNDED_MAX_FARE"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "EMPTY_CREW_DUTIES"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "MISSING_CHARTER_COMMAND"), Is.True);

            var fixedDoc = TacSimCharterContractAuditModel.Repair(doc, out int fixedCount);
            Assert.That(fixedCount, Is.GreaterThanOrEqualTo(5));
            var after = TacSimCharterContractAuditModel.Audit(fixedDoc);
            Assert.That(after.ErrorCount, Is.EqualTo(0));
            Assert.That(after.WarningCount, Is.EqualTo(0));
        }
    }
}
