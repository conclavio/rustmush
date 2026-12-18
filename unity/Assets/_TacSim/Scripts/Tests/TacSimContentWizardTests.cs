using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimContentWizardTests
    {
        [Test]
        public void WizardModel_GeneratesValidStationShipAndComponentPacks()
        {
            Assert.AreEqual("vesta_deep_hub", TacSimContentWizardModel.SanitizeSlug("Vesta Deep Hub!"));

            var station = TacSimContentWizardModel.BuildNewStationDraft("vesta_outpost", "Vesta Outpost", "orbital_hub", 2, true);
            Assert.AreEqual("atlas/neighborhood.vesta_outpost.json", station.Primary.RepoPath);
            Assert.AreEqual(1, station.Companions.Count);
            Assert.AreEqual("cast/vesta_outpost.json", station.Companions[0].RepoPath);

            var bp = TacSimStationLayoutModel.ParseBlueprint(station.Primary.Doc);
            Assert.AreEqual(2, bp.Decks.Count);
            Assert.GreaterOrEqual(bp.Rooms.Count, 5);
            var bpIssues = TacSimStationLayoutModel.Validate(bp);
            int bpErrors = 0;
            for (int i = 0; i < bpIssues.Count; i++) if (bpIssues[i].IsError) bpErrors++;
            Assert.AreEqual(0, bpErrors);

            var ship = TacSimContentWizardModel.BuildNewUnitDraft("clipper_mk1", "Clipper Fast Hauler", "bulk_hauler");
            Assert.AreEqual("units/clipper_mk1.json", ship.Primary.RepoPath);
            var parsedShip = TacSimUnitDesignerModel.Parse(ship.Primary.Doc);
            Assert.IsNotNull(parsedShip);
            Assert.IsTrue(parsedShip.IsShip);
            Assert.AreEqual(3, parsedShip.Sections.Count);
            Assert.AreEqual(3, parsedShip.InteriorRooms.Count);
            var unitIssues = TacSimUnitDesignerModel.Validate(parsedShip);
            int uErrors = 0;
            for (int i = 0; i < unitIssues.Count; i++) if (unitIssues[i].IsError) uErrors++;
            Assert.AreEqual(0, uErrors);

            var wpn = TacSimContentWizardModel.BuildNewComponentDraft("rail_75", "75 mm railgun", "weapon");
            Assert.AreEqual(ComponentDocShape.RulesPack, TacSimContentStudioModel.DetectComponentDocShape(wpn.Primary.Doc));
        }

        [Test]
        public void ContentStudioModal_WizardStagesNewStationAndCompanionCastIntoWorkspace()
        {
            var go = new GameObject("TestWizardModal");
            var modal = go.AddComponent<TacSimContentStudioModal>();
            modal.BuildStudioUi();
            modal.SetStudioOpen(true);

            modal.CreateNewStationFromWizard("vesta_outpost", "Vesta Outpost", "orbital_hub", 2);
            Assert.AreEqual(ContentStudioTab.Stations, modal.ActiveTab);
            Assert.AreEqual("neighborhood.vesta_outpost", modal.SelectedDocumentId);
            Assert.AreEqual(2, modal.Workspace.Count);

            modal.CreateNewUnitFromWizard("clipper_mk1", "Clipper", "corvette");
            Assert.AreEqual(ContentStudioTab.Units, modal.ActiveTab);
            Assert.AreEqual("tacsim.pack.clipper_mk1", modal.SelectedDocumentId);
            Assert.AreEqual(3, modal.Workspace.Count);

            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
