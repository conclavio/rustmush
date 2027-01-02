using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The sheet of a character as the server sends it (`LiveSheetDocument`), by the schema in the frame.
    /// </summary>
    public sealed class TacSimLiveDossierModelsTests
    {
        [Test]
        public void LiveSheetDocument_DecodesTypedFieldsAndStaffVisibility()
        {
            Assert.IsFalse(LiveSheetDocument.TryDecode(null, out _));
            Assert.IsFalse(LiveSheetDocument.TryDecode(JsonNode.Parse(@"{""schema"":{}}"), out _));

            var raw = JsonNode.Parse(@"{
                ""target"": ""#42"",
                ""approved"": { ""state"": ""approved"", ""approved"": true },
                ""schema"": {
                    ""ruleset"": ""tactics"",
                    ""version"": 2,
                    ""sections"": [
                        {
                            ""id"": ""core"",
                            ""label"": ""Core Profile"",
                            ""layout"": { ""grid"": { ""cols"": 2 } },
                            ""fields"": [
                                { ""id"": ""gunnery"", ""label"": ""Gunnery"", ""ty"": { ""kind"": ""dots"", ""max"": 5 } },
                                { ""id"": ""morale"", ""label"": ""Morale"", ""ty"": { ""kind"": ""number"", ""min"": 0, ""max"": 100 } },
                                { ""id"": ""callsign"", ""label"": ""Callsign"", ""ty"": { ""kind"": ""text"" } },
                                { ""id"": ""rank"", ""label"": ""Rank"", ""ty"": { ""kind"": ""enum"" } },
                                { ""id"": ""tags"", ""label"": ""Tags"", ""ty"": { ""kind"": ""list"" } },
                                {
                                    ""id"": ""wounds"", ""label"": ""Wounds"",
                                    ""ty"": {
                                        ""kind"": ""track"",
                                        ""levels"": [
                                            { ""id"": ""bruised"", ""label"": ""Bruised"", ""penalty"": 0 },
                                            { ""id"": ""hurt"", ""label"": ""Hurt"", ""penalty"": -1 }
                                        ]
                                    }
                                },
                                { ""id"": ""skills"", ""label"": ""Skills"", ""ty"": { ""kind"": ""map"", ""value"": { ""kind"": ""dots"", ""max"": 5 } } },
                                { ""id"": ""gm_note"", ""label"": ""GM Note"", ""staff_only"": true, ""ty"": { ""kind"": ""text"" } },
                                { ""id"": ""gm_secret"", ""label"": ""GM Secret"", ""staff_only"": true, ""ty"": { ""kind"": ""text"" } }
                            ]
                        }
                    ]
                },
                ""data"": {
                    ""gunnery"": 4,
                    ""morale"": 75,
                    ""callsign"": ""  Viper  "",
                    ""rank"": ""lieutenant"",
                    ""tags"": [""ace"", ""mech""],
                    ""wounds"": [""bashing"", ""lethal"", null],
                    ""skills"": { ""pilot"": 3, ""comms"": 2 },
                    ""gm_note"": ""Veteran""
                }
            }");

            Assert.IsTrue(LiveSheetDocument.TryDecode(raw, out var doc));
            Assert.AreEqual("#42", doc.Target);
            Assert.AreEqual("tactics", doc.Ruleset);
            Assert.AreEqual(2, doc.Version);
            Assert.IsTrue(doc.Approved);
            Assert.AreEqual(1, doc.Sections.Count);
            Assert.AreEqual("grid", doc.Sections[0].Layout);

            // gm_secret omitted from data -> hidden because staff_only; gm_note present -> shown
            var byId = new Dictionary<string, LiveSheetFieldEntry>();
            foreach (var f in doc.Sections[0].Fields) byId[f.Id] = f;
            Assert.IsFalse(byId.ContainsKey("gm_secret"));
            Assert.IsTrue(byId["gm_note"].StaffOnly);
            Assert.AreEqual((4, 5, "4"), (byId["gunnery"].Value, byId["gunnery"].Most, byId["gunnery"].Says));
            Assert.AreEqual((75, 0, "75"), (byId["morale"].Value, byId["morale"].Most, byId["morale"].Says));
            Assert.AreEqual(((int?)null, 0, "Viper"), (byId["callsign"].Value, byId["callsign"].Most, byId["callsign"].Says));
            Assert.AreEqual((3, 5, "3"), (byId["skills.pilot"].Value, byId["skills.pilot"].Most, byId["skills.pilot"].Says));
            Assert.AreEqual("Lieutenant", byId["rank"].Says);
            Assert.AreEqual("ace, mech", byId["tags"].Says);
            Assert.AreEqual("[/][X][ ] Hurt (-1)", byId["wounds"].Says);
            Assert.AreEqual((2, 5, "2"), (byId["skills.comms"].Value, byId["skills.comms"].Most, byId["skills.comms"].Says));
        }
    }
}
