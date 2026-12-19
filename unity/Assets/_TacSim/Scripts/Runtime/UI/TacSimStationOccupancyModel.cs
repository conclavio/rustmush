// Pure C# parity Station Room Crowd Density, Storefront Staffing, and
// Occupancy Heatmap Analyzer for Unity StationLayoutView
// (parity with web station-occupancy.ts, Content Studio PR 34).
using System;
using System.Collections.Generic;

namespace TacSim.UI
{
    public enum OccupancyHeatTier
    {
        Empty = 0,
        Quiet = 1,
        Lively = 2,
        Crowded = 3,
    }

    public sealed class StudioRoomOccupancyMetrics
    {
        public string RoomId = string.Empty;
        public string RoomName = string.Empty;
        public int DeckIndex;
        public int AreaM2;
        public int NpcCount;
        public int StorefrontItemCount;
        public double NpcsPer100M2;
        public OccupancyHeatTier HeatTier = OccupancyHeatTier.Empty;
    }

    public sealed class StudioOccupancyFinding
    {
        public bool IsError;
        public string Code = string.Empty;
        public int DeckIndex;
        public string RoomId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioStationOccupancyReport
    {
        public int TotalRooms;
        public int PopulatedRooms;
        public int TotalNpcs;
        public int TotalStorefronts;
        public int LivelinessScore = 100;
        public readonly List<StudioRoomOccupancyMetrics> Rooms = new List<StudioRoomOccupancyMetrics>();
        public readonly List<StudioOccupancyFinding> Findings = new List<StudioOccupancyFinding>();
    }

    public static class TacSimStationOccupancyModel
    {
        public static StudioStationOccupancyReport Analyze(
            StationBlueprint blueprint,
            ContentStudioCatalog catalog)
        {
            var rep = new StudioStationOccupancyReport();
            if (blueprint == null) return rep;

            var roomIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Rooms.Count; i++) roomIds.Add(blueprint.Rooms[i].Id);

            var npcCountByRoom = new Dictionary<string, int>(StringComparer.Ordinal);
            if (catalog != null)
            {
                for (int i = 0; i < catalog.Npcs.Count; i++)
                {
                    var npc = catalog.Npcs[i];
                    if (!string.Equals(npc.RoomPack, blueprint.PackId, StringComparison.Ordinal))
                        continue;
                    if (!roomIds.Contains(npc.Room))
                    {
                        rep.Findings.Add(new StudioOccupancyFinding
                        {
                            IsError = true,
                            Code = "ORPHAN_NPC_ROOM",
                            DeckIndex = blueprint.Decks.Count > 0 ? blueprint.Decks[0].Index : 0,
                            RoomId = npc.Room,
                            Message = $"NPC '{npc.Name}' is placed in missing room '{npc.Room}'.",
                        });
                        continue;
                    }
                    npcCountByRoom.TryGetValue(npc.Room, out int cur);
                    npcCountByRoom[npc.Room] = cur + 1;
                }
            }

            var itemCountByRoom = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Items.Count; i++)
            {
                string rid = blueprint.Items[i].Room;
                if (!roomIds.Contains(rid)) continue;
                itemCountByRoom.TryGetValue(rid, out int cur);
                itemCountByRoom[rid] = cur + 1;
            }

            rep.TotalRooms = blueprint.Rooms.Count;
            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                var rm = blueprint.Rooms[i];
                double rw = Math.Max(1.0, rm.X1 - rm.X0);
                double rh = Math.Max(1.0, rm.Y1 - rm.Y0);
                int area = (int)Math.Round(rw * rh);
                npcCountByRoom.TryGetValue(rm.Id, out int npcs);
                itemCountByRoom.TryGetValue(rm.Id, out int stores);
                double density = Math.Round((npcs / (double)area) * 100.0, 1);

                OccupancyHeatTier tier = OccupancyHeatTier.Empty;
                if (npcs >= 5 || density > 10.0) tier = OccupancyHeatTier.Crowded;
                else if (npcs >= 2 || (npcs >= 1 && stores > 0)) tier = OccupancyHeatTier.Lively;
                else if (npcs > 0 || stores > 0) tier = OccupancyHeatTier.Quiet;

                if (npcs > 0 || stores > 0) rep.PopulatedRooms++;
                rep.TotalNpcs += npcs;
                rep.TotalStorefronts += stores;

                if (stores > 0 && npcs == 0)
                {
                    rep.Findings.Add(new StudioOccupancyFinding
                    {
                        IsError = false,
                        Code = "UNSTAFFED_STOREFRONT",
                        DeckIndex = rm.FloorIndex,
                        RoomId = rm.Id,
                        Message = $"Storefront room '{rm.Name}' has {stores} manifold(s) but 0 NPCs.",
                    });
                }
                if (tier == OccupancyHeatTier.Crowded)
                {
                    rep.Findings.Add(new StudioOccupancyFinding
                    {
                        IsError = false,
                        Code = "OVERCROWDED_ROOM",
                        DeckIndex = rm.FloorIndex,
                        RoomId = rm.Id,
                        Message = $"Room '{rm.Name}' is crowded ({npcs} NPCs, {density:0.#}/100m2).",
                    });
                }

                rep.Rooms.Add(new StudioRoomOccupancyMetrics
                {
                    RoomId = rm.Id,
                    RoomName = rm.Name,
                    DeckIndex = rm.FloorIndex,
                    AreaM2 = area,
                    NpcCount = npcs,
                    StorefrontItemCount = stores,
                    NpcsPer100M2 = density,
                    HeatTier = tier,
                });
            }

            int errPen = 0, warnPen = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
                if (rep.Findings[i].IsError) errPen += 15; else warnPen += 6;
            int bonus = rep.TotalRooms > 0 ? (int)Math.Round((rep.PopulatedRooms / (double)rep.TotalRooms) * 20.0) : 20;
            rep.LivelinessScore = Math.Max(0, Math.Min(100, 80 + bonus - errPen - warnPen));
            return rep;
        }
    }
}
