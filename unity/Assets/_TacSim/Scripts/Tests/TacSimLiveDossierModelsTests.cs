using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// Review T-17: Dedicated unit test coverage for `TacSimLiveDossierModels.cs`
    /// (`LiveSheetDocument`, `LiveVitalsStore`, `LiveUnitChassisView`, track boxes, watermarks).
    /// </summary>
    public sealed class TacSimLiveDossierModelsTests
    {
        [Test]
        public void LiveSheetDocument_DecodesTypedFieldsStaffVisibilityAndFormatsSummary()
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
            Assert.AreEqual("●●●●○ 4/5", byId["gunnery"].FormattedValue);
            Assert.AreEqual("75/100 (75%)", byId["morale"].FormattedValue);
            Assert.AreEqual("Viper", byId["callsign"].FormattedValue);
            Assert.AreEqual("Lieutenant", byId["rank"].FormattedValue);
            Assert.AreEqual("ace, mech", byId["tags"].FormattedValue);
            Assert.AreEqual("[/][X][ ] Hurt (-1)", byId["wounds"].FormattedValue);
            Assert.AreEqual("●●○○○ 2/5", byId["skills.comms"].FormattedValue);
            Assert.AreEqual("●●●○○ 3/5", byId["skills.pilot"].FormattedValue);

            string summary = doc.FormatRichSummary();
            StringAssert.Contains("RULESET SHEET", summary);
            StringAssert.Contains("TACTICS v2", summary);
            StringAssert.Contains("APPROVED", summary);
            StringAssert.Contains("Hurt (-1)", summary);
        }

        [Test]
        public void FormatTrackBoxes_MapsBashingLethalAggravatedAndEmptySlots()
        {
            Assert.AreEqual("/", LiveSheetDocument.TrackBoxGlyph("bashing"));
            Assert.AreEqual("X", LiveSheetDocument.TrackBoxGlyph("lethal"));
            Assert.AreEqual("*", LiveSheetDocument.TrackBoxGlyph("aggravated"));
            Assert.AreEqual(" ", LiveSheetDocument.TrackBoxGlyph(null));
            Assert.AreEqual("[/][X][*][ ] Critical (-2)",
                LiveSheetDocument.FormatTrackBoxes(new List<string> { "bashing", "lethal", "aggravated", null }, "Critical", -2));
            Assert.AreEqual("—", LiveSheetDocument.FormatTrackBoxes(null));
        }

        [Test]
        public void LiveVitalsStore_EnforcesMonotonicRevisionsAndResetWatermarks()
        {
            var store = new LiveVitalsStore();
            var rev5 = JsonNode.Parse(@"{
                ""subject"": { ""id"": ""#10"", ""name"": ""Nadia"" },
                ""revision"": 5,
                ""vitals"": [
                    { ""id"": ""posture"", ""label"": ""Posture"", ""role"": ""readout"", ""state"": ""ok"", ""value"": { ""kind"": ""text"", ""text"": ""Ready"" } },
                    { ""id"": ""hp"", ""label"": ""Hull"", ""role"": ""dominant"", ""state"": ""warn"", ""value"": { ""kind"": ""bounded"", ""current"": 60, ""min"": 0, ""max"": 100 }, ""detail"": ""Armor chipped"" },
                    { ""id"": ""stress"", ""label"": ""Stress"", ""role"": ""track"", ""state"": ""crit"", ""value"": { ""kind"": ""track"", ""boxes"": [""bashing"", ""lethal""], ""level"": ""Shaken"" } }
                ]
            }");
            Assert.IsTrue(store.Apply("tactics.vitals", rev5));
            Assert.AreEqual(1, store.GroupCount);

            // Role sort order: dominant -> track -> readout
            var groups = store.GetOrderedGroups();
            Assert.AreEqual("hp", groups[0].Vitals[0].Id);
            Assert.AreEqual("stress", groups[0].Vitals[1].Id);
            Assert.AreEqual("posture", groups[0].Vitals[2].Id);

            // Stale lower revision for same subject is rejected
            var staleRev3 = JsonNode.Parse(@"{
                ""subject"": { ""id"": ""#10"", ""name"": ""Nadia"" },
                ""revision"": 3,
                ""vitals"": []
            }");
            Assert.IsFalse(store.Apply("tactics.vitals", staleRev3));
            Assert.AreEqual(5, store.GetOrderedGroups()[0].Revision);

            // ResetWatermarks allows next snapshot even with lower revision (reconnect / re-sync)
            store.ResetWatermarks();
            Assert.IsTrue(store.Apply("tactics.vitals", staleRev3));
            Assert.AreEqual(3, store.GetOrderedGroups()[0].Revision);

            // Null clears the feed cleanly
            Assert.IsTrue(store.Apply("tactics.vitals", null));
            Assert.AreEqual(0, store.GroupCount);

            // Re-apply and verify rich summary formatting
            Assert.IsTrue(store.Apply("tactics.vitals", rev5));
            string rich = store.FormatRichSummary(compact: false);
            StringAssert.Contains("VITALS: Nadia", rich);
            StringAssert.Contains("60/100 (60%)", rich);
            StringAssert.Contains("[/][X] Shaken", rich);
            StringAssert.Contains("Armor chipped", rich);
        }

        [Test]
        public void LiveUnitChassisView_DecodesMobilityPlantSectionsComponentsAndCapabilities()
        {
            var raw = JsonNode.Parse(@"{
                ""object"": { ""id"": ""#99"", ""name"": ""Ironclad"" },
                ""revision"": 12,
                ""state"": ""warn"",
                ""record"": ""tacsim.unit.line_tank"",
                ""mobility"": { ""mode"": ""tracked"", ""switching"": { ""to"": ""hull_down"" } },
                ""cells"": [
                    { ""addr"": ""unit/heat"", ""label"": ""Heat"", ""current"": 42, ""min"": 0, ""max"": 100, ""state"": ""warn"" },
                    { ""addr"": ""hull/front"", ""label"": ""Front Armor"", ""current"": 80, ""min"": 0, ""max"": 100, ""state"": ""ok"" }
                ],
                ""sections"": [
                    {
                        ""id"": ""hull"", ""condition"": ""damaged"", ""state"": ""warn"",
                        ""facets"": [ { ""id"": ""front"", ""cells"": [""hull/front""] } ]
                    }
                ],
                ""components"": [
                    { ""id"": ""ac10"", ""definition"": ""autocannon"", ""install"": ""turret"", ""condition"": ""intact"", ""state"": ""ok"" }
                ],
                ""capabilities"": [
                    { ""id"": ""direct_fire"", ""source"": ""ac10"" },
                    { ""id"": ""ecm_suite"", ""source"": ""pod"" }
                ]
            }");

            Assert.IsTrue(LiveUnitChassisView.TryDecode(raw, out var view));
            Assert.AreEqual("#99", view.ObjectId);
            Assert.AreEqual("Ironclad", view.ObjectName);
            Assert.AreEqual("tracked", view.MobilityMode);
            Assert.AreEqual("hull_down", view.SwitchingTo);
            Assert.AreEqual(2, view.Cells.Count);
            Assert.AreEqual(1, view.Sections.Count);
            Assert.AreEqual(1, view.Components.Count);
            Assert.AreEqual(2, view.Capabilities.Count);

            string summary = view.FormatRichSummary();
            StringAssert.Contains("UNIT CHASSIS: Ironclad", summary);
            StringAssert.Contains("tracked -› hull_down", summary);
            StringAssert.Contains("Heat 42/100", summary);
            StringAssert.Contains("front:80/100", summary);
            StringAssert.Contains("ac10 (turret)", summary);
            StringAssert.Contains("direct_fire, ecm_suite", summary);
        }
    }
}
