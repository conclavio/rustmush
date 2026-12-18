using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimUnitDesignerTests
    {
        private static JsonNode SampleDrayDoc()
        {
            return JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.dray"", ""version"": 5, ""kind"": ""rules_definition"", ""requires"": [] },
                ""entries"": {
                    ""tacsim.unit.dray"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Dray-class bulk hauler"",
                            ""class"": ""hauler"",
                            ""sections"": [
                                { ""id"": ""hull"", ""facets"": [{ ""id"": ""front"", ""armor"": 120 }, { ""id"": ""rear"", ""armor"": 60 }], ""internals"": 600, ""consequences"": [{ ""kind"": ""destroy_unit"" }] },
                                { ""id"": ""hold"", ""facets"": [{ ""id"": ""left"", ""armor"": 60 }, { ""id"": ""right"", ""armor"": 60 }], ""internals"": 400, ""consequences"": [{ ""kind"": ""slow"" }] }
                            ],
                            ""components"": [
                                { ""id"": ""power"", ""section"": ""hull"", ""role"": { ""kind"": ""power"", ""plant"": ""tacsim.plant.hauler_mk1"" } }
                            ],
                            ""logistics"": {
                                ""dry_mass_t"": 240,
                                ""berths"": 2,
                                ""payload_ceiling_kg"": 181000,
                                ""stowage"": {
                                    ""propellant"": { ""accepts"": [""stow.propellant""], ""limits"": { ""si.mass_kg"": 80000 } }
                                },
                                ""drive"": { ""class"": ""coast_hauler"", ""law"": { ""flip"": { ""accel_mg"": 1000, ""exhaust_kms"": 26833, ""landing_accel_mg"": 50 } } }
                            },
                            ""interior"": {
                                ""space"": ""airlock"",
                                ""store"": ""stowage"",
                                ""rooms"": [
                                    { ""id"": ""airlock"", ""name"": ""Airlock"", ""kind"": ""walkable"", ""short_desc"": ""Lock."" },
                                    { ""id"": ""bridge"", ""name"": ""Bridge"", ""kind"": ""walkable"", ""short_desc"": ""Bridge."" }
                                ],
                                ""exits"": [{ ""from"": ""airlock"", ""to"": ""bridge"", ""names"": [""Bridge <U>;u"", ""Airlock <D>;d""] }]
                            }
                        }
                    }
                }
            }");
        }

        [Test]
        public void UnitDesignerModel_ComputesTsiolkovskyPhysicsValidatesAndMutates()
        {
            var doc = SampleDrayDoc();
            var model = TacSimUnitDesignerModel.Parse(doc);
            Assert.IsNotNull(model);
            Assert.IsTrue(model.IsShip);
            Assert.AreEqual(300, model.TotalArmor);
            Assert.AreEqual(1000, model.TotalInternals);
            Assert.AreEqual(0, TacSimUnitDesignerModel.Validate(model).Count);

            var perf = TacSimUnitDesignerModel.ComputeShipPerformance(model);
            Assert.IsTrue(perf.HasDrive);
            Assert.Greater(perf.LoadedDeltaVKms, 5000.0);
            Assert.IsTrue(perf.CeresStickneyDays.HasValue);
            Assert.That(perf.CeresStickneyDays.Value, Is.InRange(4.0, 6.0));

            doc = TacSimUnitDesignerModel.AdjustSectionArmor(doc, "hull", 20);
            doc = TacSimUnitDesignerModel.AddComponent(doc, "dorsal_laser", "hull", "weapon", "tacsim.weapon.laser_mk1");
            doc = TacSimUnitDesignerModel.UpdateShipDrive(doc, 260.0, 2000.0, null);
            doc = TacSimUnitDesignerModel.AddInteriorRoom(doc, "Medbay", "bridge", out string roomId);
            Assert.AreEqual("medbay", roomId);

            var updated = TacSimUnitDesignerModel.Parse(doc);
            Assert.AreEqual(340, updated.TotalArmor);
            Assert.AreEqual(2, updated.Components.Count);
            Assert.AreEqual(2000.0, updated.AccelMg);
            Assert.AreEqual(3, updated.InteriorRooms.Count);
            Assert.AreEqual(0, TacSimUnitDesignerModel.Validate(updated).Count);
        }

        [Test]
        public void ContentStudioModal_MountsUnitDesignerViewAndMutatesLiveShipPack()
        {
            var go = new GameObject("StudioUnitModalTest");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                using (var ws = new MushWsClient())
                {
                    modal.BindClient(ws);
                    modal.SelectTab(ContentStudioTab.Units);
                    modal.SetStudioOpen(true);
                    ws.TryDequeueOutbound(out _);

                    ulong readId = modal.RequestRead("tacsim.pack.dray");
                    ws.TryDequeueOutbound(out _);
                    var docPayload = JsonNode.NewObject();
                    docPayload["status"] = JsonNode.FromString("document");
                    docPayload["id"] = JsonNode.FromString("tacsim.pack.dray");
                    docPayload["repo_path"] = JsonNode.FromString("units/dray.json");
                    docPayload["content"] = SampleDrayDoc();
                    var outer = JsonNode.NewObject();
                    outer["service"] = JsonNode.FromString("content_studio");
                    outer["result"] = docPayload;
                    var envData = JsonNode.NewObject();
                    envData["id"] = JsonNode.FromLong((long)readId);
                    envData["result"] = outer;

                    ws.InjectSyntheticEnvelope(new MushEnvelope
                    {
                        Seq = 1,
                        EventType = "invoke_result",
                        Data = envData,
                    });
                    ws.PumpMainThread();

                    Assert.IsNotNull(modal.UnitDesignerView);
                    Assert.IsTrue(modal.UnitDesignerView.Root.activeSelf);
                    Assert.AreEqual(300, modal.UnitDesignerView.CurrentModel.TotalArmor);

                    modal.UnitDesignerView.AdjustSelectedSectionArmor(20);
                    Assert.AreEqual(340, modal.UnitDesignerView.CurrentModel.TotalArmor);
                    Assert.AreEqual(1, modal.Workspace.Count);

                    modal.UnitDesignerView.TriggerAddInteriorCompartment();
                    Assert.AreEqual(3, modal.UnitDesignerView.CurrentModel.InteriorRooms.Count);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
