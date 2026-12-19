using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimStudioParityRegressionTests
    {
        [Test]
        public void DuelSim_MatchesBeamArmorOverflowAndCatalogTargetUnit()
        {
            // B-131: crates/tacsim/src/arena/damage.rs:1026-1047 (200 permille beam vs armor)
            TacSimCombatDuelModel.ResolveEngineHitDamage(100, 120, true, out int spent1, out int over1);
            Assert.AreEqual(24, spent1);
            Assert.AreEqual(0, over1);

            TacSimCombatDuelModel.ResolveEngineHitDamage(10, 120, true, out int spent2, out int over2);
            // used = floor((10*1000 + 199) / 200) = 50 -> overflow = 120 - 50 = 70
            Assert.AreEqual(10, spent2);
            Assert.AreEqual(70, over2);

            var attacker = new UnitShipModel { UnitId = "attacker", Label = "Attacker" };
            attacker.Sections.Add(new UnitSectionInfo { Id = "hull", Internals = 200 });
            attacker.Sections[0].Facets.Add(new UnitFacetArmor { Id = "front", Armor = 300 });
            attacker.Components.Add(new UnitComponentInfo { Id = "gun", RoleKind = "weapon", RefId = "tacsim.weapon.cannon_105" });

            var target = new UnitShipModel { UnitId = "custom_target", Label = "Custom Hull" };
            target.Sections.Add(new UnitSectionInfo { Id = "hull", Internals = 300 });
            target.Sections[0].Facets.Add(new UnitFacetArmor { Id = "front", Armor = 500 });
            target.Sections[0].Facets.Add(new UnitFacetArmor { Id = "left", Armor = 220 });
            target.Sections[0].Facets.Add(new UnitFacetArmor { Id = "right", Armor = 260 });
            target.Silhouettes.Add(new UnitSilhouetteBand { Band = "left", WidthCm = 800, HeightCm = 300 });

            var res = TacSimCombatDuelModel.SimulateUnitDuel(attacker, "line_tank", 1000.0, "side", null, target);
            Assert.AreEqual("Custom Hull", res.TargetLabel);
            Assert.AreEqual(240, res.TargetArmor); // avg(220, 260)
            Assert.AreEqual(300, res.TargetInternals);
            Assert.Greater(res.Weapons[0].HitProbPct, 0);
            Assert.LessOrEqual(res.Weapons[0].HitProbPct, 95);
        }

        [Test]
        public void SpaceMountBallistics_UsesLorentzianFalloffInWholeKm()
        {
            // B-136: crates/tacsim/src/definitions/space_mount.rs:165 -> floor(base * R0^2 / (R0^2 + R^2))
            var laser = JsonNode.Parse(@"{
              ""label"": ""Turret Laser"",
              ""family"": {
                ""laser"": {
                  ""base_damage"": 30,
                  ""falloff_half_m"": 25000,
                  ""max_range_m"": 100000,
                  ""defence_range_m"": 50000,
                  ""heat_per_shot_permille"": 140,
                  ""modes"": { ""offence"": { ""cycle_ms"": 5000 }, ""defence"": { ""cycle_ms"": 5000 } }
                }
              }
            }");
            var rep = TacSimSpaceMountBallisticsModel.Analyze(laser);
            // R=25km: floor(30 * 625 / 1250) = 15; R=50km: floor(30 * 625 / 3125) = 6; R=100km: floor(30 * 625 / 10625) = 1
            var at25 = rep.Envelope.Find(p => p.RangeKm == 25);
            var at50 = rep.Envelope.Find(p => p.RangeKm == 50);
            var at100 = rep.Envelope.Find(p => p.RangeKm == 100);
            Assert.AreEqual(15.0, at25.NumericValue, 0.001);
            Assert.AreEqual(6.0, at50.NumericValue, 0.001);
            Assert.AreEqual(1.0, at100.NumericValue, 0.001);
        }

        [Test]
        public void SensorEwMatrix_MatchesPerceptionFloorAndTwoPodAttenuationBudget()
        {
            // B-136: perception.rs:541-558 & 1461-1462
            // 150 * 150 / 1000 = 22 (floor), + 75 filter = 97 permille -> floor(540 * 97 / 1000) = 52 m
            // 2-pod attenuation cost = 50, minus 25 filter recovery = 25 effective cost -> 40 - 25 = 15 < 25 light woods -> false!
            var jammer = JsonNode.Parse(@"{ ""label"": ""Mk1 Jammer"", ""jamming"": { ""radius_cells"": 6, ""attenuation_cost"": 25, ""signature_permille"": 150 } }");
            var jRep = TacSimSensorEwMatrixModel.Analyze(jammer);
            Assert.AreEqual(52, jRep.BurnThroughTwoPodsRangeM);
            Assert.IsFalse(jRep.Scenarios.Find(s => s.Id == "jam2_filter").LightWoodsPierced);

            var filter = JsonNode.Parse(@"{ ""label"": ""Mk1 Filter"", ""emission"": { ""attenuation_recovery"": 25, ""signature_recovery_permille"": 75 } }");
            var fRep = TacSimSensorEwMatrixModel.Analyze(filter);
            Assert.AreEqual(52, fRep.BurnThroughTwoPodsRangeM);
            Assert.IsFalse(fRep.Scenarios.Find(s => s.Id == "jam2_rec").LightWoodsPierced);

            var sight = JsonNode.Parse(@"{ ""label"": ""Mk1 Sight"", ""max_range_cells"": 60, ""max_attenuation"": 40, ""signature"": [{ ""class"": ""ground"", ""moving_permille"": 1000, ""stopped_permille"": 900 }] }");
            var sRep = TacSimSensorEwMatrixModel.Analyze(sight);
            Assert.AreEqual(52, sRep.BurnThroughTwoPodsRangeM);
            Assert.IsFalse(sRep.Scenarios.Find(s => s.Id == "jam2_filter").LightWoodsPierced);
        }

        [Test]
        public void GoodsAudit_SkipsHullKitsWithoutWritingFakeMassOrVolume()
        {
            // B-135: shipped goods.json has 17 hull kits with class="kit", stowage="stow.kit", measures={}
            var doc = JsonNode.Parse(@"{
              ""goods"": [
                { ""id"": ""kit_dray"", ""label"": ""Dray Hull Kit"", ""class"": ""kit"", ""stowage"": ""stow.kit"", ""measures"": {}, ""reference_major"": 1 },
                { ""id"": ""metals"", ""label"": ""Metals"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": ""1000"", ""si.volume_l"": 400 }, ""reference_major"": 120 }
              ]
            }");
            var rep = TacSimGoodsAuditModel.Audit(doc);
            Assert.IsFalse(rep.Findings.Exists(f => f.GoodId == "kit_dray"));
            // B-149: string "1000" must NOT be coerced to number -> flags INVALID_MEASURES on metals
            Assert.IsTrue(rep.Findings.Exists(f => f.GoodId == "metals" && f.Code == "INVALID_MEASURES"));

            var repaired = TacSimGoodsAuditModel.RepairInvalidMeasures(doc, out int fixedCount);
            Assert.AreEqual(1, fixedCount);
            Assert.IsTrue(repaired["goods"][0]["measures"]["si.mass_kg"].IsNull);
            Assert.AreEqual(1000L, repaired["goods"][1]["measures"]["si.mass_kg"].AsLong());
        }

        [Test]
        public void MindScript_RejectsNonexistentLegacyCallsAndFlagsUnknownFunctions()
        {
            // B-137: removed move_to/stop/scan/mine/dock/undock/say/hail and flags unknown free calls
            string script = "fn think(v, c) {\n    move_to(1, 2);\n    bogus_call();\n    lock(v.lock);\n    let x = abs(-3);\n    stock::think(v, c, #{});\n}\n";
            var res = TacSimMindScriptModel.Analyze(script);
            Assert.IsFalse(res.ApiCalls.Contains("move_to"));
            Assert.IsTrue(res.ApiCalls.Contains("lock"));
            CollectionAssert.AreEquivalent(new[] { "move_to", "bogus_call" }, res.UnknownCalls);
            Assert.IsTrue(res.Warnings.Exists(w => w.Contains("Unknown host function")));
        }

        [Test]
        public void CorridorNetworkAudit_SkipsInterBodyDurationSymmetrizeAndVoyageCapsIntake()
        {
            // B-132 & B-133
            var doc = JsonNode.Parse(@"{
              ""entries"": {
                ""ceres"": { ""kind"": ""body"", ""def"": { ""orbit_au"": 2.77, ""phase_deg_at_epoch"": 320 } },
                ""phobos"": { ""kind"": ""body"", ""def"": { ""orbit_au"": 1.54, ""phase_deg_at_epoch"": 110 } },
                ""ceres_freeport"": { ""kind"": ""location"", ""def"": { ""label"": ""Ceres"", ""body"": ""ceres"" } },
                ""stickney_yards"": { ""kind"": ""location"", ""def"": { ""label"": ""Stickney"", ""body"": ""phobos"" } },
                ""p_c"": { ""kind"": ""port"", ""def"": { ""location"": ""ceres_freeport"", ""venue"": ""ceres"", ""orgs"": [{ ""id"": ""o"", ""capital_major"": 200000 }], ""vendors"": [{ ""org"": ""o"", ""asks"": [{ ""good"": ""propellant"", ""price_major"": 40 }, { ""good"": ""provisions"", ""price_major"": 10 }, { ""good"": ""metals"", ""price_major"": 100 }], ""bids"": [] }] } },
                ""p_s"": { ""kind"": ""port"", ""def"": { ""location"": ""stickney_yards"", ""venue"": ""stickney"", ""orgs"": [{ ""id"": ""o"", ""capital_major"": 200000 }], ""vendors"": [{ ""org"": ""o"", ""asks"": [{ ""good"": ""propellant"", ""price_major"": 40 }, { ""good"": ""provisions"", ""price_major"": 10 }], ""bids"": [{ ""good"": ""metals"", ""price_major"": 200, ""intake"": 30 }] }] } },
                ""r_fwd"": { ""kind"": ""route"", ""def"": { ""from"": ""ceres_freeport"", ""to"": ""stickney_yards"", ""legs"": [{ ""to"": ""stickney_yards"", ""base_s"": 100000 }], ""propellant"": 0 } },
                ""r_rev"": { ""kind"": ""route"", ""def"": { ""from"": ""stickney_yards"", ""to"": ""ceres_freeport"", ""legs"": [{ ""to"": ""ceres_freeport"", ""base_s"": 300000 }], ""propellant"": 0 } }
              }
            }");
            var audit = TacSimCorridorNetworkAuditModel.Audit(doc);
            Assert.AreEqual(0, audit.AsymmetricPairs.Count);

            var goods = new List<StudioGoodEntry> { new StudioGoodEntry { Id = "metals", Label = "Metals", Stowage = "stow.bulk" } };
            goods[0].Measures["si.mass_kg"] = 1000.0;
            goods[0].Measures["si.volume_l"] = 1000.0;
            var arb = TacSimCorridorArbitrageModel.ComputeCorridorArbitrage(doc, goods);
            Assert.AreEqual(1, arb.Count);
            Assert.AreEqual(3000L, arb[0].FullHoldProfitCr); // capped by intake=30 * (200-100)
            Assert.Less(arb[0].RouteDays, 10.0); // inter-body sky flip-burn (~5.8d), not base_s

            var voy = TacSimCorridorVoyageModel.Simulate(doc, goods, "dray");
            Assert.AreEqual(30, voy.BestLeg.UnitsLoaded); // capped by intake=30
        }

        [Test]
        public void TwinParity_SpeechBudget4096_DynamicLuminance_AndInvariantCulture()
        {
            // B-149: Speech Style budget = 4096
            var budgets = TacSimQuestNpcGraphModel.ComputeNpcByteBudgets(new StudioNpcModel { SpeechStyle = new string('a', 600) });
            var speech = budgets.Find(b => b.Label == "Speech Style");
            Assert.AreEqual(4096, speech.MaxBytes);
            Assert.IsFalse(speech.Over);

            // B-149: Dynamic luminance from ResolveMaterialColor("cobalt") matches Web relativeLuminance
            var look = JsonNode.Parse(@"{
              ""sprites"": {
                ""size"": [4, 4],
                ""palette"": { ""#"": ""black"", ""S"": ""steel"" },
                ""facings"": {
                  ""front"": { ""still"": [""...."", "".#S."", "".#S."", ""....""] }
                }
              }
            }");
            var lRep = TacSimLookSilhouetteAuditModel.Audit(look);
            // Web: #11161f -> 0.0846, #7d8b9e -> 0.5388 => span = 0.45
            Assert.AreEqual(0.45, lRep.LuminanceSpan, 0.01);

            // B-149: InvariantCulture formatting under comma-decimal culture
            var prevCulture = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
                var fleet = new List<StudioUnitCatalogEntry>
                {
                    new StudioUnitCatalogEntry { UnitId = "u1", Label = "Light", UnitClass = "armour", TotalArmor = 100, TotalInternals = 100, WeaponCount = 1 },
                    new StudioUnitCatalogEntry { UnitId = "u2", Label = "Light2", UnitClass = "armour", TotalArmor = 100, TotalInternals = 100, WeaponCount = 1 },
                    new StudioUnitCatalogEntry { UnitId = "u3", Label = "Heavy", UnitClass = "armour", TotalArmor = 250, TotalInternals = 100, WeaponCount = 1 },
                };
                var fRep = TacSimFleetBalanceModel.BuildReport(fleet, null);
                var heavy = fRep.Rows.Find(r => r.UnitId == "u3");
                Assert.IsTrue(heavy.Anomalies.Exists(a => a.Contains("2.5x")));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prevCulture;
            }
        }
    }
}
