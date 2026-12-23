using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWorldAffairsTests
    {
        [Test]
        public void WorldAffairsParser_MergesFactionsStandingDossierClocksTerritoryOperationAndChronicle()
        {
            var state = new TacSimWorldAffairsState();

            Assert.IsTrue(state.IngestOutput(
                "Factions:\n" +
                "  Ceres Freeport  (4 known members) — you are Dock Factor\n" +
                "  Martian Republic  (12 known members)"));
            Assert.IsTrue(state.IngestOutput(
                "Ceres Freeport: Trusted (+42).\n" +
                "Martian Republic: Cold (-28)."));

            Assert.AreEqual(2, state.Snapshot.Factions.Count);
            Assert.AreEqual("Ceres Freeport", state.Snapshot.Factions[0].Name);
            Assert.AreEqual(4, state.Snapshot.Factions[0].KnownMembers);
            Assert.IsTrue(state.Snapshot.Factions[0].IsMember);
            Assert.AreEqual("Dock Factor", state.Snapshot.Factions[0].MemberTitle);
            Assert.IsTrue(state.Snapshot.Factions[0].HasStanding);
            Assert.AreEqual("Trusted", state.Snapshot.Factions[0].StandingBand);
            Assert.AreEqual(42, state.Snapshot.Factions[0].StandingScore);
            Assert.AreEqual(0.71f, TacSimWorldAffairsState.NormalizeStandingRatio(42), 0.005f);

            // Inspect faction dossier & receipts
            state.BeginFactionInspect("Ceres Freeport");
            Assert.IsTrue(state.IngestOutput(
                "Ceres Freeport  (also known as The Freeport)\n" +
                "  Independent belt anchorage.\n" +
                "  Holds Isidis Concession (de facto)."));
            Assert.IsTrue(state.IngestOutput(
                "Ceres Freeport: Trusted (+42).\n" +
                "  +15: Delivered emergency water [haul:42]\n" +
                "  -5: Late berth settlement [fine:7] (voided)"));

            Assert.AreEqual(3, state.Snapshot.SelectedFactionDossierLines.Count);
            Assert.AreEqual(2, state.Snapshot.SelectedFactionReceipts.Count);
            Assert.AreEqual(15, state.Snapshot.SelectedFactionReceipts[0].Delta);
            Assert.AreEqual("haul:42", state.Snapshot.SelectedFactionReceipts[0].Cause);
            Assert.IsTrue(state.Snapshot.SelectedFactionReceipts[1].Voided);

            // Clocks
            Assert.IsTrue(state.IngestOutput(
                "Faction clocks you know of:\n" +
                "  Concession Review [5/6] — Martian Republic\n" +
                "  Hold the Concession [4/4] — Ceres Freeport"));
            Assert.AreEqual(2, state.Snapshot.Clocks.Count);
            Assert.AreEqual(5, state.Snapshot.Clocks[0].Filled);
            Assert.AreEqual(6, state.Snapshot.Clocks[0].Segments);
            Assert.IsTrue(state.Snapshot.Clocks[1].Completed);

            // Territory
            Assert.IsTrue(state.IngestOutput(
                "Territory:\n" +
                "  Isidis Concession — Ceres Freeport (de facto since 2142-05-01, contested by Martian Republic); Martian Republic (de jure since 2138-01-01)  [map: locality Isidis Basin]\n" +
                "  Outer Belt — unclaimed"));
            Assert.AreEqual(2, state.Snapshot.Territories.Count);
            Assert.IsTrue(state.Snapshot.Territories[0].IsContested);
            Assert.AreEqual(2, state.Snapshot.Territories[0].Holdings.Count);
            Assert.AreEqual("Isidis Basin", state.Snapshot.Territories[0].MapFootprint.Replace("locality ", ""));
            Assert.IsTrue(state.Snapshot.Territories[1].IsUnclaimed);

            // Live Isidis operation
            Assert.IsTrue(state.IngestOutput(
                "The Isidis operation (operation 7): Marshal Vane, for the Republic, against Ceres Freeport, for the Freeport, defending.\n" +
                "  The stake: If the Republic wins, it administers the Isidis Concession.\n" +
                "  Declared 2142-06-01 IC. The window is open: it closes 2142-06-15 IC (in about 14 real hours).\n" +
                "  How it is decided: the Freeport holds if Occator's tank farm at Isidis stands at 400 t of propellant when the window closes. It holds 260 t now.\n" +
                "Clocks:\n" +
                "  Concession Review (the Republic): 6 of 6, filled.\n" +
                "  Hold the Concession (the Freeport): 3 of 6.\n" +
                "Work for it:\n" +
                "  Haul 81 for the Freeport: carry 40 t of propellant from Ceres Freeport to Isidis Concession; pays 600.00cr. Take it at Ceres Freeport: +haul/accept 81\n" +
                "  Escort 82 for the Freeport: guard the hauler of haul 81; pays 450.00cr. Take it at Ceres Freeport: +escort/accept 82 with=<hull>\n" +
                "Isidis now: the Freeport administers the Concession (since 2142-05-01 IC), and cargo sold at Isidis pays no import duty."));

            Assert.IsTrue(state.Snapshot.Operation.IsActive);
            Assert.AreEqual("7", state.Snapshot.Operation.OperationId);
            Assert.AreEqual(260, state.Snapshot.Operation.TankFarmCurrentT);
            Assert.AreEqual(400, state.Snapshot.Operation.TankFarmThresholdT);
            Assert.AreEqual(2, state.Snapshot.Operation.Clocks.Count);
            Assert.AreEqual(2, state.Snapshot.Operation.OpenWork.Count);
            Assert.AreEqual("+haul/accept 81", TacSimWorldAffairsState.BuildOperationAcceptCommand(state.Snapshot.Operation.OpenWork[0], "#91"));
            Assert.AreEqual("+escort/accept 82 with=#91", TacSimWorldAffairsState.BuildOperationAcceptCommand(state.Snapshot.Operation.OpenWork[1], "#91"));

            // Chronicle & archive pagination
            Assert.IsTrue(state.IngestOutput(
                "Previously, in the chronicle:\n" +
                "  Freeport convoy broke the Isidis embargo. [Nadia, Phoenix]\n" +
                "  Minor customs dispute settled quietly. [Stickney]  (retconned)"));
            Assert.AreEqual(-1, state.Snapshot.ChronicleArchivePage);
            Assert.AreEqual(2, state.Snapshot.Chronicle.Count);
            Assert.IsFalse(state.Snapshot.Chronicle[0].Retconned);
            Assert.AreEqual(2, state.Snapshot.Chronicle[0].Entities.Count);
            Assert.IsTrue(state.Snapshot.Chronicle[1].Retconned);

            Assert.IsTrue(state.IngestOutput(
                "Previously, in the chronicle (archive page 2):\n" +
                "  First shuttle berthed at Aitken. [Aitken Highport]"));
            Assert.AreEqual(2, state.Snapshot.ChronicleArchivePage);
            Assert.AreEqual(1, state.Snapshot.Chronicle.Count);
        }

        [Test]
        public void WorldAffairs_SanitizesFactionCommandsAndSilencesOnlyReadOnlyQueries()
        {
            Assert.AreEqual(string.Empty, TacSimWorldAffairsState.BuildFactionInspectCommand("Bad\n@shutdown"));
            Assert.AreEqual(string.Empty, TacSimWorldAffairsState.BuildStandingInspectCommand("Bad;quit"));
            Assert.AreEqual("+faction Ceres Freeport", TacSimWorldAffairsState.BuildFactionInspectCommand("Ceres Freeport"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+factions"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+faction Ceres Freeport"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+standing"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+clocks"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+territory"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+operation"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+chronicle"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+chronicle/archive 1"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+faction/stance freeport=republic/hostile"));
        }

        [Test]
        public void SceneAndIntelModal_FourTabWorldAffairsDesk_HydratesUiAndDispatchesSanitizedActions()
        {
            var rootGo = new GameObject("WaveOWorldAffairsModalRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                Assert.IsNotNull(hud.SceneIntelModal);

                var sent = new List<string>();
                hud.SceneIntelModal.OnCommandRequested += c => sent.Add(c);
                hud.SceneIntelModal.SetActiveHullId("#91");

                // Opening Tab 2 dispatches silent +factions, +standing, +clocks
                hud.SceneIntelModal.SetOpen(true);
                hud.SceneIntelModal.SelectTab(SceneIntelTab.FactionsClocks);
                CollectionAssert.Contains(sent, "+factions");
                CollectionAssert.Contains(sent, "+standing");
                CollectionAssert.Contains(sent, "+clocks");

                // Ingesting server output hydrates pooled faction & clock rows
                hud.SceneIntelModal.IngestServerOutput(
                    "Factions:\n  Ceres Freeport  (4 known members) — you are Dock Factor\n" +
                    "Ceres Freeport: Trusted (+42).\n" +
                    "Faction clocks you know of:\n  Concession Review [5/6] — Martian Republic",
                    string.Empty);
                Assert.AreEqual(1, hud.SceneIntelModal.VisibleFactionRowCount);
                Assert.AreEqual(1, hud.SceneIntelModal.VisibleClockRowCount);

                // Clicking faction row dispatches +faction and +standing for that faction
                sent.Clear();
                Assert.IsTrue(hud.SceneIntelModal.ClickFactionRowForTests(0));
                CollectionAssert.Contains(sent, "+faction Ceres Freeport");
                CollectionAssert.Contains(sent, "+standing Ceres Freeport");

                hud.SceneIntelModal.IngestServerOutput(
                    "Ceres Freeport: Trusted (+42).\n  +15: Emergency haul [haul:42]",
                    string.Empty);
                StringAssert.Contains("Emergency haul", hud.SceneIntelModal.FactionDossierSnapshot);

                // Opening Tab 3 dispatches +territory, +operation, +chronicle and renders 1-click work buttons
                sent.Clear();
                hud.SceneIntelModal.SelectTab(SceneIntelTab.TerritoryChronicle);
                CollectionAssert.Contains(sent, "+territory");
                CollectionAssert.Contains(sent, "+operation");
                CollectionAssert.Contains(sent, "+chronicle");

                hud.SceneIntelModal.IngestServerOutput(
                    "Territory:\n  Isidis Concession — Ceres Freeport (de facto since 2142-05-01, contested by Martian Republic)\n" +
                    "The Isidis operation (operation 7): Marshal Vane, for the Republic, against Ceres Freeport, for the Freeport, defending.\n" +
                    "  How it is decided: the Freeport holds if Occator's tank farm at Isidis stands at 400 t of propellant when the window closes. It holds 260 t now.\n" +
                    "Work for it:\n" +
                    "  Haul 81 for the Freeport: carry 40 t of propellant from Ceres Freeport to Isidis Concession; pays 600.00cr. Take it at Ceres Freeport: +haul/accept 81\n" +
                    "  Escort 82 for the Freeport: guard the hauler of haul 81; pays 450.00cr. Take it at Ceres Freeport: +escort/accept 82 with=<hull>\n" +
                    "Previously, in the chronicle:\n  Freeport convoy broke the Isidis embargo. [Nadia]",
                    string.Empty);

                Assert.AreEqual(1, hud.SceneIntelModal.VisibleTerritoryRowCount);
                Assert.AreEqual(2, hud.SceneIntelModal.VisibleOpWorkButtonCount);
                StringAssert.Contains("LIVE OPERATION #7", hud.SceneIntelModal.OperationSummarySnapshot);
                StringAssert.Contains("Freeport convoy broke the Isidis embargo.", hud.SceneIntelModal.ChronicleSnapshot);

                sent.Clear();
                Assert.IsTrue(hud.SceneIntelModal.ClickOpWorkButtonForTests(0));
                Assert.IsTrue(hud.SceneIntelModal.ClickOpWorkButtonForTests(1));
                Assert.IsTrue(hud.SceneIntelModal.ClickOpWorkButtonForTests(1));
                Assert.IsTrue(hud.SceneIntelModal.ClickOpWorkButtonForTests(0));
                Assert.IsTrue(hud.SceneIntelModal.ClickOpWorkButtonForTests(0));
                // B-129: each job shows its preview first, and the press of one drops the wait of the other.
                CollectionAssert.AreEqual(new[] { "+haul/accept 81", "+escort/accept 82 with=#91", "+escort/accept 82 with=#91 go", "+haul/accept 81", "+haul/accept 81 go" }, sent);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }
    }
}
