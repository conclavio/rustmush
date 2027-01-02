using System;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Space;
using TacSim.UI;
using UnityEngine;
using static TacSim.Tests.DossierShipRig;

namespace TacSim.Tests
{
    /// <summary>The page `Space fit` of the dossier: what the helm has in an encounter, and else the record of the ship bay.</summary>
    [TestFixture]
    internal sealed class TacSimSpaceFitTests
    {
        private static void With(string id, Action<DossierShipRig> check, Action<ScreenStage> more = null)
        {
            using var rig = new DossierShipRig(id, more, plays: true);
            check(rig);
        }

        private static JsonNode RowOf(ScreenStage stage) => stage.Server.Frames["port.fleet"]["hulls"]["rows"][0];
        private static JsonNode BayOf(ScreenStage stage) => stage.Server.Frames["port.industry"]["bay"]["rows"][0];
        private static Action<ScreenStage> Cockpit(Action<JsonNode> change) => stage => change(stage.Server.Frames["space.cockpit"]);

        /// <summary>What a cockpit reads on the page.</summary>
        private static string Live(string cockpit)
        {
            var root = new GameObject("FitRoot");
            try
            {
                var space = root.AddComponent<SpaceFlightController>();
                space.ApplyCockpitWithOrders(JsonNode.Parse(cockpit));
                var sheet = TacSimSpaceFitRows.Live(space);
                string Cell(TacSimKitCell cell) => cell == null ? null : string.Join(" ", new[] { cell.Words, cell.Unit, cell.Second }.Where(words => words != null));
                return string.Join("\n", sheet.Figures.Select(one => $"{one.Name}: {one.Words}").Concat(sheet.Left.Concat(sheet.Right).Select(row => row.Group ?? row.Says ?? string.Join(" | ", row.Cells.Select(Cell).Where(words => words != null)))));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // ---- Live ---------------------------------------------------------------------------------------------------------------

        [Test]
        public void InAnEncounterTheHelmTells_AndNothingOfTheOneThatIsLocked() => With("sheet-space-fit", rig =>
        {
            foreach (string line in new[] { TacSimSpaceFitRows.FromHelm, "91%", "Combat", "by hand", "Radiator", "Drive", "a patch is being made, 18 s", "a patch follows the one on the drive, 48 s in all", "Upper laser", "Lower point-defense guns", "2,000" }) StringAssert.Contains(line, rig.Words);
            string page = Regex.Replace(rig.Words, @"\s+", " ");
            Assert.IsFalse(Regex.IsMatch(page, @"picket|interdictor|lock|\bkm\b|17,?273|\b20\b|damage\b|pulse|offen|range|intact|whole", RegexOptions.IgnoreCase), page);
            StringAssert.DoesNotContain(TacSimSpaceFitRows.FromBay, rig.Words);
            Assert.IsNull(rig.ButtonOf(TacSimSpaceFitPage.LinkId));
        });

        [Test]
        public void EachFigureStandsOnlyWhenTheHelmHasIt()
        {
            Assert.AreEqual("Systems\nIts systems are not told to you.\nGuns\nIts guns are not told to you.", Live(@"{""mode"":""bubble""}"));
            StringAssert.Contains(TacSimSpaceFitRows.FaultsNotTold, Live(@"{""mode"":""bubble"",""damaged_subsystems"":null,""crits"":[]}"));
            StringAssert.Contains(TacSimSpaceFitRows.NoFault, Live(@"{""mode"":""bubble"",""crits"":[]}"));
            Assert.AreEqual("Hull: 40%\nEmissions: Standard\nPoint defense: auto\nDecoys: 0\nSystems\nNo system is damaged.\nGuns\nThe ship has no guns.",
                Live(@"{""mode"":""bubble"",""hull_pct"":40,""emcon"":""STD"",""pdc_mode"":""AUTO"",""decoys_remaining"":0,""damaged_subsystems"":[],""fire"":{""mounts"":[]}}"));
        }

        [Test]
        public void FaultsPatchesAndGunsHaveTheirStates() => Assert.AreEqual(
            "Systems\nPoint defense a patch holds | damaged\nSensors | damaged\nGuns\nUpper laser | ready\nLower laser | too hot\nUpper point-defense guns | 0 rounds | empty\nBow torpedo tubes | 4 of 6 torpedoes | loading, 3 s\nSpinal gun | 12 rounds | down\nPort point-defense guns | 5 rounds | ready",
            Live(@"{""mode"":""bubble"",""damaged_subsystems"":[""pdc"",""sensor""],""patches"":[{""subsystem"":""pdc"",""remaining_ms"":0}],""fire"":{""lock_id"":""x"",""mounts"":[
                {""id"":""laser_dorsal"",""family"":""laser"",""state"":""past_reach"",""damage"":20},{""id"":""laser_ventral"",""family"":""laser"",""state"":""too_hot""},
                {""id"":""pdc_dorsal"",""family"":""point_defence"",""state"":""empty"",""rounds"":0},{""id"":""torp_bow"",""family"":""tubes"",""state"":""cycling"",""ready_in_ms"":2400,""rounds"":4,""rounds_max"":6},
                {""id"":""rail_spinal"",""family"":""spinal"",""state"":""down"",""rounds"":12,""flight_ms"":900},{""id"":""pdc_port"",""family"":""point_defence"",""state"":""ready"",""rounds"":5}]}}"));

        /// <summary>`SpaceShipState::step_patches` takes time off the first one alone, in the order of `patches` and not of the faults.</summary>
        [Test]
        public void DamageControlMakesOnePatchAfterTheOther_AndTheOthersHaveTheWholeWait() => Assert.AreEqual(
            "Systems\nRadiator a patch follows the one on the point defense, 75 s in all | damaged\nDrive a patch holds | damaged\nPoint defense a patch follows the one on the sensors, 45 s in all | damaged\nSensors a patch is being made, 15 s | damaged",
            Live(@"{""mode"":""bubble"",""damaged_subsystems"":[""radiator"",""drive"",""pdc"",""sensor""],""patches"":[{""subsystem"":""drive"",""remaining_ms"":0},{""subsystem"":""sensor"",""remaining_ms"":14600},
                {""subsystem"":""pdc"",""remaining_ms"":30000},{""subsystem"":""radiator"",""remaining_ms"":30000}]}").Split(new[] { "\nGuns" }, StringSplitOptions.None)[0]);

        /// <summary>The server sends the cockpit by itself, and the window draws once a second.</summary>
        [Test]
        public void TheNextFrameStandsAtOnce() => With("sheet-space-fit", rig =>
        {
            var next = rig.Stage.Server.Frames["space.cockpit"].Clone();
            next["hull_pct"] = JsonNode.FromLong(64);
            rig.Stage.Push("space.cockpit", next);
            rig.Settle();
            StringAssert.Contains("64%", rig.Words);
            StringAssert.DoesNotContain("91%", rig.Words);
        });

        // ---- From the record ------------------------------------------------------------------------------------------------------

        /// <summary>A frame without an encounter has the share of the hull too, and a fixed word for the point defense that nobody measured.</summary>
        [TestCase("passage")]
        [TestCase("free_flight")]
        public void OnAPassageTheRecordStands_AndNoWordOfThePointDefense(string mode) => With("sheet-space-fit", rig =>
        {
            StringAssert.Contains(TacSimSpaceFitRows.FromBay, rig.Words);
            foreach (string gone in new[] { TacSimSpaceFitRows.FromHelm, "91%", "POINT DEFENSE", "auto" }) StringAssert.DoesNotContain(gone, rig.Words);
        }, stage =>
        {
            Set(stage.Server.Frames["space.cockpit"], $@"{{""mode"":""{mode}"",""hull_pct"":91,""pdc_mode"":""AUTO"",""fire"":null,""bubble_active"":false}}");
            RecordOfTheShip(stage);
        });

        private static void RecordOfTheShip(ScreenStage stage)
        {
            var row = ScreenPictures.WholeShipElsewhere();
            row["hull_id"] = RowOf(stage)["hull_id"];
            stage.Server.Frames["port.industry"]["bay"] = JsonNode.Parse($@"{{""rows"":[{row.ToJson()}],""total"":1,""truncated"":false}}");
        }

        [Test]
        public void AboardAnotherShipInAnEncounter_TheOwnOneHasItsRecord() => With("sheet-space-fit", rig =>
        {
            StringAssert.Contains(TacSimSpaceFitRows.FromBay, rig.Words);
            foreach (string gone in new[] { "wrecked", "docking", "Radiator", "91%" }) StringAssert.DoesNotContain(gone, rig.Words);
        }, stage =>
        {
            Set(RowOf(stage), @"{""aboard"":false,""berth_state"":""docked"",""port_name"":""Ceres Freeport""}");
            Set(stage.Server.Frames["space.cockpit"], @"{""disabled"":true,""hull_pct"":0}");
            RecordOfTheShip(stage);
        });

        [Test]
        public void TheRecordHasBarsMagazinesAndTheWayToTheBay() => With("space-fit-port", rig =>
        {
            foreach (string line in new[] { TacSimSpaceFitRows.FromBay, "docked at Ceres Freeport", "No part is damaged.", "Open work", "None.", "Upper point-defense guns", "2,000 of 2,000", "4 of 4" }) StringAssert.Contains(line, rig.Words);
            Assert.IsFalse(Regex.IsMatch(rig.Words, @"\b(whole|intact|laser)\b", RegexOptions.IgnoreCase), rig.Words);
            StringAssert.Contains(@"""hull_id"":""#200""", rig.Stage.Server.Asked.Last(one => one.StartsWith("port.industry")));
            CollectionAssert.IsEmpty(rig.Press(TacSimSpaceFitPage.LinkId));
            Assert.AreEqual((true, TradeTerminalTab.Industry, true), (rig.Hud.IsTradePanelOpen, rig.Hud.ActiveTradeTab, rig.Window.IsOpen));
        });

        [Test]
        public void WorkUnderWay_Damage_AndOpenJobsStandByTheirNames() => With("space-fit-work", rig =>
        {
            foreach (string line in new[] { "The ship bay works on the Salt Moth.", "armor the hull and mend the power plant", "left", "Damage: hull 480/600.", "Power plant", "damaged", "Armor the drive", "Rearm the decoys, 3 canisters", "1,600 of 2,000" })
                StringAssert.Contains(line, rig.Words);
            StringAssert.DoesNotContain("Armor the hull", rig.Words, "the bay works on that already");
            Assert.IsFalse(Regex.IsMatch(rig.Words, @"\b(whole|intact|cr)\b"), rig.Words);
        });

        [Test]
        public void OfAShipWithoutAFacility_TheRecordSaysWhatItDoesNotKnow() => With("space-fit-port", rig =>
        {
            foreach (string line in new[] { "How its sections are is unknown.", "Its parts are not told to you.", "What work is open is not told to you.", "Its magazines are not told to you." }) StringAssert.Contains(line, rig.Words);
        }, stage => Set(BayOf(stage), @"{""facility"":null,""sections"":null,""components"":null,""magazines"":null,""quote"":null}"));

        [Test]
        public void ARecordOfAnotherShip_OrOfARig_IsNotDrawn() => With("space-fit-untold", rig =>
        {
            StringAssert.Contains(TacSimSpaceFitRows.NotTold, rig.Words);
            StringAssert.DoesNotContain("SECTIONS", rig.Words);
            rig.Stage.Server.Asked.Clear();
            rig.Press(TacSimSpaceFitPage.AgainId);
            rig.Settle();
            Assert.AreEqual(1, rig.Stage.Server.Asked.Count(one => one.StartsWith("port.industry")));
        });

        [Test]
        public void TheNumbersOfTheTwoFeedsCanDifferInTheirSign()
        {
            var bay = JsonNode.Parse(@"{""rows"":[{""hull_id"":""412""},{""hull_id"":""#413""}]}");
            Assert.IsNotNull(TacSimSpaceFitRows.RowOf(bay, "#412"));
            Assert.IsNull(TacSimSpaceFitRows.RowOf(bay, "#413"), "only the first row has everything");
            Assert.IsNull(TacSimSpaceFitRows.RowOf(bay, string.Empty));
        }

        [Test]
        public void WithoutAShipThePageSaysSo() => With("space-fit-port", rig =>
        {
            StringAssert.Contains(TacSimShipRows.NoShip, rig.Words);
            Assert.IsNull(rig.ButtonOf(TacSimSpaceFitPage.LinkId));
        }, stage =>
        {
            stage.Server.Frames["port.fleet"]["commanded_hull_id"] = JsonNode.Null;
            stage.Server.Frames["port.fleet"]["hulls"] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false}");
        });

        [Test]
        public void NothingIsAmber_NothingIsSent_AndNoWordIsAgainstTheRules([ValueSource(typeof(DossierShipRig), nameof(Fits))] string id) => With(id, rig =>
        {
            WorksOrdersStage.KeepsTheRules(rig.Words);
            CollectionAssert.IsEmpty(rig.Hud.Dossier.Into.GetComponentsInChildren<TacSimKitTouch>().Where(one => one.On?.Id != null && one.On.Id != TacSimSpaceFitPage.LinkId && one.On.Id != TacSimSpaceFitPage.AgainId).Select(one => one.On.Id));
        });
    }
}
