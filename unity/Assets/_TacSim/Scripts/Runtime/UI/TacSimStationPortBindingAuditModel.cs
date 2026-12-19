// Cross-Pack Station Port-Role & Berth Gallery Binding Auditor + 1-Click Scaffolder.
// Unity parity with web/src/lib/content/station-port-binding-audit.ts (PR 57).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioPortBindingFinding
    {
        public string Severity = "error";
        public string Code = string.Empty;
        public string Role = string.Empty;
        public string RoomId = string.Empty;
        public int DeckIndex = 1;
        public string Message = string.Empty;
    }

    public sealed class StudioPortRoleStatusRow
    {
        public string Role = string.Empty;
        public string RawRef = string.Empty;
        public string RoomId = string.Empty;
        public bool Exists;
        public bool Reachable;
        public bool HasDockMarker;
        public bool IsStaffOnly;
        public int DeckIndex = 1;
    }

    public sealed class StudioStationPortBindingReport
    {
        public string MatchedPortId = string.Empty;
        public string MatchedPortVenue = string.Empty;
        public string GalleryRoomId = string.Empty;
        public bool GalleryExists;
        public bool GalleryHasDockMarker;
        public int VendorCount;
        public int TotalRoles;
        public int BoundRoles;
        public int MissingRoles;
        public int UnreachableRoles;
        public int ErrorCount;
        public int WarningCount;
        public int BindingScore = 100;
        public readonly List<StudioPortRoleStatusRow> Roles = new List<StudioPortRoleStatusRow>();
        public readonly List<StudioPortBindingFinding> Findings = new List<StudioPortBindingFinding>();
    }

    public static class TacSimStationPortBindingAuditModel
    {
        public static string StripPackPrefix(string rawRef, string packId)
        {
            string trimmed = (rawRef ?? string.Empty).Trim();
            string prefix = (packId ?? string.Empty) + ".";
            if (!string.IsNullOrEmpty(packId) && trimmed.StartsWith(prefix, StringComparison.Ordinal))
                return trimmed.Substring(prefix.Length);
            return trimmed;
        }

        public static StudioPortEntry FindPortForStation(StationBlueprint blueprint, ContentStudioCatalog catalog)
        {
            if (blueprint == null || catalog == null || catalog.Ports.Count == 0) return null;
            string packId = blueprint.PackId ?? string.Empty;
            string slug = packId.StartsWith("neighborhood.", StringComparison.Ordinal)
                ? packId.Substring("neighborhood.".Length)
                : packId;
            string prefix = packId + ".";

            for (int i = 0; i < catalog.Ports.Count; i++)
            {
                var p = catalog.Ports[i];
                if (p.Area == packId) return p;
                if (!string.IsNullOrEmpty(p.Gallery) && p.Gallery.StartsWith(prefix, StringComparison.Ordinal)) return p;
                foreach (var kv in p.Rooms)
                {
                    if (!string.IsNullOrEmpty(kv.Value) && kv.Value.StartsWith(prefix, StringComparison.Ordinal))
                        return p;
                }
            }
            for (int i = 0; i < catalog.Ports.Count; i++)
            {
                var p = catalog.Ports[i];
                if (p.Location == slug || p.Id == slug) return p;
            }
            return null;
        }

        private static HashSet<string> ComputeReachable(StationBlueprint blueprint, string startRoomId)
        {
            var adj = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Rooms.Count; i++)
                adj[blueprint.Rooms[i].Id] = new List<string>();
            for (int i = 0; i < blueprint.Exits.Count; i++)
            {
                var ex = blueprint.Exits[i];
                string from = StripPackPrefix(ex.From, blueprint.PackId);
                string to = StripPackPrefix(ex.To, blueprint.PackId);
                if (adj.TryGetValue(from, out var fromList)) fromList.Add(to);
                if (ex.Names.Count >= 2 && adj.TryGetValue(to, out var toList)) toList.Add(from);
            }
            var visited = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(startRoomId) || !adj.ContainsKey(startRoomId)) return visited;
            var queue = new Queue<string>();
            visited.Add(startRoomId);
            queue.Enqueue(startRoomId);
            while (queue.Count > 0)
            {
                string cur = queue.Dequeue();
                if (!adj.TryGetValue(cur, out var nexts)) continue;
                for (int i = 0; i < nexts.Count; i++)
                {
                    if (visited.Add(nexts[i])) queue.Enqueue(nexts[i]);
                }
            }
            return visited;
        }

        public static StudioStationPortBindingReport Audit(StationBlueprint blueprint, ContentStudioCatalog catalog)
        {
            var rep = new StudioStationPortBindingReport();
            if (blueprint == null) return rep;
            var port = FindPortForStation(blueprint, catalog);
            if (port == null) return rep;

            rep.MatchedPortId = port.Id;
            rep.MatchedPortVenue = string.IsNullOrEmpty(port.Venue) ? port.Id : port.Venue;
            rep.VendorCount = port.Vendors.Count;

            var roomById = new Dictionary<string, StationRoomInfo>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Rooms.Count; i++)
                roomById[blueprint.Rooms[i].Id] = blueprint.Rooms[i];

            string rawGallery = (port.Gallery ?? string.Empty).Trim();
            string galleryRoomId = !string.IsNullOrEmpty(rawGallery) ? StripPackPrefix(rawGallery, blueprint.PackId) : string.Empty;
            roomById.TryGetValue(galleryRoomId, out var galleryRoom);
            rep.GalleryRoomId = galleryRoomId;
            rep.GalleryExists = galleryRoom != null;
            rep.GalleryHasDockMarker = galleryRoom != null && galleryRoom.Markers.Contains("port.dock");

            string arrivalsRoomId = port.Rooms.TryGetValue("arrivals", out string arrRef)
                ? StripPackPrefix(arrRef, blueprint.PackId)
                : string.Empty;
            string anchorStart = (!string.IsNullOrEmpty(arrivalsRoomId) && roomById.ContainsKey(arrivalsRoomId))
                ? arrivalsRoomId
                : (galleryRoom != null ? galleryRoom.Id : (blueprint.Rooms.Count > 0 ? blueprint.Rooms[0].Id : string.Empty));
            var reachable = ComputeReachable(blueprint, anchorStart);
            int defaultDeck = blueprint.Decks.Count > 1 ? blueprint.Decks[1].Index : (blueprint.Decks.Count > 0 ? blueprint.Decks[0].Index : 1);

            if (!string.IsNullOrEmpty(galleryRoomId))
            {
                if (galleryRoom == null)
                {
                    AddFinding(rep, "error", "MISSING_BERTH_GALLERY_ROOM", "gallery", galleryRoomId, defaultDeck,
                        $"Port \"{port.Id}\" berth gallery \"{galleryRoomId}\" is missing from {blueprint.PackId}.");
                }
                else if (!rep.GalleryHasDockMarker)
                {
                    AddFinding(rep, "error", "GALLERY_MISSING_DOCK_MARKER", "gallery", galleryRoom.Id, galleryRoom.FloorIndex,
                        $"Berth gallery \"{galleryRoom.Name}\" ({galleryRoom.Id}) lacks required \"port.dock\" marker.");
                }
            }
            else
            {
                bool anyDock = false;
                for (int i = 0; i < blueprint.Rooms.Count; i++)
                {
                    if (blueprint.Rooms[i].Markers.Contains("port.dock")) { anyDock = true; break; }
                }
                if (!anyDock)
                {
                    AddFinding(rep, "warning", "NO_DOCK_MARKER_IN_PORT", "gallery",
                        blueprint.Rooms.Count > 0 ? blueprint.Rooms[0].Id : string.Empty, defaultDeck,
                        $"Port \"{port.Id}\" has no room tagged with \"port.dock\".");
                }
            }

            foreach (var kv in port.Rooms)
            {
                if (string.IsNullOrEmpty(kv.Value)) continue;
                string roomId = StripPackPrefix(kv.Value, blueprint.PackId);
                roomById.TryGetValue(roomId, out var rm);
                bool isStaff = rm != null ? (rm.Access == "staff" || rm.Access == "restricted") : (kv.Key == "spine");
                bool isReach = rm != null && reachable.Contains(rm.Id);
                bool hasDock = rm != null && rm.Markers.Contains("port.dock");
                int deckIdx = rm != null ? rm.FloorIndex : defaultDeck;

                rep.Roles.Add(new StudioPortRoleStatusRow
                {
                    Role = kv.Key,
                    RawRef = kv.Value,
                    RoomId = roomId,
                    Exists = rm != null,
                    Reachable = isReach,
                    HasDockMarker = hasDock,
                    IsStaffOnly = isStaff,
                    DeckIndex = deckIdx,
                });

                if (rm == null)
                {
                    rep.MissingRoles++;
                    AddFinding(rep, "error", "MISSING_PORT_ROLE_ROOM", kv.Key, roomId, deckIdx,
                        $"Port role \"{kv.Key}\" points to missing room \"{roomId}\".");
                }
                else
                {
                    rep.BoundRoles++;
                    if (!isReach && !isStaff && !string.IsNullOrEmpty(anchorStart))
                    {
                        rep.UnreachableRoles++;
                        AddFinding(rep, "warning", "UNREACHABLE_PORT_ROLE_ROOM", kv.Key, rm.Id, rm.FloorIndex,
                            $"Public port role \"{kv.Key}\" ({rm.Name}) is unreachable from \"{anchorStart}\".");
                    }
                }
            }

            rep.TotalRoles = rep.Roles.Count;
            rep.BindingScore = Math.Max(0, 100 - rep.ErrorCount * 18 - rep.WarningCount * 8);
            return rep;
        }

        public static JsonNode Repair(
            JsonNode doc,
            StationBlueprint blueprint,
            ContentStudioCatalog catalog,
            out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || blueprint == null || !doc["entries"].IsObject) return doc;
            var rep = Audit(blueprint, catalog);
            if (string.IsNullOrEmpty(rep.MatchedPortId) || rep.Findings.Count == 0) return doc;

            var cloned = doc.Clone();
            var entriesObj = cloned["entries"].AsObject();
            if (entriesObj == null) return doc;

            int count = 0;
            int defaultDeck = blueprint.Decks.Count > 1 ? blueprint.Decks[1].Index : (blueprint.Decks.Count > 0 ? blueprint.Decks[0].Index : 1);
            int freightDeck = defaultDeck;
            for (int i = 0; i < blueprint.Decks.Count; i++)
            {
                if (blueprint.Decks[i].Index == 0) { freightDeck = 0; break; }
            }
            int nextX = Math.Max(200, (int)Math.Round(blueprint.MaxX) + 15);
            int baseY = (int)Math.Round(blueprint.MinY);

            string anchorRoomId = string.Empty;
            for (int i = 0; i < rep.Roles.Count; i++)
            {
                if (rep.Roles[i].Role == "arrivals" && rep.Roles[i].Exists)
                {
                    anchorRoomId = rep.Roles[i].RoomId;
                    break;
                }
            }
            if (string.IsNullOrEmpty(anchorRoomId) && blueprint.Rooms.Count > 0)
                anchorRoomId = blueprint.Rooms[0].Id;

            void ScaffoldRoom(string roomId, string role, bool isGallery)
            {
                if (entriesObj.ContainsKey(roomId)) return;
                bool isStaff = role == "spine";
                int deck = (role == "dockmaster" || role == "spine") ? freightDeck : defaultDeck;
                string label = isGallery ? "Visiting Berth Gallery" : (TitleCase(role) + " Hall");

                var def = JsonNode.NewObject();
                var defObj = def.AsObject();
                defObj["name"] = JsonNode.FromString(label);
                defObj["short_desc"] = JsonNode.FromString($"Station {label.ToLowerInvariant()} serving {rep.MatchedPortVenue}.");
                defObj["desc"] = JsonNode.FromString($"The {label.ToLowerInvariant()} for {rep.MatchedPortVenue}, fitted with station signage, utility bulkheads, and portside access controls.");
                defObj["kind"] = JsonNode.FromString("indoor");
                defObj["site"] = JsonNode.FromString(string.IsNullOrEmpty(blueprint.PrimarySiteId) ? "site.hub" : blueprint.PrimarySiteId);

                var floorArr = JsonNode.NewArray();
                floorArr.AsArray().Add(JsonNode.FromString(string.IsNullOrEmpty(blueprint.PrimaryStructureId) ? "structure.hub" : blueprint.PrimaryStructureId));
                floorArr.AsArray().Add(JsonNode.FromLong(deck));
                var surface = JsonNode.NewObject();
                surface.AsObject()["floor"] = floorArr;
                defObj["surface"] = surface;

                var p0 = JsonNode.NewArray();
                p0.AsArray().Add(JsonNode.FromLong(nextX));
                p0.AsArray().Add(JsonNode.FromLong(baseY));
                var p1 = JsonNode.NewArray();
                p1.AsArray().Add(JsonNode.FromLong(nextX + 25));
                p1.AsArray().Add(JsonNode.FromLong(baseY + 20));
                var rectArr = JsonNode.NewArray();
                rectArr.AsArray().Add(p0);
                rectArr.AsArray().Add(p1);
                var fp = JsonNode.NewObject();
                fp.AsObject()["rect"] = rectArr;
                defObj["footprint"] = fp;

                var details = JsonNode.NewObject();
                details.AsObject()["signage"] = JsonNode.FromString($"Posted port directory plaque for the {label.ToLowerInvariant()}.");
                defObj["details"] = details;

                if (isGallery)
                {
                    var markers = JsonNode.NewArray();
                    markers.AsArray().Add(JsonNode.FromString("port.dock"));
                    defObj["markers"] = markers;
                }
                if (isStaff) defObj["access"] = JsonNode.FromString("staff");

                var roomEntry = JsonNode.NewObject();
                roomEntry.AsObject()["kind"] = JsonNode.FromString("room");
                roomEntry.AsObject()["def"] = def;
                entriesObj[roomId] = roomEntry;
                nextX += 30;
                count++;

                if (string.IsNullOrEmpty(anchorRoomId))
                {
                    anchorRoomId = roomId;
                }
                else if (anchorRoomId != roomId)
                {
                    string slug = roomId.StartsWith("room.", StringComparison.Ordinal) ? roomId.Substring(5) : roomId;
                    string exitId = "exit.auto_" + slug;
                    if (!entriesObj.ContainsKey(exitId))
                    {
                        var exDef = JsonNode.NewObject();
                        var exObj = exDef.AsObject();
                        exObj["from"] = JsonNode.FromString(anchorRoomId);
                        exObj["to"] = JsonNode.FromString(roomId);
                        var names = JsonNode.NewArray();
                        names.AsArray().Add(JsonNode.FromString($"{label};{slug}"));
                        names.AsArray().Add(JsonNode.FromString("Back;out"));
                        exObj["names"] = names;
                        var portal = JsonNode.NewObject();
                        portal.AsObject()["mode"] = JsonNode.FromString("door");
                        exObj["portal"] = portal;
                        if (isStaff) exObj["lock"] = JsonNode.FromString("staff");

                        var exEntry = JsonNode.NewObject();
                        exEntry.AsObject()["kind"] = JsonNode.FromString("exit");
                        exEntry.AsObject()["def"] = exDef;
                        entriesObj[exitId] = exEntry;
                    }
                }
            }

            if (!string.IsNullOrEmpty(rep.GalleryRoomId))
            {
                if (!entriesObj.ContainsKey(rep.GalleryRoomId))
                {
                    ScaffoldRoom(rep.GalleryRoomId, "gallery", true);
                }
                else if (!rep.GalleryHasDockMarker)
                {
                    var gDef = entriesObj[rep.GalleryRoomId]["def"].AsObject();
                    if (gDef != null)
                    {
                        var cur = entriesObj[rep.GalleryRoomId]["def"]["markers"].AsArray();
                        if (cur == null)
                        {
                            var arr = JsonNode.NewArray();
                            arr.AsArray().Add(JsonNode.FromString("port.dock"));
                            gDef["markers"] = arr;
                            count++;
                        }
                        else
                        {
                            bool has = false;
                            for (int i = 0; i < cur.Count; i++)
                                if (cur[i].AsString(string.Empty) == "port.dock") { has = true; break; }
                            if (!has) { cur.Add(JsonNode.FromString("port.dock")); count++; }
                        }
                    }
                }
            }
            else if (rep.Findings.Exists(f => f.Code == "NO_DOCK_MARKER_IN_PORT") && blueprint.Rooms.Count > 0)
            {
                string firstRoomId = blueprint.Rooms[0].Id;
                if (entriesObj.TryGetValue(firstRoomId, out var rEntry) && rEntry["def"].IsObject)
                {
                    var rDef = rEntry["def"].AsObject();
                    var cur = rEntry["def"]["markers"].AsArray();
                    if (cur == null)
                    {
                        var arr = JsonNode.NewArray();
                        arr.AsArray().Add(JsonNode.FromString("port.dock"));
                        rDef["markers"] = arr;
                        count++;
                    }
                    else
                    {
                        bool has = false;
                        for (int i = 0; i < cur.Count; i++)
                            if (cur[i].AsString(string.Empty) == "port.dock") { has = true; break; }
                        if (!has) { cur.Add(JsonNode.FromString("port.dock")); count++; }
                    }
                }
            }

            for (int i = 0; i < rep.Roles.Count; i++)
            {
                var row = rep.Roles[i];
                if (!row.Exists)
                {
                    ScaffoldRoom(row.RoomId, row.Role, row.RoomId == rep.GalleryRoomId);
                }
                else if (!row.Reachable && !row.IsStaffOnly && !string.IsNullOrEmpty(anchorRoomId) && anchorRoomId != row.RoomId)
                {
                    string slug = row.RoomId.StartsWith("room.", StringComparison.Ordinal) ? row.RoomId.Substring(5) : row.RoomId;
                    string exitId = "exit.link_" + slug;
                    if (!entriesObj.ContainsKey(exitId))
                    {
                        var exDef = JsonNode.NewObject();
                        var exObj = exDef.AsObject();
                        exObj["from"] = JsonNode.FromString(anchorRoomId);
                        exObj["to"] = JsonNode.FromString(row.RoomId);
                        var names = JsonNode.NewArray();
                        names.AsArray().Add(JsonNode.FromString($"{TitleCase(row.Role)};{slug}"));
                        names.AsArray().Add(JsonNode.FromString("Back;out"));
                        exObj["names"] = names;
                        var portal = JsonNode.NewObject();
                        portal.AsObject()["mode"] = JsonNode.FromString("door");
                        exObj["portal"] = portal;
                        var exEntry = JsonNode.NewObject();
                        exEntry.AsObject()["kind"] = JsonNode.FromString("exit");
                        exEntry.AsObject()["def"] = exDef;
                        entriesObj[exitId] = exEntry;
                        count++;
                    }
                }
            }

            fixedCount = count;
            return fixedCount > 0 ? cloned : doc;
        }

        private static string TitleCase(string role)
        {
            if (string.IsNullOrWhiteSpace(role)) return "Port";
            string[] parts = role.Split(new[] { '_', '-', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "Port";
            for (int i = 0; i < parts.Length; i++)
            {
                string w = parts[i];
                parts[i] = char.ToUpperInvariant(w[0]) + (w.Length > 1 ? w.Substring(1) : string.Empty);
            }
            return string.Join(" ", parts);
        }

        private static void AddFinding(
            StudioStationPortBindingReport rep,
            string sev,
            string code,
            string role,
            string roomId,
            int deckIndex,
            string msg)
        {
            rep.Findings.Add(new StudioPortBindingFinding
            {
                Severity = sev,
                Code = code,
                Role = role,
                RoomId = roomId,
                DeckIndex = deckIndex,
                Message = msg,
            });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }
    }
}
