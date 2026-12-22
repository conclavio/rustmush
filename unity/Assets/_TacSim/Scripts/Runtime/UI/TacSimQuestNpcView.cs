// Procedural UGUI Visual Quest DAG & NPC Station Roster Network view mounted
// inside TacSimContentStudioModal (Content Studio PR 7).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public sealed class TacSimQuestNpcView
    {
        private const int MaxGraphTiles = 16;

        private readonly GameObject _root;
        private readonly Font _font;
        private readonly Action<JsonNode, string> _onCommitDoc;
        private readonly Action<string> _onSelectEntry;
        private readonly Action _onSwitchToForm;

        private Text _headerText;
        private Text _telemetryText;
        private Text _detailText;
        private Transform _canvasArea;
        private readonly List<Button> _tiles = new List<Button>();
        private readonly List<Image> _tileImages = new List<Image>();
        private readonly List<Text> _tileLabels = new List<Text>();
        private readonly List<string> _tileIds = new List<string>();
        private readonly List<bool> _tileSelectable = new List<bool>();

        private Text _actionLbl1;
        private Text _actionLbl2;
        private Text _actionLbl3;

        private ContentStudioTab _mode = ContentStudioTab.Quests;
        private string _packId = string.Empty;
        private JsonNode _doc;
        private string _selectedEntryId = string.Empty;
        private ContentStudioCatalog _catalog;

        private static readonly string[] Roles = { "station", "crew", "passenger" };
        /// <summary>The NPC whose three role chips are shown in place of the actions.</summary>
        private string _rolePickerFor = string.Empty;
        /// <summary>The role that waits for a second press, and what that press removes.</summary>
        private string _armedRole = string.Empty;
        private string _armedRoleText = string.Empty;

        public GameObject Root => _root;
        public int ActiveTileCount { get; private set; }
        public string TelemetryText => _telemetryText != null ? _telemetryText.text : string.Empty;
        public string DetailText => _detailText != null ? _detailText.text : string.Empty;
        public StudioNpcPromptPreview LastNpcPromptPreview { get; private set; }
        public StudioNpcProbeResult LastNpcProbeResult { get; private set; }
        public StudioNpcDialogueBatteryReport LastNpcDialogueBattery { get; private set; }
        public StudioCastPackDialogueQaReport LastCastDialogueQa { get; private set; }
        public StudioQuestPacingReport LastQuestPacingReport { get; private set; }
        public StudioQuestCampaignReport LastQuestCampaignReport { get; private set; }
        public StudioQuestIntegrityReport LastQuestIntegrityReport { get; private set; }
        public TacSimQuestIntegrityModel.StudioQuestCampaignReadinessReport LastQuestCampaignReadiness { get; private set; }
        public TacSimQuestIntegrityModel.StudioCatalogQuestCoverageReport LastCatalogQuestCoverage { get; private set; }
        public StudioQuestGiverWorkloadReport LastGiverWorkloadReport { get; private set; }
        public StudioCastPackAuditReport LastCastPackAudit { get; private set; }
        public long CastDailyTokenCap { get; private set; } = TacSimCastPackAuditModel.DefaultDailyTokenCap;
        public TacSimCastPackAuditModel.StudioCastTokenAndLoreBudgetReport LastCastBudgetReport { get; private set; }
        public TacSimCastPackAuditModel.StudioCastReleaseGateReport LastCastReleaseGate { get; private set; }
        public TacSimCastPackAuditModel.StudioCatalogCastCoverageReport LastCatalogCastCoverage { get; private set; }
        public StudioCharterContractAuditReport LastCharterContractAudit { get; private set; }
        public StudioCharterCoverageYieldReport LastCharterCoverageYield { get; private set; }
        public TacSimCharterContractAuditModel.StudioCharterPackReadinessReport LastCharterPackReadiness { get; private set; }
        public TacSimCharterContractAuditModel.StudioCatalogCharterPortfolioReport LastCatalogCharterPortfolio { get; private set; }

        public TacSimQuestNpcView(
            Transform parent,
            Font font,
            Action<JsonNode, string> onCommitDoc,
            Action<string> onSelectEntry,
            Action onSwitchToForm)
        {
            _font = font;
            _onCommitDoc = onCommitDoc;
            _onSelectEntry = onSelectEntry;
            _onSwitchToForm = onSwitchToForm;
            _root = CreatePanel(parent, "QuestNpcVisualView", Vector2.zero, Vector2.one, new Vector2(8f, 8f), new Vector2(-8f, -8f), Color.clear);
            BuildUi();
            _root.SetActive(false);
        }

        public void SetVisible(bool visible)
        {
            if (_root != null) _root.SetActive(visible);
        }

        public void TriggerRepairCharterContracts()
        {
            if (_doc == null) return;
            var repaired = TacSimCharterContractAuditModel.Repair(_doc, out int fixedCount);
            if (fixedCount > 0)
                _onCommitDoc?.Invoke(repaired, $"Repaired {fixedCount} crew/passenger contract issue(s).");
        }

        public StudioQuestGiverRebalanceResult TriggerRebalanceQuestGivers(int maxQuestsPerGiver = 3)
        {
            if (_doc == null) return null;
            var res = TacSimQuestNpcGraphModel.RebalanceGiverWorkload(_doc, _catalog, maxQuestsPerGiver);
            LastGiverWorkloadReport = res.AfterReport;
            if (res.Changed)
                _onCommitDoc?.Invoke(res.Doc, $"Rebalanced {res.ReassignedCount} quest(s) across cast givers ({res.AfterReport.Summary}).");
            return res;
        }

        public int TriggerSeedMissingCharterCoverage()
        {
            if (_doc == null) return 0;
            string defaultPort = _catalog != null && _catalog.Ports.Count > 0 ? _catalog.Ports[0].Venue : "ceres";
            var seeded = TacSimCharterContractAuditModel.SeedMissingCharterCoverage(
                _doc,
                out var crewDuties,
                out var returnRoutes,
                true,
                true,
                defaultPort);
            int total = crewDuties.Count + returnRoutes.Count;
            if (total > 0)
                _onCommitDoc?.Invoke(seeded, $"Seeded {crewDuties.Count} crew duty(ies) and {returnRoutes.Count} return charter(s).");
            return total;
        }

        public TacSimCharterContractAuditModel.StudioCharterPackFullHealResult TriggerHealCharterPackFull()
        {
            if (_doc == null || !_doc.IsObject) return null;
            var res = TacSimCharterContractAuditModel.HealPackFull(_doc, _catalog != null ? _catalog.Ports : null);
            if (res.Changed)
            {
                _onCommitDoc?.Invoke(
                    res.Doc,
                    $"Healed charter pack ({res.TotalActions} action(s): Grade {res.BeforeGrade} {res.BeforeScore}% -> Grade {res.AfterGrade} {res.AfterScore}%).");
            }
            return res;
        }

        public int TriggerRepairQuestIntegrity()
        {
            if (_doc == null || !_doc.IsObject) return 0;
            var quests = TacSimContentStudioModel.ExtractQuestModels(_doc);
            var active = FindQuest(quests, _selectedEntryId);
            if (active == null) return 0;
            int fixedCount = TacSimQuestIntegrityModel.RepairQuestIntegrity(active, _catalog);
            if (fixedCount > 0)
                _onCommitDoc?.Invoke(TacSimContentStudioModel.ApplyQuestModelToDoc(_doc, active, _catalog), $"Healed {fixedCount} integrity issue(s) on {active.EntryId}.");
            return fixedCount;
        }

        public TacSimQuestIntegrityModel.StudioQuestPackHealResult TriggerHealQuestPackIntegrity()
        {
            if (_doc == null || !_doc.IsObject) return new TacSimQuestIntegrityModel.StudioQuestPackHealResult();
            var healed = TacSimQuestIntegrityModel.HealPackIntegrity(_doc, _catalog, _packId, out var res);
            if (res.Healed)
                _onCommitDoc?.Invoke(healed, res.Summary);
            return res;
        }

        public int TriggerQualifyBarePrerequisites()
        {
            if (_doc == null || !_doc.IsObject) return 0;
            var updated = TacSimNpcDialogueSimModel.QualifyBareQuestPrerequisites(_doc, _packId, out int count);
            if (count > 0)
                _onCommitDoc?.Invoke(updated, $"Qualified {count} bare quest prerequisite(s) with '{_packId}/' prefix.");
            return count;
        }

        public bool TriggerAddQuestFromTemplate(string templateId, bool chainFromSelected = false)
        {
            if (_doc == null || !_doc.IsObject) return false;
            var quests = TacSimContentStudioModel.ExtractQuestModels(_doc);
            var active = chainFromSelected ? FindQuest(quests, _selectedEntryId) : null;
            var nextDoc = TacSimContentStudioModel.CreateQuestFromTemplate(
                _doc,
                templateId,
                _packId,
                _catalog,
                out StudioQuestModel created,
                active);
            if (created == null)
            {
                if (_detailText != null)
                    _detailText.text = TacSimContentStudioModel.QuestTemplateProblem(templateId, _packId, _catalog);
                return false;
            }
            _selectedEntryId = created.EntryId;
            string msg = active != null
                ? $"Chained {created.Title} ({created.EntryId}) after {active.EntryId}."
                : $"Added {created.Title} ({created.EntryId}) from template {templateId}.";
            _onCommitDoc?.Invoke(nextDoc, msg);
            return true;
        }

        public int TriggerAutoWireActiveQuest()
        {
            if (_doc == null || !_doc.IsObject) return 0;
            var quests = TacSimContentStudioModel.ExtractQuestModels(_doc);
            var active = FindQuest(quests, _selectedEntryId);
            if (active == null) return 0;
            int changed = TacSimContentStudioModel.AutoWireQuestCheckpoints(active, _catalog, _packId);
            if (changed > 0)
            {
                _onCommitDoc?.Invoke(
                    TacSimContentStudioModel.ApplyQuestModelToDoc(_doc, active, _catalog),
                    $"Auto-wired {changed} checkpoint(s) on {active.EntryId} from live catalog.");
            }
            return changed;
        }

        public StudioNpcProbeResult ProbeActiveNpc(string query)
        {
            if (_doc == null || !_doc.IsObject) return null;
            var npcs = TacSimContentStudioModel.ExtractNpcModels(_doc);
            var active = FindNpc(npcs, _selectedEntryId);
            if (active == null) return null;
            var lorePools = TacSimContentStudioModel.ExtractLorePools(_doc);
            LastNpcProbeResult = TacSimNpcDialogueSimModel.ProbeDialogue(active, query, lorePools);
            if (_detailText != null)
                _detailText.text = $"Probe [{LastNpcProbeResult.Verdict}]: {LastNpcProbeResult.SimulatedReply}";
            return LastNpcProbeResult;
        }

        public bool TriggerAddNpcFromPreset(string presetId, string roomPack = null, string room = null)
        {
            if (_doc == null || !_doc.IsObject) return false;
            var npcs = TacSimContentStudioModel.ExtractNpcModels(_doc);
            var active = FindNpc(npcs, _selectedEntryId);
            string resolvedPack = !string.IsNullOrWhiteSpace(roomPack)
                ? roomPack
                : (active != null ? active.RoomPack : null);
            string resolvedRoom = !string.IsNullOrWhiteSpace(room)
                ? room
                : (active != null ? active.Room : null);
            var nextDoc = TacSimNpcDialogueSimModel.CreateNpcFromRolePreset(
                _doc,
                presetId,
                out StudioNpcModel created,
                resolvedPack,
                resolvedRoom,
                _catalog);
            if (created == null) return false;
            _selectedEntryId = created.EntryId;
            _onCommitDoc?.Invoke(nextDoc, $"Added {created.Name} ({created.EntryId}) from preset {presetId}.");
            return true;
        }

        public int TriggerSyncActiveNpcCommands()
        {
            if (_doc == null || !_doc.IsObject) return 0;
            var npcs = TacSimContentStudioModel.ExtractNpcModels(_doc);
            var active = FindNpc(npcs, _selectedEntryId);
            if (active == null) return 0;
            int before = active.CommandRefs.Count;
            var synced = TacSimNpcDialogueSimModel.SyncRecommendedCommands(active);
            int added = Math.Max(0, synced.Count - before);
            if (added == 0) return 0;
            active.CommandRefs.Clear();
            active.CommandRefs.AddRange(synced);
            _onCommitDoc?.Invoke(
                TacSimContentStudioModel.ApplyNpcModelToDoc(_doc, active, _catalog),
                $"Synced {added} command ref(s) onto {active.EntryId}.");
            return added;
        }

        public int TriggerSyncAllPackCommands()
        {
            if (_doc == null || !_doc.IsObject) return 0;
            var synced = TacSimCastPackAuditModel.SyncAllPackCommands(_doc, out int updatedNpcs, out int addedCommands);
            if (updatedNpcs > 0)
            {
                _onCommitDoc?.Invoke(
                    synced,
                    $"Synced {addedCommands} command ref(s) across {updatedNpcs} cast member(s).");
            }
            return addedCommands;
        }

        public void SetCastDailyTokenCap(long cap)
        {
            CastDailyTokenCap = Math.Max(1000L, cap);
            if (_doc != null && _mode == ContentStudioTab.Npcs) RenderNpcNetwork();
        }

        public TacSimCastPackAuditModel.StudioCastPackFullHealResult TriggerHealCastPackFull()
        {
            if (_doc == null || !_doc.IsObject) return null;
            var res = TacSimCastPackAuditModel.HealPackFull(_doc, _catalog, CastDailyTokenCap);
            if (res.Changed)
                _onCommitDoc?.Invoke(res.Doc, res.Summary);
            return res;
        }

        public StudioCastPackDialogueQaReport RunCastPackDialogueQa()
        {
            LastCastDialogueQa = TacSimNpcDialogueSimModel.RunCastPackDialogueQa(_doc);
            return LastCastDialogueQa;
        }

        public StudioCastPackDialogueAutoGroundResult TriggerAutoGroundCastDialogue()
        {
            if (_doc == null || !_doc.IsObject) return null;
            var res = TacSimNpcDialogueSimModel.AutoGroundCastPackDialogue(_doc);
            LastCastDialogueQa = res.AfterReport;
            if (res.Changed && res.Doc != null)
                _onCommitDoc?.Invoke(res.Doc, res.Summary);
            return res;
        }

        public TacSimCastPackAuditModel.StudioCastPackHealResult TriggerHealCastPackHygiene()
        {
            if (_doc == null || !_doc.IsObject) return new TacSimCastPackAuditModel.StudioCastPackHealResult();
            var healed = TacSimCastPackAuditModel.HealPackHygieneAndBudget(_doc, _catalog, out var res, CastDailyTokenCap);
            if (res.Healed)
            {
                _onCommitDoc?.Invoke(
                    healed,
                    $"Healed cast hygiene & budget (cmds {res.CommandsFixed}, fallbacks +{res.FallbacksAdded}, lore +{res.OrphanPoolsBound}/-{res.DanglingTagsPruned}, budgets scaled {res.TokenBudgetsScaled}).");
            }
            return res;
        }

        public void Refresh(ContentStudioTab mode, string packId, JsonNode doc, string selectedEntryId, ContentStudioCatalog catalog)
        {
            if (_mode != mode || _packId != (packId ?? string.Empty)) CloseRolePicker();
            _mode = mode;
            _packId = packId ?? string.Empty;
            _doc = doc;
            _selectedEntryId = selectedEntryId ?? string.Empty;
            _catalog = catalog ?? ContentStudioCatalog.Empty();

            if (_doc == null || !_doc.IsObject)
            {
                _headerText.text = mode == ContentStudioTab.Quests ? "Quest Prerequisite DAG" : "NPC Station Roster Network";
                _telemetryText.text = "Select a pack to visualize.";
                _detailText.text = string.Empty;
                HideAllTiles();
                return;
            }

            if (mode == ContentStudioTab.Quests)
                RenderQuestDag();
            else
                RenderNpcNetwork();
        }

        public bool TriggerDuplicateSelected()
        {
            if (_doc == null || !_doc.IsObject) return false;
            if (_mode == ContentStudioTab.Quests)
            {
                var quests = TacSimContentStudioModel.ExtractQuestModels(_doc);
                var active = FindQuest(quests, _selectedEntryId);
                if (active == null) return false;
                var next = TacSimContentStudioModel.DuplicateQuestInDoc(_doc, active, out string copyId);
                if (string.IsNullOrEmpty(copyId)) return false;
                _selectedEntryId = copyId;
                _onCommitDoc?.Invoke(next, $"Duplicated {active.EntryId} as {copyId}.");
                return true;
            }
            var npcs = TacSimContentStudioModel.ExtractNpcModels(_doc);
            var activeNpc = FindNpc(npcs, _selectedEntryId);
            if (activeNpc == null) return false;
            var nextDoc = TacSimContentStudioModel.DuplicateNpcInDoc(_doc, activeNpc, out string npcCopyId);
            if (string.IsNullOrEmpty(npcCopyId)) return false;
            _selectedEntryId = npcCopyId;
            _onCommitDoc?.Invoke(nextDoc, $"Duplicated {activeNpc.EntryId} as {npcCopyId}.");
            return true;
        }

        public bool TriggerRemoveSelected()
        {
            if (_doc == null || !_doc.IsObject || string.IsNullOrEmpty(_selectedEntryId)) return false;
            if (_mode == ContentStudioTab.Quests)
            {
                if (_catalog != null)
                {
                    for (int i = 0; i < _catalog.Packs.Count; i++)
                    {
                        if (string.Equals(_catalog.Packs[i].Id, _packId, StringComparison.Ordinal) &&
                            _catalog.Packs[i].LatchedVersion.HasValue)
                        {
                            return false;
                        }
                    }
                }
                string removedId = _selectedEntryId;
                var next = TacSimContentStudioModel.RemoveQuestFromDoc(_doc, removedId, out bool removed);
                if (!removed) return false;
                _selectedEntryId = string.Empty;
                _onCommitDoc?.Invoke(next, $"Removed quest {removedId}.");
                return true;
            }
            var codeBoundIds = new List<string>();
            if (_catalog != null)
            {
                for (int i = 0; i < _catalog.Npcs.Count; i++)
                {
                    var cn = _catalog.Npcs[i];
                    if (cn.CodeBound || (cn.Latched && string.Equals(cn.EntryId, _selectedEntryId, StringComparison.Ordinal)))
                        codeBoundIds.Add(cn.EntryId);
                }
            }
            string removedNpcId = _selectedEntryId;
            var nextNpcDoc = TacSimContentStudioModel.RemoveNpcFromDoc(_doc, removedNpcId, codeBoundIds, out bool removedNpc);
            if (!removedNpc) return false;
            _selectedEntryId = string.Empty;
            _onCommitDoc?.Invoke(nextNpcDoc, $"Removed NPC {removedNpcId}.");
            return true;
        }

        public bool TriggerMoveCheckpoint(int index, int delta)
        {
            if (_mode != ContentStudioTab.Quests || _doc == null || !_doc.IsObject) return false;
            var quests = TacSimContentStudioModel.ExtractQuestModels(_doc);
            var active = FindQuest(quests, _selectedEntryId);
            if (active == null) return false;
            if (!TacSimContentStudioModel.MoveQuestCheckpoint(active, index, delta)) return false;
            _onCommitDoc?.Invoke(
                TacSimContentStudioModel.ApplyQuestModelToDoc(_doc, active, _catalog),
                $"Reordered checkpoint #{index + 1} on {active.EntryId}.");
            return true;
        }

        public void TriggerQuickAction(int slot)
        {
            if (_doc == null || !_doc.IsObject) return;
            if (_mode == ContentStudioTab.Quests)
            {
                var quests = TacSimContentStudioModel.ExtractQuestModels(_doc);
                StudioQuestModel active = FindQuest(quests, _selectedEntryId);
                if (slot == 1)
                {
                    string entryId = TacSimContentStudioModel.NextUniqueEntryId(_doc, "quest", "quest");
                    var q = new StudioQuestModel
                    {
                        EntryId = entryId,
                        Title = "New Corridor Invitation",
                        Npc = "npc.oduya",
                        NpcPack = "neighborhood.ceres_freeport",
                        Destination = "ceres",
                        Introduction = "Bring the record back to my desk when the run is done.",
                        Completion = "The captain completed the work and returned.",
                    };
                    if (active != null)
                    {
                        q.PrerequisiteKind = "completed";
                        q.PrerequisiteQuest = !string.IsNullOrWhiteSpace(_packId)
                            ? _packId + "/" + active.EntryId
                            : active.EntryId;
                    }
                    q.Checkpoints.Add(new StudioQuestCheckpoint
                    {
                        Id = "step_1",
                        Title = "Check Registry",
                        RoomPack = "neighborhood.ceres_freeport",
                        RoomEntry = "room.c05_registry",
                    });
                    _selectedEntryId = q.EntryId;
                    _onCommitDoc?.Invoke(TacSimContentStudioModel.ApplyQuestModelToDoc(_doc, q, _catalog), "Added chained quest " + q.EntryId + ".");
                }
                else if (slot == 2 && active != null && active.Checkpoints.Count < TacSimContentStudioModel.MaxQuestCheckpoints)
                {
                    int idx = active.Checkpoints.Count + 1;
                    string cpId = TacSimContentStudioModel.NextUniqueCheckpointId(active.Checkpoints, "step");
                    active.Checkpoints.Add(new StudioQuestCheckpoint
                    {
                        Id = cpId,
                        Title = "Checkpoint " + idx,
                        RoomPack = "neighborhood.ceres_freeport",
                        RoomEntry = "room.c05_registry",
                    });
                    _onCommitDoc?.Invoke(TacSimContentStudioModel.ApplyQuestModelToDoc(_doc, active, _catalog), "Added checkpoint #" + idx + " to " + active.EntryId + ".");
                }
                else if (slot == 3 && active != null)
                {
                    active.PrerequisiteKind = "open";
                    active.PrerequisiteQuest = string.Empty;
                    _onCommitDoc?.Invoke(TacSimContentStudioModel.ApplyQuestModelToDoc(_doc, active, _catalog), "Cleared prerequisite on " + active.EntryId + ".");
                }
            }
            else
            {
                var npcs = TacSimContentStudioModel.ExtractNpcModels(_doc);
                StudioNpcModel active = FindNpc(npcs, _selectedEntryId);
                if (active != null && _rolePickerFor == active.EntryId && slot >= 1 && slot <= Roles.Length)
                {
                    PickRole(active, Roles[slot - 1]);
                }
                else if (slot == 1)
                {
                    string entryId = TacSimContentStudioModel.NextUniqueEntryId(_doc, "npc", "specialist");
                    string slug = entryId.StartsWith("npc.", StringComparison.Ordinal) ? entryId.Substring(4) : entryId;
                    var npc = new StudioNpcModel
                    {
                        Slug = slug,
                        EntryId = entryId,
                        Name = "New Corridor Specialist",
                        Tier = "minor",
                        RoomPack = "neighborhood.ceres_freeport",
                        Room = "room.c10_slack_line",
                        Persona = "Practical corridor hand with clean logbooks.",
                        Background = "Worked Freeport drydocks and Belt hauler watches.",
                        SpeechStyle = "Clipped and direct.",
                        Role = "station",
                    };
                    npc.Tags.Add("corridor_trade");
                    _selectedEntryId = npc.EntryId;
                    _onCommitDoc?.Invoke(TacSimContentStudioModel.ApplyNpcModelToDoc(_doc, npc, _catalog), "Added station NPC " + npc.EntryId + ".");
                }
                else if (slot == 2 && active != null)
                {
                    _rolePickerFor = active.EntryId;
                    RenderNpcActions(active);
                }
                else if (slot == 3 && active != null)
                {
                    if (!active.Tags.Contains("corridor_trade")) active.Tags.Add("corridor_trade");
                    else if (!active.Tags.Contains("port_ceres")) active.Tags.Add("port_ceres");
                    else return;
                    _onCommitDoc?.Invoke(TacSimContentStudioModel.ApplyNpcModelToDoc(_doc, active, _catalog), "Updated lore tags on " + active.EntryId + ".");
                }
            }
        }

        private void CloseRolePicker()
        {
            _rolePickerFor = _armedRole = _armedRoleText = string.Empty;
        }

        /// <summary>Give the NPC the role. If that removes a contract, name it and ask for a second press.</summary>
        private void PickRole(StudioNpcModel npc, string role)
        {
            string from = npc.Role;
            if (role == from)
            {
                CloseRolePicker();
                RenderNpcNetwork();
                return;
            }
            var next = TacSimNpcDialogueSimModel.ChangeNpcRole(_doc, npc, role, out var removed);
            string lost = string.Join(", ", removed);
            if (removed.Count > 0 && _armedRole != role + "|" + lost)
            {
                _armedRole = role + "|" + lost;
                _armedRoleText = $"This removes {lost} and its terms from the pack. Press the button again to go on, or Keep {from} to leave it.";
                npc.Role = from;
                RenderNpcActions(npc);
                return;
            }
            CloseRolePicker();
            RenderNpcActions(npc);
            _onCommitDoc?.Invoke(next, $"{npc.EntryId} is now {role}." + (removed.Count > 0 ? $" Removed {lost}." : string.Empty));
        }

        private void RenderNpcActions(StudioNpcModel active)
        {
            if (active == null || _rolePickerFor != active.EntryId)
            {
                CloseRolePicker();
                SetActions("Add NPC", "Change Role", "Add Lore Tag");
                return;
            }
            var labels = new string[Roles.Length];
            for (int i = 0; i < Roles.Length; i++)
            {
                labels[i] = Roles[i] == active.Role ? $"Keep {Roles[i]}"
                    : _armedRole.StartsWith(Roles[i] + "|", StringComparison.Ordinal) ? $"Press again: {Roles[i]}"
                    : $"Make {Roles[i]}";
            }
            SetActions(labels[0], labels[1], labels[2]);
            _detailText.text = _armedRoleText.Length > 0 ? _armedRoleText : $"Choose a role for {active.Name}, now {active.Role}.";
        }

        private void RenderQuestDag()
        {
            var quests = TacSimContentStudioModel.ExtractQuestModels(_doc);
            var dag = TacSimQuestNpcGraphModel.BuildQuestDagLayout(_packId, quests, _catalog);
            LastQuestCampaignReadiness = TacSimQuestIntegrityModel.AnalyzeCampaignReadiness(quests, _catalog, _packId);
            LastQuestIntegrityReport = LastQuestCampaignReadiness.Audit;
            var suiteInput = new List<TacSimQuestIntegrityModel.StudioQuestSuitePackInput>
            {
                new TacSimQuestIntegrityModel.StudioQuestSuitePackInput { PackId = _packId },
            };
            suiteInput[0].Quests.AddRange(quests);
            LastCatalogQuestCoverage = TacSimQuestIntegrityModel.AuditCatalogQuestCoverage(suiteInput, _catalog);
            LastQuestCampaignReport = TacSimNpcDialogueSimModel.SimulateQuestCampaign(_packId, quests);
            LastGiverWorkloadReport = TacSimQuestNpcGraphModel.AuditGiverWorkload(quests, _catalog);
            var active = FindQuest(quests, _selectedEntryId);
            if (active != null) _selectedEntryId = active.EntryId;

            _headerText.text = $"Quest Prerequisite & Choice DAG  ({_packId} — {quests.Count} quests, {dag.Edges.Count} edges, Integrity {LastQuestIntegrityReport.PackScore}%, Readiness {LastQuestCampaignReadiness.CampaignReadinessGrade} {LastQuestCampaignReadiness.CampaignReadinessScore}%)";
            var tel = new StringBuilder();
            tel.AppendLine(dag.Warnings.Count == 0
                ? $"Graph Valid  |  Max Chain Depth: {dag.MaxRank + 1}  |  Cross-pack pins: {CountCrossPack(dag.Edges)}"
                : $"Warnings ({dag.Warnings.Count}): {dag.Warnings[0]}");
            tel.AppendLine($"Campaign {LastQuestCampaignReport.CampaignHealthScore}%  |  Effective ~{LastQuestCampaignReport.EffectiveCampaignMinutes:0.#} min  |  Critical Path: {LastQuestCampaignReport.MaxChainDepth} quests ({LastQuestCampaignReport.CriticalPathMinutes:0.#} min)");
            tel.AppendLine(LastCatalogQuestCoverage.Summary);
            if (active != null)
            {
                LastQuestPacingReport = TacSimNpcDialogueSimModel.AnalyzeQuestPacing(active);
                tel.Append($"Selected: {active.Title} ({active.EntryId})  |  Giver: {active.Npc}  |  Steps: {active.Checkpoints.Count}/{TacSimContentStudioModel.MaxQuestCheckpoints}  |  Pacing {LastQuestPacingReport.PacingScore}% (~{LastQuestPacingReport.EstimatedMinutes:0.#} min)");
            }
            _telemetryText.text = tel.ToString();
            LastCharterPackReadiness = TacSimCharterContractAuditModel.AnalyzePackReadiness(_doc, _catalog != null ? _catalog.Ports : null);
            LastCharterContractAudit = LastCharterPackReadiness.Audit;
            LastCharterCoverageYield = LastCharterPackReadiness.Coverage;
            LastCatalogCharterPortfolio = TacSimCharterContractAuditModel.IsCharterPortfolioPackDoc(_doc)
                ? TacSimCharterContractAuditModel.AuditCatalogCharterPortfolio(new[]
                {
                    new TacSimCharterContractAuditModel.StudioCharterPortfolioPackInput
                    {
                        PackId = string.IsNullOrEmpty(_packId) ? "active_charter" : _packId,
                        Doc = _doc,
                    },
                }, _catalog != null ? _catalog.Ports : null)
                : null;
            if (LastCharterContractAudit.CrewCount > 0 || LastCharterContractAudit.PassengerCount > 0)
            {
                _telemetryText.text += $"\nCharter Contracts ({LastCharterContractAudit.ContractScore}% · Pack Readiness {LastCharterPackReadiness.ReadinessScore}% {LastCharterPackReadiness.Grade}, {LastCharterPackReadiness.AutoFixableCount} fixable · Coverage {LastCharterCoverageYield.CharterReadinessScore}% {LastCharterCoverageYield.ReadinessGrade}): {LastCharterContractAudit.CrewCount} crew ({LastCharterCoverageYield.CoveredDutyCount}/4 duties) | {LastCharterContractAudit.PassengerCount} passengers (return {LastCharterCoverageYield.ReturnCoveragePct}%, funding {LastCharterContractAudit.TotalPassengerFundingCr} cr)";
                if (LastCatalogCharterPortfolio != null)
                    _telemetryText.text += "\n" + LastCatalogCharterPortfolio.Summary;
            }

            int count = Math.Min(dag.Nodes.Count, MaxGraphTiles);
            EnsureTiles(count);
            ActiveTileCount = count;

            int cols = Math.Max(1, dag.MaxRank + 1);
            var rowsPerRank = new Dictionary<int, int>();
            for (int i = 0; i < count; i++)
            {
                int r = dag.Nodes[i].Rank;
                rowsPerRank.TryGetValue(r, out int c);
                rowsPerRank[r] = c + 1;
            }

            float colW = 1f / cols;
            for (int i = 0; i < _tiles.Count; i++)
            {
                bool vis = i < count;
                _tiles[i].gameObject.SetActive(vis);
                if (!vis) continue;
                var n = dag.Nodes[i];
                int rowsInCol = Math.Max(1, rowsPerRank[n.Rank]);
                float rowH = 1f / rowsInCol;
                float x0 = n.Rank * colW;
                float y1 = 1f - n.Row * rowH;
                float y0 = Math.Max(0f, y1 - rowH);
                SetRect(_tiles[i].GetComponent<RectTransform>(), new Vector2(x0, y0), new Vector2(x0 + colW, y1), new Vector2(4f, 4f), new Vector2(-4f, -4f));

                _tileIds[i] = n.EntryId;
                _tileSelectable[i] = !n.External;
                bool selected = !n.External && string.Equals(n.EntryId, _selectedEntryId, StringComparison.Ordinal);

                Color bg = n.External
                    ? new Color(0.24f, 0.20f, 0.10f)
                    : n.Warnings.Count > 0
                        ? new Color(0.38f, 0.14f, 0.16f)
                        : selected
                            ? new Color(0.16f, 0.42f, 0.58f)
                            : new Color(0.09f, 0.16f, 0.24f);
                _tileImages[i].color = bg;
                string tag = n.External ? "[EXT]" : $"[{n.CheckpointCount} steps]";
                string choice = !string.IsNullOrEmpty(n.ChoiceGroup) ? $"\nchoice {n.ChoiceGroup}:{n.ChoicePath}" : string.Empty;
                _tileLabels[i].text = $"{n.Title}\n{n.Npc} {tag}{choice}";
            }

            if (active != null)
            {
                var sb = new StringBuilder("Checkpoint Flow: ");
                for (int i = 0; i < active.Checkpoints.Count; i++)
                {
                    if (i > 0) sb.Append(" -> ");
                    sb.Append($"{i + 1}.{active.Checkpoints[i].Title} ({active.Checkpoints[i].RoomEntry})");
                }
                _detailText.text = sb.ToString();
            }
            else
            {
                _detailText.text = "Click any quest node above or add a chained quest below.";
            }

            SetActions("Chain Quest", "Add Checkpoint", "Clear Prereq");
        }

        private void RenderNpcNetwork()
        {
            var npcs = TacSimContentStudioModel.ExtractNpcModels(_doc);
            var net = TacSimQuestNpcGraphModel.BuildNpcNetworkSummary(npcs, _catalog);
            LastCastReleaseGate = TacSimCastPackAuditModel.AnalyzeReleaseGate(_doc, _catalog, CastDailyTokenCap);
            LastCastPackAudit = LastCastReleaseGate.Audit;
            LastCastBudgetReport = LastCastReleaseGate.Budget;
            LastCatalogCastCoverage = TacSimCastPackAuditModel.AuditCatalogCastCoverage(_catalog);
            var active = FindNpc(npcs, _selectedEntryId);
            if (active != null) _selectedEntryId = active.EntryId;

            _headerText.text = $"Station Roster & Shared Lore-Pool Network  ({npcs.Count} NPCs · Gate {LastCastReleaseGate.Grade} {LastCastReleaseGate.ReadinessScore}% {(LastCastReleaseGate.ReadyForRelease ? "Ready" : "Blocked")} · Health {LastCastPackAudit.PackScore}% · Ops {LastCastBudgetReport.OpsReadinessGrade} {LastCastBudgetReport.OpsReadinessScore}%)";
            var tel = new StringBuilder();
            tel.AppendLine($"Rooms: {net.Clusters.Count}  |  Code-bound: {net.CodeBoundCount}  |  Shared Lore Tags: {net.LoreTagCounts.Count} ({net.TotalLoreLinks} links)");
            tel.AppendLine($"Token Budget: {LastCastBudgetReport.TotalDailyTokens}/{LastCastBudgetReport.DailyTokenCap} tok/day ({LastCastBudgetReport.BudgetUtilizationPct.ToString("0.#", CultureInfo.InvariantCulture)}%)  |  Fallbacks: {LastCastBudgetReport.FallbackCoveragePct.ToString("0.#", CultureInfo.InvariantCulture)}%  |  Lore Coverage: {LastCastBudgetReport.LoreCoveragePct.ToString("0.#", CultureInfo.InvariantCulture)}%");
            LastCastDialogueQa = TacSimNpcDialogueSimModel.RunCastPackDialogueQa(_doc);
            if (active != null)
            {
                var budgets = TacSimQuestNpcGraphModel.ComputeNpcByteBudgets(active);
                var lorePools = TacSimContentStudioModel.ExtractLorePools(_doc);
                LastNpcPromptPreview = TacSimNpcDialogueSimModel.AssemblePromptPreview(active, lorePools);
                LastNpcDialogueBattery = TacSimNpcDialogueSimModel.RunNpcDialogueBattery(active, lorePools);
                tel.Append($"Selected {active.Name} ({active.Role})  |  Prompt ~{LastNpcPromptPreview.EstimatedTokens}/{LastNpcPromptPreview.TierTokenCap} tok ({LastNpcPromptPreview.AttachedLoreCount} lore)  |  QA Battery {LastNpcDialogueBattery.GroundingScorePct}% ({LastNpcDialogueBattery.PassedCount}/{LastNpcDialogueBattery.TotalCount})  |  ");
                for (int i = 0; i < budgets.Count; i++)
                {
                    if (i > 0) tel.Append("  |  ");
                    tel.Append($"{budgets[i].Label}: {budgets[i].Bytes}/{budgets[i].MaxBytes} B ({budgets[i].Percent}%)");
                }
            }
            _telemetryText.text = tel.ToString();
            LastCharterPackReadiness = TacSimCharterContractAuditModel.AnalyzePackReadiness(_doc, _catalog != null ? _catalog.Ports : null);
            LastCharterContractAudit = LastCharterPackReadiness.Audit;
            LastCharterCoverageYield = LastCharterPackReadiness.Coverage;
            LastCatalogCharterPortfolio = TacSimCharterContractAuditModel.IsCharterPortfolioPackDoc(_doc)
                ? TacSimCharterContractAuditModel.AuditCatalogCharterPortfolio(new[]
                {
                    new TacSimCharterContractAuditModel.StudioCharterPortfolioPackInput
                    {
                        PackId = string.IsNullOrEmpty(_packId) ? "active_charter" : _packId,
                        Doc = _doc,
                    },
                }, _catalog != null ? _catalog.Ports : null)
                : null;
            if (LastCharterContractAudit.CrewCount > 0 || LastCharterContractAudit.PassengerCount > 0)
            {
                _telemetryText.text += $"\nCharter Contracts ({LastCharterContractAudit.ContractScore}% · Pack Readiness {LastCharterPackReadiness.ReadinessScore}% {LastCharterPackReadiness.Grade}, {LastCharterPackReadiness.AutoFixableCount} fixable · Coverage {LastCharterCoverageYield.CharterReadinessScore}% {LastCharterCoverageYield.ReadinessGrade}): {LastCharterContractAudit.CrewCount} crew ({LastCharterCoverageYield.CoveredDutyCount}/4 duties) | {LastCharterContractAudit.PassengerCount} passengers (return {LastCharterCoverageYield.ReturnCoveragePct}%, funding {LastCharterContractAudit.TotalPassengerFundingCr} cr)";
                if (LastCatalogCharterPortfolio != null)
                    _telemetryText.text += "\n" + LastCatalogCharterPortfolio.Summary;
            }

            int count = Math.Min(npcs.Count, MaxGraphTiles);
            EnsureTiles(count);
            ActiveTileCount = count;

            int cols = Math.Max(1, Math.Min(4, count));
            int rows = Math.Max(1, (count + cols - 1) / cols);
            float w = 1f / cols;
            float h = 1f / rows;

            for (int i = 0; i < _tiles.Count; i++)
            {
                bool vis = i < count;
                _tiles[i].gameObject.SetActive(vis);
                if (!vis) continue;
                var n = npcs[i];
                int col = i % cols;
                int row = i / cols;
                float y1 = 1f - row * h;
                float y0 = Math.Max(0f, y1 - h);
                SetRect(_tiles[i].GetComponent<RectTransform>(), new Vector2(col * w, y0), new Vector2((col + 1) * w, y1), new Vector2(4f, 4f), new Vector2(-4f, -4f));

                _tileIds[i] = n.EntryId;
                _tileSelectable[i] = true;
                bool selected = string.Equals(n.EntryId, _selectedEntryId, StringComparison.Ordinal);
                Color roleBg = n.Role == "crew"
                    ? new Color(0.12f, 0.28f, 0.22f)
                    : n.Role == "passenger"
                        ? new Color(0.24f, 0.16f, 0.30f)
                        : new Color(0.10f, 0.18f, 0.28f);
                _tileImages[i].color = selected ? new Color(0.18f, 0.44f, 0.60f) : roleBg;
                _tileLabels[i].text = $"{n.Name} [{n.Role}]\n{n.Room}\ntags: {n.Tags.Count}";
            }

            if (net.Warnings.Count > 0)
                _detailText.text = "Warnings: " + string.Join(" | ", net.Warnings);
            else if (active != null)
                _detailText.text = $"Room: {active.RoomPack} :: {active.Room}  |  Tags: {string.Join(", ", active.Tags)}";
            else
                _detailText.text = "Select an NPC tile above or switch to Form View to edit full prose.";

            RenderNpcActions(active);
        }

        private void BuildUi()
        {
            _headerText = CreateText(_root.transform, "Quest DAG & NPC Network", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.88f, 0.94f, 1f));
            SetRect(_headerText.rectTransform, new Vector2(0f, 1f), new Vector2(0.78f, 1f), new Vector2(0f, -24f), Vector2.zero);

            var formBtn = CreateButton(_root.transform, "Form View", new Color(0.20f, 0.24f, 0.34f), () => _onSwitchToForm?.Invoke());
            SetRect(formBtn.GetComponent<RectTransform>(), new Vector2(0.80f, 1f), new Vector2(1f, 1f), new Vector2(0f, -24f), Vector2.zero);

            var telBg = CreatePanel(_root.transform, "GraphTelemetry", new Vector2(0f, 0.76f), new Vector2(1f, 1f), new Vector2(0f, 2f), new Vector2(0f, -28f), new Color(0.03f, 0.06f, 0.11f, 0.96f), TacSimUiTheme.ChromeKind.Input);
            _telemetryText = CreateText(telBg.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.76f, 0.92f, 0.96f));
            SetRect(_telemetryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 4f), new Vector2(-8f, -4f));

            var canvasBg = CreatePanel(_root.transform, "GraphCanvas", new Vector2(0f, 0.26f), new Vector2(1f, 0.75f), Vector2.zero, Vector2.zero, new Color(0.02f, 0.05f, 0.09f, 0.98f), TacSimUiTheme.ChromeKind.Card);
            _canvasArea = CreatePanel(canvasBg.transform, "GraphTiles", Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, -6f), Color.clear).transform;

            var ctrlBg = CreatePanel(_root.transform, "GraphControls", new Vector2(0f, 0f), new Vector2(1f, 0.25f), Vector2.zero, Vector2.zero, new Color(0.04f, 0.07f, 0.12f, 0.95f), TacSimUiTheme.ChromeKind.Input);
            _detailText = CreateText(ctrlBg.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.82f, 0.88f, 0.96f));
            SetRect(_detailText.rectTransform, new Vector2(0f, 0.38f), new Vector2(1f, 1f), new Vector2(8f, 2f), new Vector2(-8f, -4f));

            AddActionChip(ctrlBg.transform, "Action 1", 0.01f, 0.32f, () => TriggerQuickAction(1), out _actionLbl1);
            AddActionChip(ctrlBg.transform, "Action 2", 0.34f, 0.65f, () => TriggerQuickAction(2), out _actionLbl2);
            AddActionChip(ctrlBg.transform, "Action 3", 0.67f, 0.99f, () => TriggerQuickAction(3), out _actionLbl3);
        }

        private void EnsureTiles(int needed)
        {
            while (_tiles.Count < needed)
            {
                int idx = _tiles.Count;
                var btn = CreateButton(_canvasArea, string.Empty, new Color(0.10f, 0.18f, 0.28f), () => OnTileClicked(idx));
                var lbl = btn.GetComponentInChildren<Text>();
                if (lbl != null) lbl.fontSize = 10;
                _tiles.Add(btn);
                _tileImages.Add(btn.GetComponent<Image>());
                _tileLabels.Add(lbl);
                _tileIds.Add(string.Empty);
                _tileSelectable.Add(false);
            }
        }

        private void HideAllTiles()
        {
            ActiveTileCount = 0;
            for (int i = 0; i < _tiles.Count; i++) _tiles[i].gameObject.SetActive(false);
        }

        private void OnTileClicked(int idx)
        {
            if (idx < 0 || idx >= _tileIds.Count || !_tileSelectable[idx]) return;
            _selectedEntryId = _tileIds[idx];
            _onSelectEntry?.Invoke(_selectedEntryId);
        }

        private void SetActions(string a, string b, string c)
        {
            if (_actionLbl1 != null) _actionLbl1.text = a;
            if (_actionLbl2 != null) _actionLbl2.text = b;
            if (_actionLbl3 != null) _actionLbl3.text = c;
        }

        private static int CountCrossPack(List<StudioQuestDagEdge> edges)
        {
            int c = 0;
            for (int i = 0; i < edges.Count; i++) if (edges[i].CrossPack) c++;
            return c;
        }

        private static StudioQuestModel FindQuest(List<StudioQuestModel> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i].EntryId, id, StringComparison.Ordinal)) return list[i];
            return list.Count > 0 ? list[0] : null;
        }

        private static StudioNpcModel FindNpc(List<StudioNpcModel> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i].EntryId, id, StringComparison.Ordinal)) return list[i];
            return list.Count > 0 ? list[0] : null;
        }

        private void AddActionChip(Transform parent, string label, float x0, float x1, Action onClick, out Text lblText)
        {
            var btn = CreateButton(parent, label, new Color(0.14f, 0.24f, 0.34f), onClick);
            SetRect(btn.GetComponent<RectTransform>(), new Vector2(x0, 0.06f), new Vector2(x1, 0.36f), Vector2.zero, Vector2.zero);
            lblText = btn.GetComponentInChildren<Text>();
            if (lblText != null) lblText.fontSize = 11;
        }

        private static void SetRect(RectTransform rt, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            if (rt == null) return;
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = oMin;
            rt.offsetMax = oMax;
        }

        private static GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color bg, TacSimUiTheme.ChromeKind kind = TacSimUiTheme.ChromeKind.Panel)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            SetRect(rt, aMin, aMax, oMin, oMax);
            var img = go.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg, kind);
            return go;
        }

        private Text CreateText(Transform parent, string text, int size, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            var t = go.AddComponent<Text>();
            t.font = _font;
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = align;
            t.color = color;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        private Button CreateButton(Transform parent, string label, Color bg, Action onClick)
        {
            var go = new GameObject("Btn_" + label);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            var img = go.AddComponent<Image>();
            var btn = go.AddComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: true, accent: false);
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            var txt = CreateText(go.transform, label, 11, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.92f, 0.96f, 1f));
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 0f), new Vector2(-4f, 0f));
            return btn;
        }
    }
}
