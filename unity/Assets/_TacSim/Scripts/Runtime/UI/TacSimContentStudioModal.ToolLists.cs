// Which tools the Tools panel has on each tab, and what each one calls. A tool is offered only for the kinds
// of file and entry that it can work on.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed partial class TacSimContentStudioModal
    {
        // ---- The boxes ----

        private static StudioToolField Box(string label, string start = "") =>
            new StudioToolField { Label = label, Start = () => start };

        private static StudioToolField MayBox(string label, string start = "") =>
            new StudioToolField { Label = label, Start = () => start, Optional = true };

        /// <summary>A box that takes one of a few words.</summary>
        private static StudioToolField Pick(string label, params string[] choices) =>
            new StudioToolField { Label = label, Start = () => choices.Length > 0 ? choices[0] : string.Empty, Choices = () => choices, OnlyChoices = true };

        /// <summary>A box whose Next button goes through what is there now, and which takes any other text too.</summary>
        private static StudioToolField Hint(string label, Func<List<string>> choices) =>
            new StudioToolField { Label = label, Start = () => First(choices()), Choices = choices };

        private static StudioToolField MayHint(string label, Func<List<string>> choices) =>
            new StudioToolField { Label = label, Choices = choices, Optional = true };

        private static StudioToolField MayPick(string label, params string[] choices) =>
            new StudioToolField { Label = label, Choices = () => choices, OnlyChoices = true, Optional = true };

        private static string First(List<string> list) => list.Count > 0 ? list[0] : string.Empty;

        // ---- The tools ----

        /// <summary>A tool that acts at once. The status line says what it did.</summary>
        private static StudioTool Do(string label, string note, Action<StudioToolInput> run, params StudioToolField[] fields) =>
            new StudioTool { Label = label, Note = note, Fields = fields, Run = i => { run(i); return null; } };

        /// <summary>A tool that lists what it changes in the open document, and changes it at the second press.</summary>
        private static StudioTool Ask(string label, string note, Action<StudioToolInput> run, params StudioToolField[] fields) =>
            new StudioTool { Label = label, Note = note, Fields = fields, AsksFirst = true, Run = i => { run(i); return null; } };

        /// <summary>A tool that only tells the author something.</summary>
        private static StudioTool Tell(string label, string note, Func<StudioToolInput, string> run, params StudioToolField[] fields) =>
            new StudioTool { Label = label, Note = note, Fields = fields, Run = run };

        private List<StudioTool> ToolsOfTab()
        {
            var tools = new List<StudioTool>();
            if (ActiveTab == ContentStudioTab.Workspace)
            {
                AddWorkspaceTools(tools);
            }
            else if (ActiveDocument != null)
            {
                switch (ActiveTab)
                {
                    case ContentStudioTab.Stations: AddStationTools(tools); break;
                    case ContentStudioTab.Npcs: AddNpcTools(tools); break;
                    case ContentStudioTab.Quests: AddQuestTools(tools); break;
                    case ContentStudioTab.Units: AddUnitTools(tools); break;
                    case ContentStudioTab.Looks: AddLookTools(tools); break;
                    case ContentStudioTab.Components: AddComponentTools(tools); break;
                    case ContentStudioTab.Corridor: AddCorridorTools(tools); break;
                }
                AddPackTools(tools);
            }
            AddCatalogTools(tools);
            return tools;
        }

        // ---- What the boxes can choose from ----

        private JsonNode OpenDef()
        {
            var entries = ActiveDocument != null ? ActiveDocument["entries"] : null;
            var entry = entries != null && entries.IsObject && !string.IsNullOrEmpty(SelectedEntryId) ? entries[SelectedEntryId] : null;
            return entry != null && entry.IsObject ? entry["def"] : JsonNode.NewObject();
        }

        private string OpenKind()
        {
            var entries = ActiveDocument != null ? ActiveDocument["entries"] : null;
            var entry = entries != null && entries.IsObject && !string.IsNullOrEmpty(SelectedEntryId) ? entries[SelectedEntryId] : null;
            return entry != null && entry.IsObject ? entry.Str("kind", string.Empty) : string.Empty;
        }

        // The words that a list of objects has under one key.
        private static List<string> WordsOf(JsonNode list, string key)
        {
            var words = new List<string>();
            var rows = list != null ? list.AsArray() : null;
            for (int i = 0; rows != null && i < rows.Count; i++)
                if (rows[i].IsObject) words.Add(rows[i].Str(key, string.Empty));
            return words;
        }

        private static List<string> KeysOf(JsonNode map)
        {
            var keys = new List<string>();
            var rows = map != null ? map.AsObject() : null;
            if (rows != null) foreach (var kv in rows) keys.Add(kv.Key);
            return keys;
        }

        // The places in a list, counted from 1.
        private static List<string> PlacesOf(JsonNode list)
        {
            var places = new List<string>();
            var rows = list != null ? list.AsArray() : null;
            for (int i = 1; rows != null && i <= rows.Count; i++) places.Add(i.ToString(CultureInfo.InvariantCulture));
            return places;
        }

        private List<string> GoodIds() => Catalog.Goods.ConvertAll(g => g.Id);
        private List<string> UnitIds() => Catalog.Units.ConvertAll(u => u.UnitId);
        private List<string> PortIds() => Catalog.Ports.ConvertAll(p => p.Id);

        private static string Lines(string head, IEnumerable<string> lines)
        {
            var sb = new StringBuilder(head);
            foreach (string line in lines) sb.Append('\n').Append(line);
            return sb.ToString();
        }

        // ---- Stations ----

        private void AddStationTools(List<StudioTool> tools)
        {
            var view = _stationLayoutView;
            var plan = view.CurrentBlueprint;
            if (plan == null) return;
            int from = tools.Count;
            List<string> rooms() => plan.Rooms.ConvertAll(r => r.Id);
            List<string> exits() => plan.Exits.ConvertAll(e => e.Id);
            List<string> items() => plan.Items.ConvertAll(i => i.Id);

            tools.Add(Do("Rename Deck", "Names the deck that is shown.", i => view.TriggerRenameActiveDeck(i.Text(0)), Box("Name")));
            tools.Add(Do("Remove Deck", "Removes the deck that is shown. A deck with rooms stays.", i =>
            {
                if (!view.TriggerRemoveActiveDeck(out string error)) ErrorMessage = error;
            }));
            tools.Add(Do("Duplicate Room", "Copies the selected room beside it.", i => view.TriggerDuplicateSelectedRoom()));
            tools.Add(Do("Tidy Deck", "Lays the rooms of the deck out without overlaps.", i => view.TriggerAutoArrangeActiveDeck()));
            tools.Add(Ask("Repair Floor Plan", "Mends rooms that overlap or lie off the grid.", i => view.TriggerAutoPackStationGeometry()));
            tools.Add(Do("Stamp Wing", "Adds a group of joined rooms to the deck, linked to the selected room.",
                i => view.TriggerStampWing(i.Text(0)),
                Pick("Wing", "market_wing", "dock_airlock", "repair_bay", "vertical_core")));
            tools.Add(Do("Connect Rooms", "Adds a way between two rooms.",
                i => view.TriggerConnectRooms(i.Text(0), i.Text(1), i.Text(2), i.Yes(3)),
                Hint("From room", rooms), Hint("To room", rooms), Pick("Way", TacSimStationAtlasRules.PortalModes), Pick("One way", "no", "yes")));
            tools.Add(Do("Kind of New Ways", "What the Connect Exit button of the map makes from now on.", i =>
            {
                view.SetConnectExitOptions(i.Text(0), i.Yes(1));
                StatusMessage = $"Connect Exit makes a {i.Text(0)}{(i.Yes(1) ? " that leads one way" : string.Empty)}.";
            }, Pick("Way", TacSimStationAtlasRules.PortalModes), Pick("One way", "no", "yes")));
            tools.Add(Do("Change Exit", "Sets how an exit is passed, its lock and who sees it. An empty lock or sight takes the old one away.",
                i => view.TriggerUpdateExit(i.Text(0), i.Text(1), i.Text(2), i.Text(3)),
                Hint("Exit", exits), Pick("Way", TacSimStationAtlasRules.PortalModes), MayBox("Lock"), MayBox("Sight")));
            tools.Add(Do("Remove Exit", "Removes one exit.", i => view.TriggerRemoveExit(i.Text(0)), Hint("Exit", exits)));
            tools.Add(Do("Remove Feature", "Removes a counter, a wall or another feature of the floor.",
                i => view.TriggerRemoveFeature(i.Text(0)), Hint("Feature", () => plan.Features.ConvertAll(f => f.Id))));
            tools.Add(Do("Change Storefront Item", "Changes the manifold of a shop. An empty box leaves that part as it is.",
                i => view.TriggerUpdateStorefrontItem(i.Text(0), i.TextOrNull(1), i.TextOrNull(2), i.TextOrNull(3)),
                Hint("Item", items), MayBox("Name"), MayBox("Description"), MayHint("Room", rooms)));
            tools.Add(Do("Remove Storefront Item", "Removes the manifold of a shop.", i => view.TriggerRemoveStorefrontItem(i.Text(0)), Hint("Item", items)));

            tools.Add(Tell("Walking Route", "The shortest way between two rooms.", i =>
            {
                string line = view.FormatWalkRouteSummary(i.Text(0), i.Text(1), i.Yes(2));
                return view.LastWalkRoute == null ? line : Lines(line, view.LastWalkRoute.Steps.ConvertAll(s => $"{s.FromRoomId} -> {s.ToRoomId}"));
            }, Hint("From room", rooms), Hint("To room", rooms), Pick("Through locks", "no", "yes")));
            tools.Add(Tell("Show Occupancy", "Colors the rooms by how many people are in them, or stops it.", i =>
            {
                view.ToggleOccupancyHeatmap();
                return view.OccupancyHeatmapMode ? "The rooms are colored by the people in them. Close the tools to see it." : "The rooms have their own colors again.";
            }));
            tools.Add(Tell("Show Walkability", "Colors the rooms by how they can be reached, or stops it.", i =>
            {
                view.ToggleWalkabilityOverlay();
                return view.WalkabilityOverlayMode ? "The rooms are colored by how they are reached. Close the tools to see it." : "The rooms have their own colors again.";
            }));
            tools.Add(Tell("Floor Plan Audit", "Overlaps, gaps and rooms off the grid.", i =>
            {
                var audit = view.RunStationGeometryAudit();
                return Lines($"Advice score {audit.GeometryScore}%", audit.Findings.ConvertAll(f => $"[{f.Code}] {f.Message}"));
            }));
            tools.Add(Tell("Deck as SVG", "The deck that is shown, as a drawing to copy into a file.", i => view.ExportActiveDeckSvg()));

            tools.Add(Ask("Add Missing Way Back", "Adds the exit back for the first exit that leads one way only.", i => view.TriggerRepairFirstOneWayExit()));
            tools.Add(Ask("Repair Walkability", "Adds the ways that are missing.", i => view.TriggerRepairAllWalkability()));
            tools.Add(Ask("Add Escape Hatch", "Adds a hatch from a room to a way out.",
                i => view.TriggerAddEmergencyBulkheadEscape(i.Text(0)), MayHint("From room", rooms)));
            tools.Add(Ask("Link Bypass Corridor", "Adds a way around a room that all others go through.",
                i => view.TriggerLinkRedundantBypassCorridor(i.Text(0)), MayHint("Around room", rooms)));
            tools.Add(Ask("Cut Long Texts", "Cuts each text of a room that is over the server's limit.", i => view.TriggerCutLongProse()));
            tools.Add(Ask("Repair Port Roles", "Mends the rooms that the port names.", i => view.TriggerRepairPortBindings()));
            tools.Add(Ask("Repair Port Access", "Mends the port's rooms, its berths and the ways between them.", i => view.TriggerOptimizePortAccess()));
            tools.Add(Ask("Repair Station", "All the repairs of a station in one step.", i => view.TriggerHealStationReleaseGateFull()));

            List<string> people() => WordsUnder(view.CompanionCastDoc, "npc");
            List<string> shops() => PlacesOf(view.CompanionLaneDoc?["entries"]?[view.CompanionPortId]?["def"]?["vendors"]);
            tools.Add(WithCompanions("Add or Change Person", "Changes a person of the station's cast. An empty box leaves that part as it is. Without an id it adds a minor person to the selected room.",
                i =>
                {
                    if (view.TriggerUpsertStationNpc(i.Text(0), i.Text(1), i.Text(2), i.Text(3), i.TextOrNull(4)).Length == 0)
                        ErrorMessage = "A new person needs a name.";
                },
                MayHint("Person", people), MayBox("Name"), MayPick("Tier", "minor", "major", "extra"), MayBox("Persona"), MayHint("Room", rooms)));
            tools.Add(WithCompanions("Move Person", "Moves a person of the cast to another room.",
                i => view.TriggerReassignStationNpcRoom(i.Text(0), i.Text(1)), Hint("Person", people), Hint("Room", rooms)));
            tools.Add(WithCompanions("Remove Person", "Takes a person out of the station's cast.",
                i => view.TriggerRemoveStationNpc(i.Text(0)), Hint("Person", people)));
            var spread = WithCompanions("Spread the Cast", "Moves people from crowded rooms to empty ones.", i => RebalanceCast());
            spread.AsksFirst = true;
            spread.Changes = i => ChangesOfRebalance();
            tools.Add(spread);
            tools.Add(WithCompanions("Add or Change Shop", "Changes a shop of the trade lane. An empty box leaves that part as it is. Without a number it adds one to the selected room; the good, its price and its stock are for a new shop only.",
                i =>
                {
                    int? at = i.TextOrNull(0) != null ? (int?)i.Index(0) : null;
                    if (at >= shops().Count) throw new StudioToolProblem($"The port has {shops().Count} shop(s).");
                    // The server refuses a shop for which nobody signs.
                    if (at == null && (i.TextOrNull(1) == null || i.TextOrNull(3) == null)) throw new StudioToolProblem("A new shop needs an organization and somebody who signs for it.");
                    view.TriggerUpsertStationVendor(at, i.Text(1), i.Text(2), i.Text(3), i.Text(4), i.Int(5), i.Int(6));
                },
                MayHint("Shop number", shops), MayBox("Organization"), MayHint("Room", rooms), MayHint("Signs for it", people), Hint("First good", GoodIds), Box("Asks", "12"), Box("Stock", "500")));
            tools.Add(WithCompanions("Move Shop", "Moves a shop to another room. An empty signatory leaves the old one.",
                i => view.TriggerReassignStationVendorRoom(i.Index(0), i.Text(1), i.TextOrNull(2)), Hint("Shop number", shops), Hint("Room", rooms), MayHint("Signs for it", people)));
            tools.Add(WithCompanions("Remove Shop", "Takes a shop out of the trade lane.",
                i => view.TriggerRemoveStationVendor(i.Index(0)), Hint("Shop number", shops)));

            for (int i = from; i < tools.Count; i++) tools[i].Says = tools[i].Says ?? (() => view.DiagnosticsText);
        }

        private static List<string> WordsUnder(JsonNode pack, string kind)
        {
            var ids = new List<string>();
            var entries = pack != null ? pack["entries"].AsObject() : null;
            if (entries != null)
                foreach (var kv in entries)
                    if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == kind) ids.Add(kv.Key);
            return ids;
        }

        // A tool that changes the cast or the lane of the open station. They are read when it is first used.
        private StudioTool WithCompanions(string label, string note, Action<StudioToolInput> run, params StudioToolField[] fields)
        {
            string stationId = SelectedDocumentId;
            return Do(label, note, input =>
            {
                if (_stationLayoutView.HasCompanionDocs)
                {
                    run(input);
                    return;
                }
                ReadCompanions(stationId);
            }, fields);
        }

        private void ReadCompanions(string stationId)
        {
            if (IsSideLoading())
            {
                ErrorMessage = "The cast and the lane are still being read.";
                return;
            }
            string castId = TacSimStationLayoutModel.CastPackIdForStation(stationId);
            string laneId = TacSimGlobalSearchModel.ResolveLanePackId(Catalog);
            LoadPacks("The cast and the trade lane", new List<string> { castId, laneId }, null, packs =>
            {
                if (!string.Equals(SelectedDocumentId, stationId, StringComparison.Ordinal)) return;
                var cast = packs[castId];
                var lane = packs[laneId];
                string port = Catalog.Ports.Find(p => string.Equals(p.Area, stationId, StringComparison.Ordinal))?.Id;
                _stationLayoutView.SetCompanionDocs(cast.Doc, castId, PathOfPack(castId), lane.Doc, laneId, PathOfPack(laneId), port, cast.Baseline, lane.Baseline);
                StatusMessage = "The cast and the trade lane are read. Press Run again.";
                ShowToolResult(StatusMessage);
            });
        }

        private string PathOfPack(string packId)
        {
            var pack = Catalog.Packs.Find(p => string.Equals(p.Id, packId, StringComparison.Ordinal));
            return pack != null ? pack.RepoPath : string.Empty;
        }

        // Who would move, with their tier: a major person is not moved unseen (B-156).
        private string ChangesOfRebalance()
        {
            if (!_stationLayoutView.HasCompanionDocs)
            {
                ErrorMessage = string.Empty;
                ReadCompanions(SelectedDocumentId);
                throw new StudioToolProblem(ErrorMessage.Length > 0 ? ErrorMessage : StatusMessage);
            }
            _stationLayoutView.TriggerOccupancyRebalanceOnCastDoc(_stationLayoutView.CompanionCastDoc, out _);
            return string.Join("; ", _stationLayoutView.LastOccupancyRebalancePlan.Moves.ConvertAll(m => $"{m.NpcName} ({m.NpcTier}): {m.FromRoomId} to {m.ToRoomId}"));
        }

        private void RebalanceCast()
        {
            var cast = _stationLayoutView.CompanionCastDoc;
            if (cast == null) return;
            string castId = TacSimStationLayoutModel.CastPackIdForStation(SelectedDocumentId);
            var next = _stationLayoutView.TriggerOccupancyRebalanceOnCastDoc(cast, out int moves);
            if (moves > 0) _stationLayoutView.CommitCastDoc(next, $"Moved {moves} person(s) of {castId} to other rooms.");
        }

        // ---- NPCs and quests ----

        private void AddNpcTools(List<StudioTool> tools)
        {
            var view = _questNpcView;
            int from = tools.Count;
            tools.Add(Do("Add Person from Role", "Adds a person with the terms and the texts of a role. Without a room it takes that of the selected one.",
                i => view.TriggerAddNpcFromPreset(i.Text(0), i.TextOrNull(1), i.TextOrNull(2)),
                Pick("Role", new List<StudioNpcRolePresetSpec>(TacSimNpcDialogueSimModel.NpcRolePresets).ConvertAll(p => p.Id).ToArray()),
                MayHint("Station", () => Catalog.Stations.ConvertAll(s => s.PackId)), MayBox("Room")));
            tools.Add(Do("Duplicate Person", "Copies the selected person under a new id.", i => view.TriggerDuplicateSelected()));
            tools.Add(Do("Remove Person", "Takes the selected person out. One that the game's code names, or that the world holds, stays.", i =>
            {
                if (!view.TriggerRemoveSelected()) ErrorMessage = "This person stays: the game's code names them, or the world holds them already.";
            }));
            tools.Add(Do("Move Person to Port", "Gives the selected person a room at a port, and the port's name in their terms.", i =>
            {
                var npc = FindSelectedNpc(TacSimContentStudioModel.ExtractNpcModels(ActiveDocument));
                if (npc == null) return;
                TacSimContentStudioModel.RelocateNpcToPort(npc, i.Text(0), Catalog);
                CommitFromView(TacSimContentStudioModel.ApplyNpcModelToDoc(ActiveDocument, npc, Catalog), $"Moved {npc.EntryId} to {npc.RoomPack}/{npc.Room}.");
            }, Hint("Port", PortIds)));
            tools.Add(Do("Remove Lore Pool", "Takes a pool of shared lore out of the pack.", i =>
            {
                var next = TacSimContentStudioModel.RemoveLorePoolFromDoc(ActiveDocument, i.Text(0), out bool removed);
                if (removed) CommitFromView(next, $"Removed the lore pool {i.Text(0)}.");
            }, Hint("Pool", () => WordsUnder(ActiveDocument, "lore"))));
            tools.Add(Ask("Sync Commands", "Adds the commands that the selected person's texts speak of.", i => view.TriggerSyncActiveNpcCommands()));
            tools.Add(Ask("Sync Commands of All", "The same for every person of the pack.", i => view.TriggerSyncAllPackCommands()));
            tools.Add(Tell("Ask the Person", "What the selected person would answer from their texts, without a language model.", i =>
            {
                var probe = view.ProbeActiveNpc(i.Text(0));
                return probe != null ? $"[{probe.Verdict}] {probe.SimulatedReply}" : "No person is selected.";
            }, Box("Question", "Where can I find work?")));
            tools.Add(Tell("Dialogue Check", "The answers of the whole pack to the usual questions.", i => {
                var qa = view.RunCastPackDialogueQa();
                return Lines(qa.Summary, qa.Findings.ConvertAll(f => $"{f.EntryId}: {f.Message}"));
            }));
            for (int i = from; i < tools.Count; i++) tools[i].Says = () => view.DetailText;
        }

        private void AddQuestTools(List<StudioTool> tools)
        {
            var view = _questNpcView;
            int from = tools.Count;
            tools.Add(Do("Add Quest from Template", "Adds a quest with its checkpoints. It can wait for the selected quest.",
                i => view.TriggerAddQuestFromTemplate(i.Text(0), i.Yes(1)),
                Pick("Template", new List<(string Id, string Label, string BaseSlug)>(TacSimContentStudioModel.QuestTemplates).ConvertAll(t => t.Id).ToArray()),
                Pick("After the selected quest", "no", "yes")));
            tools.Add(Do("Duplicate Quest", "Copies the selected quest under a new id.", i => view.TriggerDuplicateSelected()));
            tools.Add(Do("Remove Quest", "Takes the selected quest out. A quest of a pack that the world holds stays.", i =>
            {
                if (!view.TriggerRemoveSelected()) ErrorMessage = "This quest stays: the world holds its pack already.";
            }));
            tools.Add(Do("Move Checkpoint", "Moves a checkpoint of the selected quest up or down.",
                i => view.TriggerMoveCheckpoint(i.Index(0), i.Text(1) == "up" ? -1 : 1), Box("Checkpoint number", "1"), Pick("Way", "up", "down")));
            tools.Add(Ask("Auto-Wire Rooms", "Fills the empty rooms and people of the selected quest's checkpoints.", i => view.TriggerAutoWireActiveQuest()));
            tools.Add(Ask("Qualify Prerequisites", "Puts the pack's id before each prerequisite that has none.", i => view.TriggerQualifyBarePrerequisites()));
            tools.Add(Ask("Repair Quests", "Mends what the server refuses in the pack's quests.", i =>
            {
                var next = TacSimQuestIntegrityModel.HealPackIntegrity(ActiveDocument, Catalog, SelectedDocumentId, out var healed);
                if (!ReferenceEquals(next, ActiveDocument)) CommitFromView(next, healed.Summary);
            }));
            for (int i = from; i < tools.Count; i++) tools[i].Says = () => view.DetailText;
        }

        // ---- Units ----

        private void AddUnitTools(List<StudioTool> tools)
        {
            var view = _unitDesignerView;
            var unit = view.CurrentModel;
            if (unit == null) return;
            List<string> sections() => unit.Sections.ConvertAll(s => s.Id);
            List<string> rooms() => unit.InteriorRooms.ConvertAll(r => r.Id);
            var parts = new List<string>();
            for (int i = 1; i <= unit.Components.Count; i++) parts.Add(i.ToString(CultureInfo.InvariantCulture));

            tools.Add(Do("New Design from This Unit", "Starts a design of the world's own registry from the open unit and its look. Publish Live keeps it there, and the game fields it after the next restart.",
                i => StartDesign(i.Text(0)), Box("Name")));
            if (OpenDesign() != null)
                tools.Add(Do("Design Version", "A published design never changes, so a change to it needs the next version.",
                    i => CommitIfChanged(TacSimUnitDesignModel.SetPackVersion(ActiveDocument, i.Int(0)), $"Set the version of the design to {i.Text(0)}."),
                    Box("Version", ActiveDocument["manifest"].Int("version", 1).ToString(CultureInfo.InvariantCulture))));
            tools.Add(Do("Identity and Heat", "An empty box leaves that part as it is.",
                i => view.TriggerUpdateUnitIdentity(i.TextOrNull(0), i.TextOrNull(1), i.IntOrNull(2), i.IntOrNull(3), i.IntOrNull(4), i.TextOrNull(5)),
                MayBox("Label"), MayBox("Class"), MayBox("Sensor height, cm"), MayBox("Most heat"), MayBox("Heat lost per second"), MayBox("Note")));
            tools.Add(Do("Section Armor", "Sets the armor of one side of a section.",
                i => view.TriggerUpdateSectionFacetArmor(i.Text(0), i.Text(1), i.Int(2)),
                Hint("Section", sections), Pick("Side", "front", "left", "right", "rear", "top", "bottom"), Box("Armor", "10")));
            tools.Add(Do("Section Internals", "Adds to the internals of the selected section, or takes away with a minus.",
                i => view.TriggerAdjustSelectedSectionInternals(i.Int(0)), Box("Change by", "5")));
            tools.Add(Do("Scale Armor", "Multiplies the armor of every section.", i => view.TriggerScaleAllArmor(i.Number(0)), Box("Factor", "1.1")));
            tools.Add(Do("Mirror Armor", "Gives the left and the right side the same armor.", i => view.TriggerMirrorSymmetricArmor()));
            tools.Add(Do("Spread Armor", "Spreads the same total armor in another way.", i => view.TriggerApplyArmorProfile(i.Text(0)),
                Pick("Profile", "balanced_line", "frontal_assault", "flank_escort", "all_round_brawler")));
            tools.Add(Do("Mount Core", "Adds a compute core to the selected section.", i => view.TriggerMountCore(i.Text(0)), Hint("Core", () => new List<string>(TacSimUnitDesignerModel.KnownCores))));
            tools.Add(Do("Mount Plant", "Adds a power plant to the selected section.", i => view.TriggerMountPlant(i.Text(0)), Hint("Plant", () => new List<string>(TacSimUnitDesignerModel.KnownPlants))));
            tools.Add(Do("Change Part", "Puts another part in the place of one.", i =>
                {
                    int at = i.Index(0);
                    if (at >= unit.Components.Count) throw new StudioToolProblem($"The unit has {unit.Components.Count} part(s).");
                    string role = unit.Components[at].RoleKind;
                    string wants = KindOfPart(i.Text(1));
                    if (wants != null && wants != (role == "ecm" || role == "eccm" ? "sensor" : role)) throw new StudioToolProblem($"Part {i.Text(0)} is a {role}, and {i.Text(1)} is a {wants}.");
                    view.TriggerUpdateComponentRef(at, i.Text(1));
                },
                Hint("Part number", () => parts), Hint("New part", () =>
                {
                    var known = new List<string>(TacSimUnitDesignerModel.KnownWeapons);
                    known.AddRange(TacSimUnitDesignerModel.KnownSensors);
                    known.AddRange(TacSimUnitDesignerModel.KnownCores);
                    known.AddRange(TacSimUnitDesignerModel.KnownPlants);
                    return known;
                })));
            tools.Add(Do("Remove Part", "Takes a part out.", i => view.TriggerRemoveComponent(i.Index(0)), Hint("Part number", () => parts)));
            tools.Add(Ask("Loadout Preset", "Replaces all the parts of a ground unit.", i => view.TriggerApplyLoadoutPreset(i.Text(0)),
                Pick("Loadout", Array.ConvertAll(TacSimUnitDesignerModel.UnitLoadoutPresets, p => p.Id))));
            tools.Add(Do("Mobility", "An empty box leaves that part as it is.",
                i => view.TriggerUpdateMobility(i.IntOrNull(0), i.IntOrNull(1), i.IntOrNull(2), i.IntOrNull(3)),
                MayBox("Top speed, cm/s"), MayBox("Speeds up, cm/s2"), MayBox("Brakes, cm/s2"), MayBox("Turns, mdeg/s")));
            tools.Add(Ask("Sync Requires", "Pins the packs that the unit's parts come from, and drops the others.", i => view.TriggerSyncUnitRequires()));

            tools.Add(Do("Hit Weight", "Sets how often a shot from one side hits a section.",
                i => CommitIfChanged(TacSimUnitVulnerabilityModel.UpdateFacetBandWeight(ActiveDocument, i.Text(0), i.Text(1), i.Int(2)), $"Set the hit weight of {i.Text(1)} from the {i.Text(0)}."),
                // Only the sides that the tables have: another one would need a silhouette too (B-393).
                Pick("Side", WordsOf(UnitDef()["facets"], "band").ToArray()), Hint("Section", sections), Box("Weight", "10")));
            tools.Add(Do("Add Consequence", "What happens when a section is lost.",
                i => CommitIfChanged(TacSimUnitVulnerabilityModel.AddSectionConsequence(ActiveDocument, i.Text(0), i.Text(1), i.TextOrNull(2), i.IntOrNull(3), i.TextOrNull(4), i.Text(5).Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries)), $"Added {i.Text(1)} to {i.Text(0)}."),
                Hint("Section", sections), Pick("What", "destroy_unit", "disable_motion", "disable_motion_when_all_of", "slow", "no_turn_toward", "remove_weapons"),
                MayHint("Loses the guns of", sections), MayBox("Slower by, percent"), MayBox("No turn toward"), MayBox("All of these sections")));
            tools.Add(Do("Remove Consequence", "Takes a consequence of a section away.",
                i => CommitIfChanged(TacSimUnitVulnerabilityModel.RemoveSectionConsequence(ActiveDocument, i.Text(0), i.Index(1)), $"Removed consequence {i.Text(1)} of {i.Text(0)}."),
                Hint("Section", sections), Box("Consequence number", "1")));
            tools.Add(Ask("Repair Hit Tables", "Mends what the server refuses in the hit tables.", i => view.TriggerHealVulnerabilityIntegrity()));

            if (unit.HasLogistics)
            {
                tools.Add(Do("Stowage Bay", "Sets what a bay holds at most.", i => view.TriggerUpdateStowageBay(i.Text(0), i.IntOrNull(1), i.IntOrNull(2)),
                    Hint("Bay", () => KeysOf(UnitDef()["logistics"]["stowage"])), MayBox("Mass, kg"), MayBox("Volume, l")));
                tools.Add(Tell("Mission", "Judges the ship for a mission.", i =>
                {
                    view.SetMissionProfile(i.Text(0));
                    return view.TelemetryText;
                }, Pick("Mission", Array.ConvertAll(TacSimShipLogisticsRailAuditModel.MissionProfiles, p => p.Id))));
                tools.Add(Tell("Voyage of Many Legs", "Judges the ship for a round of ports.", i =>
                {
                    view.SetConvoyMissionConfig(i.Text(0), i.Int(1), i.Yes(2));
                    return view.TelemetryText;
                }, Pick("Route", Array.ConvertAll(TacSimShipLogisticsRailAuditModel.ConvoyRoutePresets, p => p.Id)), Box("Cargo, percent", "100"), Pick("Refuels at ports", "yes", "no")));
                tools.Add(Do("Size Tank and Provisions", "Gives the ship the propellant and provisions of a mission.", i => view.TriggerAutoSizeForMission(i.Text(0)),
                    Pick("Mission", Array.ConvertAll(TacSimShipLogisticsRailAuditModel.MissionProfiles, p => p.Id))));
                tools.Add(Ask("Repair Logistics", "Mends what the server refuses in the ship's logistics and drive.", i => view.TriggerRepairLogisticsRail()));
                tools.Add(Ask("Repair Flight", "Mends the logistics, the drive and the berths.", i => view.TriggerHealShipFlightLogistics()));
            }
            if (unit.HasInterior)
            {
                tools.Add(Do("Connect Compartments", "Adds a hatch between two rooms of the ship.", i => view.TriggerConnectShipCompartments(i.Text(0), i.Text(1)), Hint("From", rooms), Hint("To", rooms)));
                tools.Add(Do("Remove Compartment", "Takes a room out of the ship.", i => view.TriggerRemoveInteriorRoom(i.Text(0)), Hint("Room", rooms)));
                tools.Add(Ask("Sync Berths", "Gives the ship's rooms as many berths as its logistics say.", i => view.TriggerSyncShipBerths()));
                tools.Add(Ask("Repair Interior", "Mends what the server refuses in the ship's rooms.", i => view.TriggerHealShipInterior()));
                tools.Add(Ask("Repair Interior and Berths", "The same, and the berths with it.", i => view.TriggerHealShipInteriorFull()));
            }

            tools.Add(Tell("Duel", "Tries the unit against another. Next goes through the stock targets and the server's units.", i =>
            {
                double range = i.Number(1);
                return WithOpponent(i.Text(0), loaded =>
                {
                    view.SetDuelParameters(i.Text(0), range, i.Text(2), loaded);
                    return view.TelemetryText;
                });
            }, Hint("Against", () => OpponentIds(true)), Box("Range, m", "1000"), Pick("Side", "front", "side", "rear")));
            tools.Add(Tell("Compare", "Lays the unit beside another. The result can be copied into a pull request.", i =>
            {
                double range = i.Number(1);
                return WithOpponent(i.Text(0), loaded =>
                {
                    view.SetCompareTarget(i.Text(0), range, i.Text(2), loaded);
                    return view.ExportComparisonMarkdown();
                });
            }, Hint("With", () => OpponentIds(false)), Box("Range, m", "1000"), Pick("Side", "front", "side", "rear")));
            tools.Add(Tell("Matchup", "How even a fight with the unit of Compare is.", i =>
            {
                view.SetCompareGoalMode(i.Text(0));
                var parity = view.RunMatchupParityAudit();
                return $"Advice score {parity.MatchupScore}%\n{parity.Summary}";
            }, Pick("Goal", "parity", "counter", "survivor")));
            tools.Add(Ask("Tune for Matchup", "Changes armor and guns toward the goal of Matchup.", i => view.TriggerAutoTuneForMatchup()));
            tools.Add(Ask("Normalize to Class Median", "Brings a unit that is far off to the median armor of its class.", i => view.TriggerNormalizeToClassMedian()));
            tools.Add(Tell("Fleet Balance", "All the server's units of each class, as a table.", i => TacSimFleetBalanceModel.ExportMarkdownTable(TacSimFleetBalanceModel.BuildReport(Catalog.Units, unit))));
            tools.Add(Tell("Torpedo Screen", "How many torpedoes of a salvo get through.", i =>
            {
                var screen = TacSimCombatDuelModel.SimulateSpaceTorpedoScreen(i.Int(0), i.Int(1), i.Int(2));
                return $"{screen.InterceptedCount} of {screen.SalvoSize} stopped, {screen.LeakerCount} get through and do {screen.ExpectedHullDamage} damage ({screen.ScreenRating}).";
            }, Box("Lasers on defense", "1"), Box("Rotary guns", "2"), Box("Torpedoes", "4")));
        }

        // What a stock part is, or null for a part that this client does not know.
        private static string KindOfPart(string part)
        {
            if (Array.IndexOf(TacSimUnitDesignerModel.KnownWeapons, part) >= 0) return "weapon";
            if (Array.IndexOf(TacSimUnitDesignerModel.KnownSensors, part) >= 0) return "sensor";
            if (Array.IndexOf(TacSimUnitDesignerModel.KnownCores, part) >= 0) return "core";
            return Array.IndexOf(TacSimUnitDesignerModel.KnownPlants, part) >= 0 ? "power" : null;
        }

        private JsonNode UnitDef()
        {
            var entries = ActiveDocument["entries"].AsObject();
            if (entries != null)
                foreach (var kv in entries)
                    if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "unit") return kv.Value["def"];
            return JsonNode.NewObject();
        }

        private List<string> OpponentIds(bool itself)
        {
            var ids = new List<string>(TacSimCombatDuelModel.StockTargetIds);
            if (!itself) ids.Remove("mirror");
            foreach (string id in UnitIds()) ids.Add(TacSimCombatDuelModel.CatalogTargetPrefix + id);
            return ids;
        }

        // Read the file of a server's unit before the fight, because the catalog has only its sums.
        private string WithOpponent(string targetId, Func<UnitShipModel, string> fight)
        {
            string unitId = targetId.StartsWith(TacSimCombatDuelModel.CatalogTargetPrefix, StringComparison.Ordinal)
                ? targetId.Substring(TacSimCombatDuelModel.CatalogTargetPrefix.Length)
                : string.Empty;
            string packId = Catalog.Units.Find(u => u.UnitId == unitId)?.PackId;
            if (string.IsNullOrEmpty(packId)) return fight(null);
            var open = Workspace.Get(packId)?.CurrentDoc;
            if (open != null) return fight(TacSimUnitDesignerModel.Parse(open));
            string tool = _tool?.Label;
            string result = $"Reading {packId}...";
            LoadPacks("The other unit", new List<string> { packId }, null, packs =>
            {
                result = fight(TacSimUnitDesignerModel.Parse(packs[packId].Doc));
                StatusMessage = $"Read {packId}.";
                if (_tool?.Label == tool) ShowToolResult(result);
            });
            return ErrorMessage.Length > 0 ? ErrorMessage : result;
        }

        private void CommitIfChanged(JsonNode next, string message)
        {
            if (!ReferenceEquals(next, ActiveDocument)) CommitFromView(next, message);
        }

        // ---- Looks ----

        private void AddLookTools(List<StudioTool> tools)
        {
            var view = _lookStudioView;
            var look = view.CurrentLook;
            if (look == null) return;
            var stamps = new List<(string Id, string Label, string View)>(TacSimLookStudioModel.DollArchetypeStamps).ConvertAll(s => s.Id);
            tools.Add(Do("Name and Size", "An empty box leaves that part as it is.",
                i => view.UpdateLookMetadata(i.TextOrNull(0), i.TextOrNull(1), i.IntOrNull(2), i.IntOrNull(3)),
                MayBox("Label"), MayBox("Short name"), MayBox("Width, cm"), MayBox("Height, cm")));
            tools.Add(Do("Assign Model", "The baked model that draws the unit.", i => view.AssignModel(i.Text(0), i.Yes(1)),
                Hint("Model", () => Catalog.Models.ConvertAll(m => m.Id)), Pick("Take its size", "yes", "no")));
            tools.Add(Do("Detach Model", "Draws the unit without a model.", i => view.ClearModel()));
            tools.Add(Ask("Size from Model", "Gives the look the size of its model.", i => view.TriggerSyncModelSize()));
            tools.Add(Do("Bind Unit", "Adds a unit that this look draws.", i => view.AddBoundUnit(i.Text(0)), Hint("Unit", UnitIds)));
            tools.Add(Do("Unbind Unit", "Takes a unit away from this look.", i =>
            {
                if (look.Units.Contains(i.Text(0))) view.ToggleBoundUnit(i.Text(0));
            }, Hint("Unit", () => new List<string>(look.Units))));
            tools.Add(Do("Name a Gun", "The short name of a gun on the unit's card.", i => view.SetWeaponBadge(i.Text(0), i.Text(1)), Hint("Gun", () => GunSlotsOf(look)), Box("Short name")));
            tools.Add(Do("Remove Gun Name", "Takes the short name of a gun away.", i => view.RemoveWeaponBadge(i.Text(0)), Hint("Gun", () => new List<string>(look.Weapons.Keys))));
            tools.Add(Tell("Units without a Look", "Which look draws each unit of the server.", i =>
                Lines("Unit: look", TacSimLookStudioModel.ComputeCoverage(Catalog).ConvertAll(r => $"{r.UnitId}: {(r.CoveredByLookId.Length == 0 ? "none" : r.CoveredByLookId)}"))));

            tools.Add(Do("Stamp Doll", "Replaces the doll with a stock one.", i => view.ApplyArchetypeStamp(i.Text(0)), Pick("Doll", stamps.ToArray())));
            tools.Add(Do("Fit Doll to Units", "Replaces the doll with one that has every section of the bound units.", i => view.TriggerFitDollToBoundUnits()));
            if (look.Doll != null)
            {
                tools.Add(Do("Shift Doll", "Moves the doll in its grid. What leaves the grid is lost.", i => view.ShiftDollGrid(i.Int(0), i.Int(1)), Box("Right by", "1"), Box("Down by", "0")));
                tools.Add(Do("Flip Doll", "Turns the doll around, left to right.", i => view.FlipDollHorizontal()));
                tools.Add(Do("Mirror Doll", "Copies the left half onto the right, with left and right sides changed over.", i => view.MirrorLeftToRightDoll()));
                tools.Add(Do("Resize Doll", "Makes the grid larger or smaller.", i => view.ResizeDoll(i.Int(0), i.Int(1)),
                    Box("Width", look.Doll.Width.ToString(CultureInfo.InvariantCulture)), Box("Height", look.Doll.Height.ToString(CultureInfo.InvariantCulture))));
                tools.Add(Do("Add Glyph", "Adds a glyph to the legend of the doll.", i => view.AddLegendEntry(i.Glyph(0), i.Text(1), i.Text(2)),
                    Box("Glyph"), Hint("Section", () => SectionsOf(look)), MayBox("Side")));
                tools.Add(Do("Remove Glyph", "Takes a glyph out of the legend and off the doll.", i => view.RemoveLegendEntry(i.Glyph(0)),
                    Hint("Glyph", () => look.Doll.Legend.ConvertAll(e => e.Glyph.ToString()))));
            }
            tools.Add(Ask("Center Frames", "Centers the doll and the sprites in their grids.", i => view.TriggerAutoCenterFrames()));

            tools.Add(Ask("Starter Sprites", "Replaces the sprite sheet with a stock one.", i => view.CreateStarterSpriteSheet(i.Text(0), i.Text(1)),
                Pick("Kind", "vehicle", "walker", "drone", "corvette", "freighter", "turret"), Box("Gun", First(GunSlotsOf(look)))));
            var sheet = view.CurrentSheet;
            if (sheet == null) return;
            List<string> facings() => new List<string>(sheet.Facings.Keys);
            StudioToolField facing() => Hint("Facing", facings);
            StudioToolField pose() => Pick("Pose", "still", "moving", "wreck");
            tools.Add(Tell("Show Sprite", "One frame of a facing as text.", i =>
            {
                var f = sheet.Facings.TryGetValue(i.Text(0), out var found) ? found : null;
                var frame = f == null ? null : i.Text(1) == "still" ? f.Still : i.Text(1) == "wreck" ? f.Wreck : i.Index(2) < f.Moving.Count ? f.Moving[i.Index(2)] : null;
                return frame != null && frame.Count > 0 ? string.Join("\n", frame) : "The sheet has no such frame.";
            }, facing(), pose(), Box("Frame number", "1")));
            tools.Add(Tell("Step Animation", "The next frame that the game would draw.", i =>
            {
                var step = view.StepSpriteAnimation(i.Text(0), i.Text(1));
                return Lines(step.Mirrored ? "The other side, mirrored" : "As drawn", step.Rows);
            }, facing(), Pick("Mode", "moving", "still", "wreck")));
            tools.Add(Do("Paint Pixel", "Paints with the glyph of the palette. A point clears.", i => view.PaintSpritePixel(i.Text(0), i.Text(1), i.Index(2), i.Int(3), i.Int(4), i.Glyph(5)),
                facing(), pose(), Box("Frame number", "1"), Box("Column", "0"), Box("Row", "0"), Hint("Glyph", () => sheet.Palette.ConvertAll(p => p.Glyph.ToString()))));
            tools.Add(Do("Fill Pixels", "Fills the area of one glyph with another.", i => view.FloodFillSpriteFrame(i.Text(0), i.Text(1), i.Index(2), i.Int(3), i.Int(4), i.Glyph(5)),
                facing(), pose(), Box("Frame number", "1"), Box("Column", "0"), Box("Row", "0"), Hint("Glyph", () => sheet.Palette.ConvertAll(p => p.Glyph.ToString()))));
            tools.Add(Tell("Pick Glyph", "Takes the glyph of a pixel for the brush.", i => $"The brush paints {view.SampleSpriteGlyphAt(i.Text(0), i.Text(1), i.Index(2), i.Int(3), i.Int(4))}.",
                facing(), pose(), Box("Frame number", "1"), Box("Column", "0"), Box("Row", "0")));
            tools.Add(Do("Shift Frame", "Moves one frame. What leaves it is lost.", i => view.ShiftSpriteFrame(i.Text(0), i.Text(1), i.Index(2), i.Int(3), i.Int(4)),
                facing(), pose(), Box("Frame number", "1"), Box("Right by", "1"), Box("Down by", "0")));
            tools.Add(Do("Flip Frame", "Turns one frame around, left to right.", i => view.FlipSpriteFrameHorizontal(i.Text(0), i.Text(1), i.Index(2)), facing(), pose(), Box("Frame number", "1")));
            tools.Add(Do("Copy Still to Moving", "Puts the still frame in the place of a moving one.", i => view.CopyStillToMovingFrame(i.Text(0), i.Index(1)), facing(), Box("Frame number", "1")));
            tools.Add(Do("Add Moving Frame", "Adds a frame to a facing.", i => view.AddSpriteMovingFrame(i.Text(0)), facing()));
            tools.Add(Do("Remove Moving Frame", "Takes a frame of a facing away.", i => view.RemoveSpriteMovingFrame(i.Text(0), i.Index(1)), facing(), Box("Frame number", "1")));
            tools.Add(Do("Mirror Facing", "Draws one facing as the mirror of another. Without a second one it takes the opposite.", i =>
                view.MirrorSpriteFacing(i.Text(0), i.TextOrNull(1) ?? TacSimSpriteSheetModel.OppositeHorizontalFacing(i.Text(0))),
                facing(), MayHint("Onto", () => new List<string>(TacSimSpriteSheetModel.AllFacings))));
            tools.Add(Do("Eight Facings", "Adds the four slanted facings.", i => view.UpgradeSpritesToEightFacings()));
            tools.Add(Do("Resize Sprites", "Makes every frame larger or smaller.", i => view.ResizeSpriteSheet(i.Int(0), i.Int(1)),
                Box("Width", sheet.Width.ToString(CultureInfo.InvariantCulture)), Box("Height", sheet.Height.ToString(CultureInfo.InvariantCulture))));
            tools.Add(Do("Sprite Anchor", "The pixel that stands on the unit's place.", i => view.SetSpriteAnchor(i.Int(0), i.Int(1)),
                Box("Column", sheet.Anchor.X.ToString(CultureInfo.InvariantCulture)), Box("Row", sheet.Anchor.Y.ToString(CultureInfo.InvariantCulture))));
            tools.Add(Do("Place Muzzle", "The pixel that a gun fires from.", i => view.SetSpriteMuzzle(i.Text(0), i.Text(1), i.Int(2), i.Int(3)),
                facing(), Hint("Gun", () => GunSlotsOf(look)), Box("Column", "0"), Box("Row", "0")));
            tools.Add(Do("Remove Muzzle", "Takes the muzzle of a gun away.", i => view.RemoveSpriteMuzzle(i.Text(0), i.Text(1)), facing(), Hint("Gun", () => GunSlotsOf(look))));
            tools.Add(Ask("Sync Muzzles", "Gives each gun of the bound units a muzzle, and takes the others away.", i => view.TriggerSyncSpriteMuzzles()));
            tools.Add(Ask("Repair Sprites", "Mends what the server refuses in the sprite sheet.", i => view.TriggerRepairSpriteSheet()));
            tools.Add(Do("Boost Contrast", "Makes pixels that do not stand out lighter or darker.", i => view.TriggerEnhanceSpriteContrast()));
            tools.Add(Do("Paint Livery", "Paints the palette in the colors of a livery.", i => view.TriggerApplySpriteMaterialLivery(i.Text(0)), Pick("Livery", new List<string>(TacSimSpriteSheetModel.LiveryIds).ToArray())));
            tools.Add(Do("Animate Facings", "Gives a facing whose frames are all alike some motion.", i => view.TriggerAutoAnimateStaticFacings(out _)));
            tools.Add(Ask("Remove Sprites", "Takes the whole sprite sheet away.", i => view.ClearSpriteSheet()));
        }

        private List<string> GunSlotsOf(StudioUnitLookModel look)
        {
            var slots = new List<string>();
            foreach (var unit in Catalog.Units)
                if (look.Units.Contains(unit.UnitId))
                    foreach (string slot in unit.WeaponSlots)
                        if (!slots.Contains(slot)) slots.Add(slot);
            return slots;
        }

        private List<string> SectionsOf(StudioUnitLookModel look)
        {
            var sections = new List<string>();
            foreach (var unit in Catalog.Units)
                if (look.Units.Contains(unit.UnitId))
                    foreach (string section in unit.Sections)
                        if (!sections.Contains(section)) sections.Add(section);
            return sections;
        }

        // ---- Components ----

        private void AddComponentTools(List<StudioTool> tools)
        {
            var view = _componentStudioView;
            int from = tools.Count;
            switch (view.CurrentShape)
            {
                case ComponentDocShape.RulesPack: AddRulesPackTools(tools); break;
                case ComponentDocShape.GoodsTable:
                    tools.Add(Do("Stamp Good", "Adds a good with the measures of a kind.", i => view.TriggerStampGoodPreset(i.Text(0)),
                        Pick("Kind", "dense_bulk_trade", "bulky_crated_trade", "raw_hopper_ore", "munitions_crate")));
                    tools.Add(Tell("Plan Hold", "What fills a hold best.", i =>
                    {
                        view.SetCargoPlannerHull(i.Text(0));
                        return view.DetailText;
                    }, Pick("Hull", "dray", "dray_p")));
                    break;
                case ComponentDocShape.WorkshopTariff:
                    tools.Add(Do("Tariff Preset", "Replaces the schedule.", i => view.TriggerApplyWorkshopTariffPreset(i.Text(0)),
                        Pick("Schedule", TacSimWorkshopCabAuditModel.TariffPresetIds)));
                    tools.Add(Ask("Clamp to Bay Ceiling", "Lowers each fee that is over the most that a bay may ask.", i => view.TriggerClampWorkshopBayCeiling()));
                    break;
                case ComponentDocShape.CabTemplates:
                    tools.Add(Do("Template Unit", "Adds a unit to the selected template, or takes it away.",
                        i => CommitIfChanged(TacSimComponentStudioModel.ToggleCabTemplateUnit(ActiveDocument, SelectedEntryId, i.Text(0)), $"Changed the units of {SelectedEntryId}."), Hint("Unit", UnitIds)));
                    tools.Add(Ask("Repair Templates", "Mends units that two templates name.", i => view.TriggerRepairCabTemplates()));
                    tools.Add(Ask("Assign Uncovered Units", "Gives each ground unit without a template one.", i => view.TriggerAutoAssignUncoveredCabUnits()));
                    break;
                case ComponentDocShape.ToolDef:
                    tools.Add(Tell("Mining Shift", "What the tool brings in a shift.", i =>
                    {
                        view.SetMiningShiftParams(i.Int(0), i.Number(1), i.Text(2));
                        return view.TelemetryText;
                    }, Box("Hours", "8"), Box("Distance, km", "2"), Pick("Ground", "fair", "lean", "rich")));
                    tools.Add(Ask("Best Preset", "Gives the tool the preset that earns the most.", i => view.TriggerApplyOptimalMiningPreset()));
                    break;
                case ComponentDocShape.MindScript:
                    tools.Add(Ask("Repair Script", "Mends what the sandbox refuses in the script.", i => view.TriggerHealMindSuite()));
                    tools.Add(Ask("Prune Dead Functions", "Takes out each function that nothing calls.", i => view.TriggerPruneDeadMindFunctions()));
                    break;
                case ComponentDocShape.RaidersTable: AddRaiderTools(tools); break;
                case ComponentDocShape.ProvingScenarios: AddScenarioTools(tools); break;
                case ComponentDocShape.PicketCast:
                    tools.Add(Tell("Engagement", "When the pickets come into range of a target.", i =>
                    {
                        view.SetPicketSimTarget(i.Text(0));
                        return view.TelemetryText;
                    }, Pick("Target", "raider", "interdictor")));
                    break;
                case ComponentDocShape.RelayService:
                    tools.Add(Tell("Daily Load", "What a day of messages needs and earns.", i =>
                    {
                        view.SetRelaySimParams(i.Int(0), i.Int(1), i.Int(2));
                        return view.TelemetryText;
                    }, Box("Messages a day", "100"), Box("Bytes in each", "1024"), Box("Priority, percent", "25")));
                    tools.Add(Do("Add Government", "Adds a port's government and its institution.", i =>
                    {
                        if (WordsOf(ActiveDocument["billing"]["governments"], "port").Contains(i.Text(0))) ErrorMessage = $"{i.Text(0)} has a government already.";
                        else view.TriggerAddRelayGovernment(i.Text(0), i.Text(1), i.Text(2));
                    },
                        Hint("Port", PortIds), Box("Government"), Box("Institution")));
                    tools.Add(Do("Remove Government", "Takes a government away.", i => view.TriggerRemoveRelayGovernment(i.Index(0)), Hint("Number", () => PlacesOf(ActiveDocument["billing"]["governments"]))));
                    break;
            }
            for (int i = from; i < tools.Count; i++) tools[i].Says = () => view.DetailText;
        }

        private void AddRulesPackTools(List<StudioTool> tools)
        {
            var view = _componentStudioView;
            string kind = OpenKind();
            switch (kind)
            {
                case "weapon":
                    tools.Add(Do("Role Preset", "Gives the gun the figures of a role.", i => view.TriggerApplyWeaponPreset(i.Text(0)),
                        Pick("Role", Array.ConvertAll(TacSimWeaponCompareModel.RolePresets, p => p.Id))));
                    tools.Add(Do("Remove Range Band", "Takes a range band away.", i => view.TriggerRemoveWeaponBand(i.Index(0)), Hint("Band number", () => PlacesOf(OpenDef()["bands"]))));
                    tools.Add(Tell("Compare Gun", "Lays the gun beside a shipped one.", i =>
                    {
                        view.SetCompareWeaponTarget(i.Text(0), i.Number(1));
                        return view.TelemetryText;
                    }, Hint("With", () => new List<StudioWeaponBenchmark>(TacSimWeaponCompareModel.ShippedBenchmarks).ConvertAll(b => b.Id)), Box("Target width, m", "3.5")));
                    break;
                case "space_fit":
                    tools.Add(Do("Fit Preset", "Replaces the fit with that of a ship.", i => view.TriggerApplySpaceFitPreset(i.Text(0)), Pick("Fit", TacSimSpaceFitAuditModel.FitPresetIds)));
                    tools.Add(Do("Remove Mount", "Takes a mount away.", i => view.TriggerRemoveSpaceFitMount(i.Index(0)), Hint("Mount number", () => PlacesOf(OpenDef()["mounts"]))));
                    tools.Add(Tell("Salvo", "How many torpedoes the fit stops.", i =>
                    {
                        view.SetSalvoSimParams(i.Int(0), i.Yes(1));
                        return view.TelemetryText;
                    }, Box("Torpedoes", "2"), Pick("With a decoy", "no", "yes")));
                    tools.Add(Ask("Balance Turning", "Gives the thrusters as much to stop a turn as to start one.",
                        i => CommitIfChanged(TacSimSpaceFitAuditModel.BalanceRcsDamping(ActiveDocument, SelectedEntryId), $"Balanced the thrusters of {SelectedEntryId}.")));
                    tools.Add(Ask("Flip Laser", "Turns the first laser that can to attack or to defense.",
                        i => CommitIfChanged(TacSimSpaceFitAuditModel.FlipDualModeLaserPosture(ActiveDocument, SelectedEntryId, i.Text(0), GunsForViews()), $"Turned a laser of {SelectedEntryId} to {i.Text(0)}."), Pick("To", "defence", "offence")));
                    break;
                case "sensor":
                    tools.Add(Tell("Sensor Reach", "How far the sensor sees under jamming.", i =>
                    {
                        view.SetSensorEnvelopeParams(i.Int(0), i.Yes(1));
                        return view.TelemetryText;
                    }, Box("Jammers", "1"), Pick("With a filter", "no", "yes")));
                    tools.Add(Ask("Repair Sensor", "Mends the bounds of the selected sensor.", i => view.TriggerNormalizeSensorBounds()));
                    tools.Add(Ask("Repair Sensors", "Mends the bounds of every sensor in the pack.", i => view.TriggerHealSensorEwPack()));
                    break;
                case "recipe":
                    tools.Add(Do("Remove Line", "Takes a line of the recipe away.", i => view.TriggerRemoveRecipeLine(i.Text(0), i.Index(1)), Pick("Side", "inputs", "outputs"), Box("Line number", "1")));
                    tools.Add(Do("Stamp Recipe", "Adds a stock recipe to the pack.", i => view.TriggerStampIndustryRecipePreset(i.Text(0)),
                        Pick("Recipe", "ore_milling", "alloy_smelting", "munitions_run", "cannon_assembly")));
                    tools.Add(Do("Stamp Hull", "Adds a stock hull recipe to the pack.", i => view.TriggerStampHullLayupPreset(i.Text(0)),
                        Pick("Hull", "dray_hauler", "prospector_rig", "line_tank", "biped_walker")));
                    tools.Add(Tell("Shipyard Queue", "How long a yard takes for the pack's hulls.", i =>
                    {
                        view.SetShipyardSlipways(i.Int(0), i.Int(1));
                        return view.TelemetryText + "\n" + view.DetailText;
                    }, Box("Slipways", "2"), Box("Heavy slipways", "1")));
                    tools.Add(Ask("Repair Hull Recipes", "Mends what the server refuses in the pack's hull recipes.", i => view.TriggerHealHullLayupFleetPack()));
                    break;
                case "hardware_catalogue":
                    tools.Add(Tell("Chip Works", "What the works make in a month.", i =>
                    {
                        view.SetHardwareFabUtilization(i.Int(0));
                        return view.TelemetryText;
                    }, Box("Use, percent", "100")));
                    AddHardwareTupleTool(tools, "core_minor", "monthly_dies");
                    tools.Add(Do("Add Chip Input", "Adds a good to what a class of chips is made of.",
                        i => CommitIfChanged(TacSimHardwareRelayModel.MutateDieChainLine(ActiveDocument, SelectedEntryId, i.Index(0), "add", -1, i.Text(1), i.Int(2)), $"Added {i.Text(1)} to the chips of {SelectedEntryId}."),
                        Pick("Class", "1", "2", "3"), Hint("Good", GoodIds), Box("Units", "1")));
                    tools.Add(Do("Change Chip Input", "Changes a line of what a class of chips is made of.",
                        i => CommitIfChanged(TacSimHardwareRelayModel.MutateDieChainLine(ActiveDocument, SelectedEntryId, i.Index(0), "update", i.Index(1), i.TextOrNull(2), i.IntOrNull(3)), $"Changed line {i.Text(1)} of the chips of {SelectedEntryId}."),
                        Pick("Class", "1", "2", "3"), Box("Line number", "1"), MayHint("Good", GoodIds), MayBox("Units")));
                    tools.Add(Do("Remove Chip Input", "Takes a line away from what a class of chips is made of.",
                        i => CommitIfChanged(TacSimHardwareRelayModel.MutateDieChainLine(ActiveDocument, SelectedEntryId, i.Index(0), "remove", i.Index(1)), $"Removed line {i.Text(1)} of the chips of {SelectedEntryId}."),
                        Pick("Class", "1", "2", "3"), Box("Line number", "1")));
                    break;
                case "hardware_recipe": AddHardwareTupleTool(tools, "work_units"); break;
                case "resolution":
                case "ammunition":
                case "core":
                case "plant":
                    tools.Add(Ask("Repair Pack", "Mends what the server refuses in the pack's hit curves, rounds, cores and plants.", i => view.TriggerHealBallisticsPowerPack()));
                    break;
                case "arena": AddArenaTools(tools); break;
            }
        }

        private void AddHardwareTupleTool(List<StudioTool> tools, params string[] fields)
        {
            tools.Add(Do("Class Figure", "Sets a figure of one class of chips.",
                i => CommitIfChanged(TacSimHardwareRelayModel.UpdateHardwareClassTuple(ActiveDocument, SelectedEntryId, i.Text(0), i.Index(1), i.Int(2)), $"Set {i.Text(0)} of class {i.Text(1)} in {SelectedEntryId}."),
                Pick("Figure", fields), Pick("Class", "1", "2", "3"), Box("Value", "1")));
        }

        private void AddArenaTools(List<StudioTool> tools)
        {
            var view = _componentStudioView;
            List<string> spots() => WordsOf(OpenDef()["key_spots"], "name");
            List<string> nodes() => WordsOf(OpenDef()["waypoints"]["nodes"], "id");
            List<string> spawns() => WordsOf(OpenDef()["tanks"], "id");
            List<string> modes() => PlacesOf(OpenDef()["modes"]);
            tools.Add(Do("Arena Preset", "Gives the arena the spots, roads and holds of a preset.", i => view.TriggerApplyArenaScenarioPreset(i.Text(0)),
                Pick("Preset", new List<(string Id, string Label)>(TacSimArenaStudioModel.ArenaScenarioPresets).ConvertAll(p => p.Id).ToArray())));
            var addSpot = Do("Add Spot", "Names a place of the ground.", i =>
            {
                string problem = TacSimArenaStudioModel.NewSpotProblem(ActiveDocument, i.Text(0));
                if (problem != null) ErrorMessage = $"Spot not added: {problem}.";
                else view.TriggerAddArenaKeySpot(i.Text(0), i.Int(1), i.Int(2));
            }, Box("Name"), Box("Column", "128"), Box("Row", "128"));
            tools.Add(addSpot);
            tools.Add(Do("Move Spot", "Moves a named place.", i => view.TriggerMoveArenaKeySpot(i.Text(0), i.Int(1), i.Int(2)), Hint("Spot", spots), Box("Column", "128"), Box("Row", "128")));
            tools.Add(Do("Remove Spot", "Takes a named place away. One that is to be held stays.", i => view.TriggerRemoveArenaKeySpot(i.Text(0)), Hint("Spot", spots)));
            tools.Add(Do("Add Road Point", "Adds a point of the roads.", i => view.TriggerAddArenaWaypoint(i.Text(0), i.Int(1), i.Int(2), i.TextOrNull(3)),
                Box("Name"), Box("Column", "128"), Box("Row", "128"), MayHint("Joined to", nodes)));
            tools.Add(Do("Remove Road Point", "Takes a point of the roads away, with its roads.", i => view.TriggerRemoveArenaWaypoint(i.Text(0)), Hint("Point", nodes)));
            tools.Add(Do("Road between Points", "Joins two points, or parts them.", i => view.TriggerToggleArenaWaypointEdge(i.Text(0), i.Text(1)), Hint("From", nodes), Hint("To", nodes)));
            tools.Add(Do("Add Hold", "Adds a spot that a side must hold.", i => view.TriggerAddArenaHoldMode(i.TextOrNull(0), i.Int(1), i.Int(2)), MayHint("Spot", spots), Box("Radius, cells", "6"), Box("Time, ms", "120000")));
            tools.Add(Do("Change Hold", "An empty box leaves that part as it is.", i => view.TriggerUpdateArenaHoldMode(i.Index(0), i.TextOrNull(1), i.IntOrNull(2), i.IntOrNull(3)),
                Hint("Mode number", modes), MayHint("Spot", spots), MayBox("Radius, cells"), MayBox("Time, ms")));
            tools.Add(Do("Remove Hold", "Takes a hold away. Without one the ground is fought to elimination.", i => view.TriggerRemoveArenaHoldMode(i.Index(0)), Hint("Mode number", modes)));
            tools.Add(Do("Add Spawn", "Adds a unit to a team.", i => view.TriggerAddArenaTankSpawn(i.Text(0), i.Text(1)), Pick("Team", "red", "blue"), Hint("Unit", UnitIds)));
            tools.Add(Do("Change Spawn", "An empty box leaves that part as it is.",
                i => CommitIfChanged(TacSimArenaStudioModel.UpdateTankSpawn(ActiveDocument, i.Text(0), i.IntOrNull(1), i.IntOrNull(2), i.IntOrNull(3), i.TextOrNull(4)), $"Changed the spawn {i.Text(0)}."),
                Hint("Spawn", spawns), MayBox("Column"), MayBox("Row"), MayBox("Heading, mdeg"), MayHint("Unit", UnitIds)));
            tools.Add(Do("Remove Spawn", "Takes a unit out of the arena.", i => view.TriggerRemoveArenaTankSpawn(i.Text(0)), Hint("Spawn", spawns)));
            tools.Add(Ask("Balance Fairness", "Moves spots and spawns so that both teams have the same way.", i => view.TriggerAutoBalanceArenaFairness()));
        }

        private void AddRaiderTools(List<StudioTool> tools)
        {
            var view = _componentStudioView;
            List<string> parties() => PlacesOf(ActiveDocument["raiders"]);
            tools.Add(Do("Duplicate Party", "Copies a party.", i => view.TriggerDuplicateRaiderParty(i.Index(0)), Hint("Party number", parties)));
            tools.Add(Do("Remove Party", "Takes a party out of the table.", i => view.TriggerRemoveRaiderParty(i.Index(0)), Hint("Party number", parties)));
            tools.Add(Do("Add Raider", "Adds a unit to a party.", i => view.TriggerMutateRaiderUnits(i.Index(0), true, i.Text(1), i.Text(2)), Hint("Party number", parties), Hint("Unit", UnitIds), Box("Name", "Raider")));
            tools.Add(Do("Remove Raider", "Takes a unit out of a party.", i => view.TriggerMutateRaiderUnits(i.Index(0), false, removeIndex: i.Index(1)), Hint("Party number", parties), Box("Unit number", "1")));
            tools.Add(Do("Party Cells", "Where a party's carrier stands and lets its units out. An empty box leaves that part as it is.",
                i => CommitIfChanged(TacSimEncounterStudioModel.UpdateRaiderPartyCells(ActiveDocument, i.Index(0), i.IntOrNull(1), i.IntOrNull(2), i.IntOrNull(3), i.IntOrNull(4), i.TextOrNull(5)), $"Moved raider party {i.Text(0)}."),
                Hint("Party number", parties), MayBox("Carrier column"), MayBox("Carrier row"), MayBox("Ramp column"), MayBox("Ramp row"), MayBox("Site")));
        }

        private void AddScenarioTools(List<StudioTool> tools)
        {
            var view = _componentStudioView;
            List<string> scenarios() => PlacesOf(ActiveDocument["scenarios"]);
            tools.Add(Do("Scenario Mode", "What the scenario is about.",
                i => CommitIfChanged(TacSimEncounterStudioModel.UpdateProvingScenarioMode(ActiveDocument, i.Index(0), i.Text(1)), $"Set the mode of scenario {i.Text(0)}."),
                Hint("Scenario number", scenarios), Pick("Mode", "skirmish", "hold")));
            tools.Add(Do("Add Start Cell", "Adds a place where a unit starts.", i => view.TriggerMutateScenarioSpawn(i.Index(0), i.Text(1), true, i.Int(2), i.Int(3)),
                Hint("Scenario number", scenarios), Pick("Side", "red", "blue"), Box("Column", "104"), Box("Row", "97")));
            tools.Add(Do("Move Start Cell", "Moves a place where a unit starts.",
                i => CommitIfChanged(TacSimEncounterStudioModel.UpdateScenarioSpawnCell(ActiveDocument, i.Index(0), i.Text(1), i.Index(2), i.Int(3), i.Int(4)), $"Moved a start cell of scenario {i.Text(0)}."),
                Hint("Scenario number", scenarios), Pick("Side", "red", "blue"), Box("Cell number", "1"), Box("Column", "104"), Box("Row", "97")));
            tools.Add(Do("Remove Start Cell", "Takes a place away. The last one of a side stays.", i => view.TriggerMutateScenarioSpawn(i.Index(0), i.Text(1), false, removeIndex: i.Index(2)),
                Hint("Scenario number", scenarios), Pick("Side", "red", "blue"), Box("Cell number", "1")));
        }

        // ---- The corridor ----

        private void AddCorridorTools(List<StudioTool> tools)
        {
            var view = _corridorView;
            int from = tools.Count;
            string kind = OpenKind();
            List<string> ports() => WordsUnder(ActiveDocument, "port");
            if (ports().Count > 0)
            {
                tools.Add(Do("Trade Leg", "Lets one port sell a good and another buy it. Shops that already trade it get the new price.",
                    i => view.TriggerUpsertTradeLeg(i.Text(0), i.Text(1), i.Text(2), i.Number(3), i.Number(4), i.Int(5), i.Int(6), i.TextOrNull(7), i.TextOrNull(8)),
                    Hint("Sold at", ports), Hint("Bought at", ports), Hint("Good", GoodIds), Box("Asks", "100"), Box("Bids", "120"), Box("Stock", "100"), Box("Takes at most", "80"), MayBox("Seller"), MayBox("Buyer")));
                tools.Add(Tell("Shops under Stress", "How long each shop of the selected port lasts.", i =>
                {
                    view.SetMode(CorridorVisualMode.Map);
                    view.SetSolvencyStressParams(i.Int(0), i.Int(1));
                    return view.TelemetryText;
                }, Box("Days", "30"), Box("Demand, percent", "100")));
                tools.Add(Tell("Arbitrage Audit", "Trades that make money without a voyage, and spreads that are too wide.", i =>
                {
                    var audit = view.RunArbitrageStabilityAudit();
                    return Lines($"Advice score {audit.Score}%", audit.Findings.ConvertAll(f => $"[{f.Code}] {f.Message}"));
                }));
            }
            if (kind == "port") AddPortTools(tools);
            if (kind == "room")
                tools.Add(Do("Remove Detail", "Takes a detail of the selected room away.",
                    i => CommitIfChanged(TacSimContentStudioModel.UpdateRulesPackEntryDef(ActiveDocument, SelectedEntryId, TacSimContentStudioModel.RemoveRoomDetail(OpenDef(), i.Text(0))), $"Removed the detail {i.Text(0)} of {SelectedEntryId}."),
                    Hint("Detail", () => KeysOf(OpenDef()["details"]))));
            if (TacSimRelayCoverageAuditModel.ExtractNetworkDef(ActiveDocument, out _) != null)
            {
                tools.Add(Tell("Relay Failure", "What is lost when a relay fails. Without a relay it takes the worst.", i =>
                {
                    view.SetFailoverNode(i.Text(0));
                    return view.TelemetryText;
                }, MayHint("Relay", () => WordsOf(TacSimRelayCoverageAuditModel.ExtractNetworkDef(ActiveDocument, out _)["nodes"], "id"))));
                tools.Add(Ask("Sync Relay Coverage", "Mends the rooms that a relay names.", i => view.TriggerSyncRelayCoverage()));
                tools.Add(Ask("Harden Relay Ring", "Adds pairs so that no single relay cuts another off.", i => view.TriggerHardenRelayRedundancy(i.Int(0)), Box("Capacity of a pair", "8")));
            }
            if (view.ShowsOuterBodies) AddOuterBodyTools(tools);
            for (int i = from; i < tools.Count; i++) tools[i].Says = () => view.DetailText;
        }

        private void AddPortTools(List<StudioTool> tools)
        {
            var view = _corridorView;
            List<string> orgs() => PlacesOf(OpenDef()["orgs"]);
            List<string> shops() => PlacesOf(OpenDef()["vendors"]);
            StudioToolField shop() => Hint("Shop number", shops);
            tools.Add(Do("Stamp Shop", "Adds a shop with its goods and its organization to the selected port.", i =>
            {
                string blocked = TacSimStorefrontEconomicsModel.StorefrontPresetBlocker(OpenDef(), i.Text(0));
                if (!string.IsNullOrEmpty(blocked)) ErrorMessage = blocked;
                else view.TriggerStampStorefrontPreset(i.Text(0), i.Text(1), i.Text(2));
            }, Pick("Shop", Array.ConvertAll(TacSimStorefrontEconomicsModel.StorefrontVendorPresets, p => p.Id)), MayBox("Storefront"), MayBox("Signs for it")));
            tools.Add(Do("Add Organization", "Adds an organization to the selected port. An empty id makes a new one.",
                i => view.TriggerAddPortOrg(new PortOrgDraft { Id = i.Text(0), Name = i.Text(1), CapitalMajor = i.NumberOrNull(2) ?? 50000.0, Faction = i.Text(3) }),
                MayBox("Id"), MayBox("Name"), MayBox("Capital", "50000"), MayBox("Faction", "freeport")));
            tools.Add(Do("Duplicate Organization", "Copies an organization of the port.", i => view.TriggerDuplicatePortOrg(i.Index(0)), Hint("Number", orgs)));
            tools.Add(Do("Remove Organization", "Takes an organization away.", i => view.TriggerRemovePortOrg(i.Index(0)), Hint("Number", orgs)));
            tools.Add(Do("Add Shop", "Adds an empty shop to the port.", i => view.TriggerAddPortVendor()));
            tools.Add(Do("Duplicate Shop", "Copies a shop of the port.", i => view.TriggerDuplicatePortVendor(i.Index(0)), shop()));
            tools.Add(Do("Remove Shop", "Takes a shop away.", i => view.TriggerRemovePortVendor(i.Index(0)), shop()));
            tools.Add(Do("Add Ask", "Lets a shop sell a good.", i => view.TriggerAddVendorAsk(i.Index(0), i.Text(1), i.Number(2)), shop(), Hint("Good", GoodIds), Box("Price", "100")));
            tools.Add(Do("Remove Ask", "A shop no longer sells a good.", i => view.TriggerRemoveVendorAsk(i.Index(0), i.Index(1)), shop(), Box("Line number", "1")));
            tools.Add(Do("Add Bid", "Lets a shop buy a good.", i => view.TriggerAddVendorBid(i.Index(0), i.Text(1), i.Number(2), i.Int(3)), shop(), Hint("Good", GoodIds), Box("Price", "50"), Box("Takes at most", "100")));
            tools.Add(Do("Remove Bid", "A shop no longer buys a good.", i => view.TriggerRemoveVendorBid(i.Index(0), i.Index(1)), shop(), Box("Line number", "1")));
            tools.Add(Do("Add Mill", "Lets a shop turn an ore into a good.", i => view.TriggerAddVendorMill(i.Index(0), i.Text(1), i.Text(2), i.Int(3), i.Int(4), i.Int(5), i.Int(6)),
                shop(), Hint("Ore", GoodIds), Hint("Into", GoodIds), Box("Parts of ore", "5"), Box("Parts of the good", "2"), Box("Batch, t", "20"), Box("A day, t", "40")));
            tools.Add(Do("Remove Mill", "Takes a mill away.", i => view.TriggerRemoveVendorMill(i.Index(0), i.Index(1)), shop(), Box("Line number", "1")));
        }

        private void AddOuterBodyTools(List<StudioTool> tools)
        {
            var view = _corridorView;
            List<string> bodies() => KeysOf(ActiveDocument["entries"]);
            tools.Add(Do("Add Body", "Adds a body of the outer system.", i => view.TriggerAddOuterBody(i.Text(0), i.Text(1), i.TextOrNull(2), i.NumberOrNull(3) ?? 0.0),
                MayBox("Id"), Pick("Kind", "asteroid_cluster", "moon", "planet"), MayHint("Goes around", bodies), MayBox("Orbit, AU")));
            tools.Add(Do("Stamp Body", "Adds a stock body.", i => view.TriggerStampOuterBodyPreset(i.Text(0)), Pick("Body", "main_belt_metallic", "trojan_ice_cluster", "jovian_ice_moon", "kuiper_dwarf_world")));
            tools.Add(Do("Duplicate Body", "Copies the selected body.", i => view.TriggerDuplicateOuterBody()));
            tools.Add(Do("Remove Body", "Takes the selected body away. One that others go around stays.", i =>
            {
                if (!view.TriggerRemoveOuterBody(string.Empty, out string error)) ErrorMessage = error;
            }));
            tools.Add(Do("Change Body", "Changes the selected body. An empty box leaves that part as it is.",
                i => view.TriggerUpdateOuterBody(string.Empty, i.TextOrNull(0), i.TextOrNull(1), i.NumberOrNull(2), i.NumberOrNull(3), i.NumberOrNull(4), i.NumberOrNull(5), i.NumberOrNull(6), i.Yes(7), i.TextOrNull(8)),
                MayBox("Kind"), MayHint("Goes around", bodies), MayBox("Orbit, AU"), MayBox("Period, days"), MayBox("Phase at the start, degrees"), MayBox("Radius, km"), MayBox("Gravity, mg"), Pick("Period from the orbit", "no", "yes"), MayBox("Zone")));
            tools.Add(Ask("Repair Bodies", "Mends what the server refuses in the bodies.", i => view.TriggerHealOuterBodiesPack()));
            tools.Add(Tell("Plan Expedition", "The legs of a voyage past the bodies that you name.", i =>
            {
                var plan = view.PlanCustomOuterExpedition(i.Text(0).Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries), i.Number(1), i.Number(2));
                return Lines($"{plan.TotalMissionDays:0.#} days, {plan.TotalPropellantT:0.#} t of propellant, {plan.RefuelStopCount} stop(s) for more", plan.Legs.ConvertAll(l => $"{l.FromId} -> {l.ToId}: {l.DurationDays:0.#} days, {l.PropellantNeedT:0.#} t"));
            }, Box("Bodies, in order", string.Join(", ", bodies())), Box("Starts on day", "0"), Box("Speeds up, mg", "500")));
        }
    }
}
