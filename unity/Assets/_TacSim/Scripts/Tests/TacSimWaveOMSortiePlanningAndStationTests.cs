using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave OM: Sortie Planning, Presets, Consent Fences, Workpoints, Operations & Station Control
    /// (+sortie/plans|invitations|plan|workpoint|save|discard|accept|ready|decline|activate|
    ///  deactivate|active|preflight|seat|launch|recover|operation|history|end, +stations, @station/*).
    /// </summary>
    public sealed class TacSimWaveOMSortiePlanningAndStationTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntaxAndEnforceBounds()
        {
            Assert.AreEqual("+sortie/plans", TacSimEconomyParsers.FormatSortiePlansCommand());
            Assert.AreEqual("+sortie/invitations", TacSimEconomyParsers.FormatSortieInvitationsCommand());
            Assert.AreEqual("+sortie/history", TacSimEconomyParsers.FormatSortieHistoryCommand());
            Assert.AreEqual("+sortie/plan 42:1", TacSimEconomyParsers.FormatSortiePlanInspectCommand("42:1"));
            Assert.AreEqual("+sortie/active 42:1", TacSimEconomyParsers.FormatSortieActiveCommand("42:1"));
            Assert.AreEqual("+sortie/workpoint 1:2=120,88", TacSimEconomyParsers.FormatSortieWorkpointCommand("1:2", 120, 88, false));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatSortieWorkpointCommand("1:2", 600, 10, false));
            Assert.AreEqual("+sortie/workpoint 1:2=none", TacSimEconomyParsers.FormatSortieWorkpointCommand("1:2", 0, 0, true));
            Assert.AreEqual("+sortie/save 1:2=Mining Escort", TacSimEconomyParsers.FormatSortieSavePresetCommand("1:2", "Mining Escort"));
            Assert.AreEqual("+sortie/discard 1:2", TacSimEconomyParsers.FormatSortieDiscardDraftCommand("1:2"));
            Assert.AreEqual("+sortie/activate 1:2=mining", TacSimEconomyParsers.FormatSortieActivateCommand("1:2", "mining"));
            Assert.AreEqual("+sortie/deactivate 1:3", TacSimEconomyParsers.FormatSortieDeactivateCommand("1:3"));
            Assert.AreEqual("+sortie/preflight 1:3", TacSimEconomyParsers.FormatSortiePreflightCommand("1:3"));
            Assert.AreEqual("+sortie/operation 1:3", TacSimEconomyParsers.FormatSortieOperationCommand("1:3", "operation"));
            Assert.AreEqual("+sortie/command-grants 1:3", TacSimEconomyParsers.FormatSortieOperationCommand("1:3", "command-grants"));
            Assert.AreEqual("+sortie/end 1:3", TacSimEconomyParsers.FormatSortieOperationCommand("1:3", "end"));
            Assert.AreEqual("+sortie/launch 1:3=all", TacSimEconomyParsers.FormatSortieSlotActionCommand("1:3", "launch", 0, all: true));
            Assert.AreEqual("+sortie/recover 1:3=2", TacSimEconomyParsers.FormatSortieSlotActionCommand("1:3", "recover", 2));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatSortieSlotActionCommand("1:3", "recover", 0, all: true));
            Assert.AreEqual("+stations", TacSimEconomyParsers.FormatStationsListCommand());
            Assert.AreEqual("@station/show", TacSimEconomyParsers.FormatStationShowCommand());
            Assert.AreEqual("@station/release #88/helm", TacSimEconomyParsers.FormatStationReleaseCommand("88", "helm"));
            Assert.AreEqual("@station/cancel #88/helm", TacSimEconomyParsers.FormatStationCancelCommand("88", "helm"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+sortie/plans"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+sortie/invitations"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@station/show"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+sortie/launch 1:3=all"));
        }

        [Test]
        public void Parser_ExtractsPresetsDraftsConsentFencesActiveRosterAndStationBillets()
        {
            var desk = TacSimEconomyParsers.ParseSortiePlanningAndStationLines(new[]
            {
                "Preset 5: Escort Wing (revision 2) — +sortie/load 5:2; +sortie/copy 5:2=<new name>; +sortie/drop-preset 5:2",
                "Draft 1, revision 2, organizer #42 — +sortie/plan 42:1",
                "Work point: cell 120,88. An NPC commander advances the detachment there if the cell is on the site.",
                "Discard: +sortie/discard 1:2",
                "+sortie/accept 42:1:2:abcdef1234",
                "+sortie/ready 42:1:2:abcdef1234",
                "+sortie/decline 42:1:2:abcdef1234",
                "Prepared detachment for draft 1, activation revision 3 (source draft revision 2, duty Mining).",
                "Slot 1: unit #88 — NPC #501.",
                "Arrange NPC station: +sortie/seat 1:3=1",
                "Inspect launch: +sortie/preflight 1:3",
                "Release: +sortie/deactivate 1:3",
                "Your billets:",
                "  Occator Rig (#88) — `helm` (operator) [FOCUSED]",
                "You are driving `helm` on Occator Rig (#88)."
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(1, desk.Presets.Count);
            Assert.AreEqual("+sortie/load 5:2", desk.Presets[0].LoadCommand);
            Assert.AreEqual(1, desk.Drafts.Count);
            Assert.AreEqual("1:2", desk.EditableDraftRev);
            Assert.AreEqual("+sortie/accept 42:1:2:abcdef1234", desk.AcceptFenceCommand);
            Assert.AreEqual("+sortie/ready 42:1:2:abcdef1234", desk.ReadyFenceCommand);
            Assert.AreEqual("+sortie/decline 42:1:2:abcdef1234", desk.DeclineFenceCommand);
            Assert.IsNotNull(desk.ActiveRoster);
            Assert.AreEqual("+sortie/seat 1:3=1", desk.ActiveRoster.Slots[0].SeatCommand);
            Assert.AreEqual("+sortie/deactivate 1:3", desk.ActiveRoster.DeactivateCommand);
            Assert.AreEqual(1, desk.Billets.Count);
            Assert.IsTrue(desk.Billets[0].Focused);
            Assert.AreEqual("Occator Rig (#88)", desk.DrivingUnit);
            Assert.AreEqual("helm", desk.DrivingStation);
        }

        [Test]
        public void EconomyPanels_DispatchesSortiePlanningConsentOperationsAndStationRelease()
        {
            var root = new GameObject("WaveOMRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetSortiePlanningOpen(true);
                Assert.IsTrue(panels.IsSortiePlanningOpen);

                panels.SetSortiePlanningInputsForTests(
                    draftRev: "1:2",
                    wpX: "120",
                    wpY: "88",
                    presetName: "Mining Escort",
                    dutyIndex: 0,
                    opRef: "1:3",
                    opSlot: 2);

                Assert.IsTrue(panels.TriggerSortiePlanningActionForTests("workpoint"));
                Assert.AreEqual("+sortie/workpoint 1:2=120,88", emitted[emitted.Count - 1]);

                int beforeAct = emitted.Count;
                Assert.IsTrue(panels.TriggerSortiePlanningActionForTests("activate"));
                Assert.AreEqual(beforeAct, emitted.Count);
                Assert.IsTrue(panels.TriggerSortiePlanningActionForTests("activate"));
                Assert.AreEqual("+sortie/activate 1:2=mining", emitted[emitted.Count - 1]);

                int beforeLaunch = emitted.Count;
                Assert.IsTrue(panels.TriggerSortiePlanningActionForTests("launch_all"));
                Assert.AreEqual(beforeLaunch, emitted.Count);
                Assert.IsTrue(panels.TriggerSortiePlanningActionForTests("launch_all"));
                Assert.AreEqual("+sortie/launch 1:3=all", emitted[emitted.Count - 1]);

                int beforeRec = emitted.Count;
                Assert.IsTrue(panels.TriggerSortiePlanningActionForTests("recover_slot"));
                Assert.AreEqual(beforeRec, emitted.Count);
                Assert.IsTrue(panels.TriggerSortiePlanningActionForTests("recover_slot"));
                Assert.AreEqual("+sortie/recover 1:3=2", emitted[emitted.Count - 1]);

                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "+sortie/accept 42:1:2:abcdef1234",
                    "+sortie/ready 42:1:2:abcdef1234",
                    "+sortie/decline 42:1:2:abcdef1234",
                    "Prepared detachment for draft 1, activation revision 3 (source draft revision 2, duty Mining).",
                    "Release: +sortie/deactivate 1:3",
                    "You are driving `helm` on Occator Rig (#88)."
                });

                Assert.IsTrue(panels.HasSortieConsentFences);
                Assert.IsTrue(panels.TriggerSortiePlanningActionForTests("consent_accept"));
                Assert.AreEqual("+sortie/accept 42:1:2:abcdef1234", emitted[emitted.Count - 1]);
                Assert.IsTrue(panels.TriggerSortiePlanningActionForTests("consent_ready"));
                Assert.AreEqual("+sortie/ready 42:1:2:abcdef1234", emitted[emitted.Count - 1]);

                int beforeDeact = emitted.Count;
                Assert.IsTrue(panels.TriggerSortiePlanningActionForTests("deactivate_roster"));
                Assert.AreEqual(beforeDeact, emitted.Count);
                Assert.IsTrue(panels.TriggerSortiePlanningActionForTests("deactivate_roster"));
                Assert.AreEqual("+sortie/deactivate 1:3", emitted[emitted.Count - 1]);

                int beforeRel = emitted.Count;
                Assert.IsTrue(panels.TriggerSortiePlanningActionForTests("release_driving"));
                Assert.AreEqual(beforeRel, emitted.Count);
                Assert.IsTrue(panels.TriggerSortiePlanningActionForTests("release_driving"));
                Assert.AreEqual("@station/release #88/helm", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
