// Pure C# parity Station Room Crowd Density, Storefront Staffing, and
// Occupancy Heatmap Analyzer for Unity StationLayoutView
// (parity with web station-occupancy.ts, Content Studio PR 34).
using System;
using System.Collections.Generic;
using TacSim.Core;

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

    public sealed class StudioDeckOccupancySummary
    {
        public int DeckIndex;
        public string DeckName = string.Empty;
        public int RoomCount;
        public int PopulatedRoomCount;
        public int NpcCount;
        public int StorefrontCount;
    }

    public sealed class StudioStationOccupancyReport
    {
        public int TotalRooms;
        public int PopulatedRooms;
        public int TotalNpcs;
        public int TotalStorefronts;
        public int LivelinessScore = 100;
        public readonly List<StudioRoomOccupancyMetrics> Rooms = new List<StudioRoomOccupancyMetrics>();
        public readonly List<StudioDeckOccupancySummary> Decks = new List<StudioDeckOccupancySummary>();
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
            string prefix = !string.IsNullOrEmpty(blueprint.PackId) ? blueprint.PackId + "." : string.Empty;
            string NormalizeRoom(string raw)
            {
                if (string.IsNullOrEmpty(raw)) return string.Empty;
                if (roomIds.Contains(raw)) return raw;
                if (!string.IsNullOrEmpty(prefix) && raw.StartsWith(prefix, StringComparison.Ordinal))
                {
                    string stripped = raw.Substring(prefix.Length);
                    if (roomIds.Contains(stripped)) return stripped;
                }
                int idx = raw.LastIndexOf(".room.", StringComparison.Ordinal);
                if (idx >= 0)
                {
                    string cand = raw.Substring(idx + 1);
                    if (roomIds.Contains(cand)) return cand;
                }
                return raw;
            }

            var npcCountByRoom = new Dictionary<string, int>(StringComparer.Ordinal);
            if (catalog != null)
            {
                for (int i = 0; i < catalog.Npcs.Count; i++)
                {
                    var npc = catalog.Npcs[i];
                    if (!string.Equals(npc.RoomPack, blueprint.PackId, StringComparison.Ordinal))
                        continue;
                    string rmId = NormalizeRoom(npc.Room);
                    if (!roomIds.Contains(rmId))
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
                    npcCountByRoom.TryGetValue(rmId, out int cur);
                    npcCountByRoom[rmId] = cur + 1;
                }
            }

            var itemCountByRoom = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Items.Count; i++)
            {
                string rid = NormalizeRoom(blueprint.Items[i].Room);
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
                int area = (int)Math.Round(rw * rh, MidpointRounding.AwayFromZero);
                npcCountByRoom.TryGetValue(rm.Id, out int npcs);
                itemCountByRoom.TryGetValue(rm.Id, out int stores);
                double density = Math.Round((npcs / (double)area) * 100.0, 1, MidpointRounding.AwayFromZero);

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

            for (int d = 0; d < blueprint.Decks.Count; d++)
            {
                var deck = blueprint.Decks[d];
                int dRooms = 0, dPop = 0, dNpcs = 0, dStores = 0;
                string firstRoomId = string.Empty;
                for (int r = 0; r < rep.Rooms.Count; r++)
                {
                    var rm = rep.Rooms[r];
                    if (rm.DeckIndex != deck.Index) continue;
                    if (string.IsNullOrEmpty(firstRoomId)) firstRoomId = rm.RoomId;
                    dRooms++;
                    if (rm.NpcCount > 0 || rm.StorefrontItemCount > 0) dPop++;
                    dNpcs += rm.NpcCount;
                    dStores += rm.StorefrontItemCount;
                }
                if (dRooms >= 2 && dNpcs == 0)
                {
                    rep.Findings.Add(new StudioOccupancyFinding
                    {
                        IsError = false,
                        Code = "UNPOPULATED_DECK",
                        DeckIndex = deck.Index,
                        RoomId = firstRoomId,
                        Message = $"Deck {deck.Index} ({deck.Name}) has {dRooms} rooms with 0 assigned NPCs.",
                    });
                }
                rep.Decks.Add(new StudioDeckOccupancySummary
                {
                    DeckIndex = deck.Index,
                    DeckName = deck.Name,
                    RoomCount = dRooms,
                    PopulatedRoomCount = dPop,
                    NpcCount = dNpcs,
                    StorefrontCount = dStores,
                });
            }

            int errPen = 0, warnPen = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
                if (rep.Findings[i].IsError) errPen += 15; else warnPen += 6;
            int bonus = rep.TotalRooms > 0 ? (int)Math.Round((rep.PopulatedRooms / (double)rep.TotalRooms) * 20.0, MidpointRounding.AwayFromZero) : 20;
            rep.LivelinessScore = Math.Max(0, Math.Min(100, 80 + bonus - errPen - warnPen));
            return rep;
        }

        private static bool IsCrowdedState(int count, int areaM2)
        {
            double density = Math.Round((count / (double)Math.Max(1, areaM2)) * 100.0, 1, MidpointRounding.AwayFromZero);
            return count >= 5 || density > 10.0;
        }

        private sealed class SimOccRoom
        {
            public string RoomId;
            public int DeckIndex;
            public int AreaM2;
            public int StorefrontCount;
            public int NpcCount;
        }

        private sealed class SimOccNpc
        {
            public string EntryId;
            public string Name;
            public string Tier;
            public bool Owned;
            public string RoomId;
            public bool IsOrphan;
            public bool CodeBound;
            public bool Moved;
        }

        /// <summary>
        /// Plan the moves of a station's NPCs. Only NPCs of the station's own cast pack move, and never
        /// into or out of a restricted room.
        /// </summary>
        public static StudioOccupancyRebalancePlan PlanOccupancyRebalance(
            StationBlueprint blueprint,
            ContentStudioCatalog catalog)
        {
            var before = Analyze(blueprint, catalog);
            var plan = new StudioOccupancyRebalancePlan
            {
                BeforeLivelinessScore = before.LivelinessScore,
                AfterLivelinessScore = before.LivelinessScore,
            };
            for (int i = 0; i < before.Findings.Count; i++)
            {
                string c = before.Findings[i].Code;
                if (c == "OVERCROWDED_ROOM") plan.BeforeCrowdedCount++;
                else if (c == "UNSTAFFED_STOREFRONT") plan.BeforeUnstaffedCount++;
                else if (c == "ORPHAN_NPC_ROOM") plan.BeforeOrphanCount++;
            }
            plan.AfterCrowdedCount = plan.BeforeCrowdedCount;
            plan.AfterUnstaffedCount = plan.BeforeUnstaffedCount;
            plan.AfterOrphanCount = plan.BeforeOrphanCount;
            plan.UnresolvedCrowdedRooms = plan.BeforeCrowdedCount;

            if (blueprint == null || blueprint.Rooms.Count == 0) return plan;

            var roomIds = new HashSet<string>(StringComparer.Ordinal);
            var restricted = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                roomIds.Add(blueprint.Rooms[i].Id);
                if (blueprint.Rooms[i].Access == "restricted") restricted.Add(blueprint.Rooms[i].Id);
            }
            string prefix = !string.IsNullOrEmpty(blueprint.PackId) ? blueprint.PackId + "." : string.Empty;
            string NormalizeRoom(string raw)
            {
                if (string.IsNullOrEmpty(raw)) return string.Empty;
                if (roomIds.Contains(raw)) return raw;
                if (!string.IsNullOrEmpty(prefix) && raw.StartsWith(prefix, StringComparison.Ordinal))
                {
                    string stripped = raw.Substring(prefix.Length);
                    if (roomIds.Contains(stripped)) return stripped;
                }
                int idx = raw.LastIndexOf(".room.", StringComparison.Ordinal);
                if (idx >= 0)
                {
                    string cand = raw.Substring(idx + 1);
                    if (roomIds.Contains(cand)) return cand;
                }
                return raw;
            }

            var simRooms = new Dictionary<string, SimOccRoom>(StringComparer.Ordinal);
            var simRoomList = new List<SimOccRoom>();
            var deckRoomCounts = new Dictionary<int, int>();
            var deckNpcCounts = new Dictionary<int, int>();
            for (int i = 0; i < before.Rooms.Count; i++)
            {
                var r = before.Rooms[i];
                var sr = new SimOccRoom
                {
                    RoomId = r.RoomId,
                    DeckIndex = r.DeckIndex,
                    AreaM2 = r.AreaM2,
                    StorefrontCount = r.StorefrontItemCount,
                    NpcCount = r.NpcCount,
                };
                simRooms[r.RoomId] = sr;
                simRoomList.Add(sr);
                deckRoomCounts[r.DeckIndex] = (deckRoomCounts.TryGetValue(r.DeckIndex, out int rc) ? rc : 0) + 1;
                deckNpcCounts[r.DeckIndex] = (deckNpcCounts.TryGetValue(r.DeckIndex, out int nc) ? nc : 0) + r.NpcCount;
            }

            string castPackId = TacSimStationLayoutModel.CastPackIdForStation(blueprint.PackId);
            var simNpcs = new List<SimOccNpc>();
            if (catalog != null)
            {
                for (int i = 0; i < catalog.Npcs.Count; i++)
                {
                    var n = catalog.Npcs[i];
                    if (!string.Equals(n.RoomPack, blueprint.PackId, StringComparison.Ordinal)) continue;
                    string norm = NormalizeRoom(n.Room);
                    simNpcs.Add(new SimOccNpc
                    {
                        EntryId = n.EntryId,
                        Name = string.IsNullOrEmpty(n.Name) ? n.EntryId : n.Name,
                        Tier = n.Tier,
                        Owned = string.Equals(n.PackId, castPackId, StringComparison.Ordinal),
                        RoomId = norm,
                        IsOrphan = !roomIds.Contains(norm),
                        CodeBound = n.CodeBound,
                    });
                }
            }
            simNpcs.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));

            for (int i = 0; i < simNpcs.Count; i++)
            {
                var n = simNpcs[i];
                if (!n.CodeBound) continue;
                if (n.IsOrphan || (simRooms.TryGetValue(n.RoomId, out var rm) && IsCrowdedState(rm.NpcCount, rm.AreaM2)))
                    plan.PinnedCodeBoundCount++;
            }

            void ExecuteMove(SimOccNpc npc, string toRoomId, string reason)
            {
                if (!simRooms.TryGetValue(toRoomId, out var dst)) return;
                string fromRoomId = npc.RoomId;
                if (!npc.IsOrphan && simRooms.TryGetValue(fromRoomId, out var src))
                {
                    src.NpcCount = Math.Max(0, src.NpcCount - 1);
                    deckNpcCounts[src.DeckIndex] = Math.Max(0, (deckNpcCounts.TryGetValue(src.DeckIndex, out int dn) ? dn : 0) - 1);
                }
                dst.NpcCount++;
                deckNpcCounts[dst.DeckIndex] = (deckNpcCounts.TryGetValue(dst.DeckIndex, out int ddn) ? ddn : 0) + 1;
                npc.RoomId = toRoomId;
                npc.IsOrphan = false;
                npc.Moved = true;
                plan.Moves.Add(new StudioOccupancyRelocationMove
                {
                    NpcEntryId = npc.EntryId,
                    NpcName = npc.Name,
                    NpcTier = npc.Tier,
                    FromRoomId = fromRoomId,
                    ToRoomId = toRoomId,
                    Reason = reason,
                });
            }

            bool MayMove(SimOccNpc n) => !n.Moved && !n.CodeBound && n.Owned;

            SimOccNpc PickMovableInRoom(string roomId)
            {
                if (restricted.Contains(roomId)) return null;
                for (int i = 0; i < simNpcs.Count; i++)
                {
                    var n = simNpcs[i];
                    if (MayMove(n) && !n.IsOrphan && string.Equals(n.RoomId, roomId, StringComparison.Ordinal))
                        return n;
                }
                return null;
            }

            SimOccRoom PickBestReceiver(string srcRoomId, int? preferredDeck)
            {
                var cands = new List<SimOccRoom>();
                for (int i = 0; i < simRoomList.Count; i++)
                {
                    var r = simRoomList[i];
                    if (!string.Equals(r.RoomId, srcRoomId, StringComparison.Ordinal) && !restricted.Contains(r.RoomId) && !IsCrowdedState(r.NpcCount + 1, r.AreaM2))
                        cands.Add(r);
                }
                if (cands.Count == 0) return null;
                cands.Sort((a, b) =>
                {
                    int aEmpty = ((deckRoomCounts.TryGetValue(a.DeckIndex, out int arc) ? arc : 0) >= 2 && (deckNpcCounts.TryGetValue(a.DeckIndex, out int anc) ? anc : 0) == 0) ? 0 : 1;
                    int bEmpty = ((deckRoomCounts.TryGetValue(b.DeckIndex, out int brc) ? brc : 0) >= 2 && (deckNpcCounts.TryGetValue(b.DeckIndex, out int bnc) ? bnc : 0) == 0) ? 0 : 1;
                    if (aEmpty != bEmpty) return aEmpty.CompareTo(bEmpty);
                    if (a.NpcCount != b.NpcCount) return a.NpcCount.CompareTo(b.NpcCount);
                    if (preferredDeck.HasValue)
                    {
                        int aSame = a.DeckIndex == preferredDeck.Value ? 0 : 1;
                        int bSame = b.DeckIndex == preferredDeck.Value ? 0 : 1;
                        if (aSame != bSame) return aSame.CompareTo(bSame);
                    }
                    if (b.AreaM2 != a.AreaM2) return b.AreaM2.CompareTo(a.AreaM2);
                    return string.CompareOrdinal(a.RoomId, b.RoomId);
                });
                return cands[0];
            }

            // Pass A: Staff unstaffed storefronts
            var unstaffed = new List<SimOccRoom>();
            for (int i = 0; i < simRoomList.Count; i++)
            {
                var r = simRoomList[i];
                if (r.StorefrontCount > 0 && r.NpcCount == 0 && !restricted.Contains(r.RoomId) && !IsCrowdedState(1, r.AreaM2))
                    unstaffed.Add(r);
            }
            unstaffed.Sort((a, b) =>
            {
                int cmp = b.StorefrontCount.CompareTo(a.StorefrontCount);
                if (cmp != 0) return cmp;
                cmp = b.AreaM2.CompareTo(a.AreaM2);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.RoomId, b.RoomId);
            });

            for (int ti = 0; ti < unstaffed.Count; ti++)
            {
                var target = unstaffed[ti];
                SimOccNpc orphan = null;
                for (int i = 0; i < simNpcs.Count; i++)
                {
                    if (MayMove(simNpcs[i]) && simNpcs[i].IsOrphan) { orphan = simNpcs[i]; break; }
                }
                if (orphan != null)
                {
                    ExecuteMove(orphan, target.RoomId, "staff_storefront_from_orphan");
                    continue;
                }

                var crowdedDonors = new List<SimOccRoom>();
                for (int i = 0; i < simRoomList.Count; i++)
                {
                    var r = simRoomList[i];
                    if (r.RoomId != target.RoomId && IsCrowdedState(r.NpcCount, r.AreaM2)) crowdedDonors.Add(r);
                }
                crowdedDonors.Sort((a, b) => b.NpcCount != a.NpcCount ? b.NpcCount.CompareTo(a.NpcCount) : string.CompareOrdinal(a.RoomId, b.RoomId));
                bool movedOne = false;
                for (int ci = 0; ci < crowdedDonors.Count; ci++)
                {
                    var donor = PickMovableInRoom(crowdedDonors[ci].RoomId);
                    if (donor != null) { ExecuteMove(donor, target.RoomId, "staff_storefront_from_crowded"); movedOne = true; break; }
                }
                if (movedOne) continue;

                var surplus = new List<SimOccRoom>();
                for (int i = 0; i < simRoomList.Count; i++)
                {
                    var r = simRoomList[i];
                    if (r.RoomId != target.RoomId && r.NpcCount >= 2) surplus.Add(r);
                }
                surplus.Sort((a, b) => b.NpcCount != a.NpcCount ? b.NpcCount.CompareTo(a.NpcCount) : string.CompareOrdinal(a.RoomId, b.RoomId));
                for (int si = 0; si < surplus.Count; si++)
                {
                    var donor = PickMovableInRoom(surplus[si].RoomId);
                    if (donor != null) { ExecuteMove(donor, target.RoomId, "staff_storefront_from_surplus"); break; }
                }
            }

            // Pass B1: Rescue remaining orphan NPCs
            for (int i = 0; i < simNpcs.Count; i++)
            {
                var n = simNpcs[i];
                if (!MayMove(n) || !n.IsOrphan) continue;
                var dst = PickBestReceiver(null, null);
                if (dst != null) ExecuteMove(n, dst.RoomId, "rescue_orphan");
            }

            // Pass B2: Relieve overcrowded rooms
            var crowdedQueue = new List<SimOccRoom>();
            for (int i = 0; i < simRoomList.Count; i++)
                if (IsCrowdedState(simRoomList[i].NpcCount, simRoomList[i].AreaM2)) crowdedQueue.Add(simRoomList[i]);
            crowdedQueue.Sort((a, b) => b.NpcCount != a.NpcCount ? b.NpcCount.CompareTo(a.NpcCount) : string.CompareOrdinal(a.RoomId, b.RoomId));
            for (int ci = 0; ci < crowdedQueue.Count; ci++)
            {
                var src = crowdedQueue[ci];
                while (IsCrowdedState(src.NpcCount, src.AreaM2))
                {
                    var donor = PickMovableInRoom(src.RoomId);
                    if (donor == null) break;
                    var dst = PickBestReceiver(src.RoomId, src.DeckIndex);
                    if (dst == null) break;
                    ExecuteMove(donor, dst.RoomId, "relieve_crowding");
                }
            }

            // Pass C: Populate remaining unpopulated multi-room decks from lively surplus
            var sortedDecks = new List<StationDeckInfo>(blueprint.Decks);
            sortedDecks.Sort((a, b) => a.Index.CompareTo(b.Index));
            for (int di = 0; di < sortedDecks.Count; di++)
            {
                var deck = sortedDecks[di];
                int dRoomCnt = deckRoomCounts.TryGetValue(deck.Index, out int rc) ? rc : 0;
                int dNpcCnt = deckNpcCounts.TryGetValue(deck.Index, out int nc) ? nc : 0;
                if (dRoomCnt < 2 || dNpcCnt > 0) continue;
                var targets = new List<SimOccRoom>();
                for (int i = 0; i < simRoomList.Count; i++)
                {
                    var r = simRoomList[i];
                    if (r.DeckIndex == deck.Index && !restricted.Contains(r.RoomId) && !IsCrowdedState(r.NpcCount + 1, r.AreaM2)) targets.Add(r);
                }
                targets.Sort((a, b) => b.AreaM2 != a.AreaM2 ? b.AreaM2.CompareTo(a.AreaM2) : string.CompareOrdinal(a.RoomId, b.RoomId));
                if (targets.Count == 0) continue;
                var surplus = new List<SimOccRoom>();
                for (int i = 0; i < simRoomList.Count; i++)
                {
                    var r = simRoomList[i];
                    if (r.DeckIndex != deck.Index && r.NpcCount >= 2) surplus.Add(r);
                }
                surplus.Sort((a, b) => b.NpcCount != a.NpcCount ? b.NpcCount.CompareTo(a.NpcCount) : string.CompareOrdinal(a.RoomId, b.RoomId));
                for (int si = 0; si < surplus.Count; si++)
                {
                    var donor = PickMovableInRoom(surplus[si].RoomId);
                    if (donor != null) { ExecuteMove(donor, targets[0].RoomId, "populate_empty_deck"); break; }
                }
            }

            // Post-rebalance metrics
            int afterOrphans = 0;
            for (int i = 0; i < simNpcs.Count; i++) if (simNpcs[i].IsOrphan) afterOrphans++;
            int afterCrowded = 0, afterUnstaffed = 0, afterPop = 0;
            for (int i = 0; i < simRoomList.Count; i++)
            {
                var r = simRoomList[i];
                if (r.NpcCount > 0 || r.StorefrontCount > 0) afterPop++;
                if (r.StorefrontCount > 0 && r.NpcCount == 0) afterUnstaffed++;
                if (IsCrowdedState(r.NpcCount, r.AreaM2)) afterCrowded++;
            }
            int afterUnpopDecks = 0;
            for (int di = 0; di < blueprint.Decks.Count; di++)
            {
                int idx = blueprint.Decks[di].Index;
                if ((deckRoomCounts.TryGetValue(idx, out int rc) ? rc : 0) >= 2 &&
                    (deckNpcCounts.TryGetValue(idx, out int nc) ? nc : 0) == 0)
                    afterUnpopDecks++;
            }
            int afterErrPen = afterOrphans * 15;
            int afterWarnPen = (afterCrowded + afterUnstaffed + afterUnpopDecks) * 6;
            int afterBonus = blueprint.Rooms.Count > 0
                ? (int)Math.Round((afterPop / (double)blueprint.Rooms.Count) * 20.0, MidpointRounding.AwayFromZero)
                : 20;
            plan.AfterLivelinessScore = Math.Max(0, Math.Min(100, 80 + afterBonus - afterErrPen - afterWarnPen));
            plan.LivelinessGain = plan.AfterLivelinessScore - plan.BeforeLivelinessScore;
            plan.AfterCrowdedCount = afterCrowded;
            plan.AfterUnstaffedCount = afterUnstaffed;
            plan.AfterOrphanCount = afterOrphans;
            plan.UnresolvedCrowdedRooms = afterCrowded;
            return plan;
        }

        public static JsonNode ApplyRebalanceToCastDoc(
            JsonNode castDoc,
            StudioOccupancyRebalancePlan plan,
            out int appliedCount)
        {
            appliedCount = 0;
            if (castDoc == null || !castDoc.IsObject || plan == null || plan.Moves.Count == 0) return castDoc;
            var clone = castDoc.Clone();
            if (!clone["entries"].IsObject) return castDoc;
            var entries = clone["entries"];
            for (int i = 0; i < plan.Moves.Count; i++)
            {
                var mv = plan.Moves[i];
                var entry = entries[mv.NpcEntryId];
                if (entry == null || !entry.IsObject || !entry["def"].IsObject) continue;
                var def = entry["def"];
                if (!string.Equals(def.Str("room", string.Empty), mv.ToRoomId, StringComparison.Ordinal))
                {
                    def["room"] = JsonNode.FromString(mv.ToRoomId);
                    appliedCount++;
                }
            }
            return appliedCount > 0 ? clone : castDoc;
        }
    }

    public sealed class StudioOccupancyRelocationMove
    {
        public string NpcEntryId = string.Empty;
        public string NpcName = string.Empty;
        public string NpcTier = string.Empty;
        public string FromRoomId = string.Empty;
        public string ToRoomId = string.Empty;
        public string Reason = string.Empty;
    }

    public sealed class StudioOccupancyRebalancePlan
    {
        public int BeforeLivelinessScore = 100;
        public int AfterLivelinessScore = 100;
        public int LivelinessGain;
        public int BeforeCrowdedCount;
        public int AfterCrowdedCount;
        public int BeforeUnstaffedCount;
        public int AfterUnstaffedCount;
        public int BeforeOrphanCount;
        public int AfterOrphanCount;
        public int PinnedCodeBoundCount;
        public int UnresolvedCrowdedRooms;
        public readonly List<StudioOccupancyRelocationMove> Moves = new List<StudioOccupancyRelocationMove>();
    }
}
