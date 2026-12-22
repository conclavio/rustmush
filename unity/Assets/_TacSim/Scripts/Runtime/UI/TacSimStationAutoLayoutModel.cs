using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioWingStampResult
    {
        public JsonNode Doc;
        public readonly List<string> CreatedRoomIds = new List<string>();
        public int CreatedExitCount;
        public string CreatedManifoldId = string.Empty;
        /// <summary>Why nothing was stamped.</summary>
        public string Error = string.Empty;
    }

    /// <summary>
    /// Pure C# parity Station Deck Auto-Layout (overlap elimination), Architectural Wing
    /// Stamp Templates, and Standalone Technical Floorplan SVG Exporter
    /// (mirrors `web/src/lib/content/station-autolayout.ts`).
    /// </summary>
    public static class TacSimStationAutoLayoutModel
    {
        /// <summary>
        /// Rearrange the rooms of a deck into rows without overlaps, inside the hull. When the rooms do
        /// not fit, nothing moves and `error` says so.
        /// </summary>
        public static JsonNode AutoArrangeDeck(
            JsonNode doc,
            int deckIndex,
            out int movedCount,
            out string error,
            float gapM = 0f,
            float gridSize = 5f,
            float maxRowWidthM = 110f)
        {
            movedCount = 0;
            error = string.Empty;
            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            if (bp == null) return doc;

            var deckRooms = new List<StationRoomInfo>();
            for (int i = 0; i < bp.Rooms.Count; i++)
                if (bp.Rooms[i].FloorIndex == deckIndex) deckRooms.Add(bp.Rooms[i]);
            if (deckRooms.Count == 0) return doc;

            var degree = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < bp.Exits.Count; i++)
            {
                var e = bp.Exits[i];
                string f = StripPackRoomRef(e.From, bp.PackId);
                string t = StripPackRoomRef(e.To, bp.PackId);
                degree[f] = degree.TryGetValue(f, out int df) ? df + 1 : 1;
                degree[t] = degree.TryGetValue(t, out int dt) ? dt + 1 : 1;
            }
            deckRooms.Sort((a, b) =>
            {
                int da = degree.TryGetValue(a.Id, out int va) ? va : 0;
                int db = degree.TryGetValue(b.Id, out int vb) ? vb : 0;
                if (db != da) return db.CompareTo(da);
                return string.Compare(a.Name, b.Name, StringComparison.Ordinal);
            });

            // The hull the rooms must stay in; a pack with no footprints at all packs from the origin.
            var hull = TacSimStationAtlasRules.HullRings(doc, bp.PrimarySiteId, deckRooms[0].StructureId);
            double grid = Math.Max(1.0, gridSize);
            double SnapUp(double v) => Math.Ceiling(v / grid - 1e-9) * grid;
            double loX = double.NegativeInfinity, loY = double.NegativeInfinity, hiX = double.PositiveInfinity;
            foreach (var ring in hull)
            {
                double ringX0 = double.PositiveInfinity, ringY0 = double.PositiveInfinity, ringX1 = double.NegativeInfinity;
                foreach (var p in ring)
                {
                    ringX0 = Math.Min(ringX0, p.X / 100);
                    ringY0 = Math.Min(ringY0, p.Y / 100);
                    ringX1 = Math.Max(ringX1, p.X / 100);
                }
                loX = Math.Max(loX, ringX0);
                loY = Math.Max(loY, ringY0);
                hiX = Math.Min(hiX, ringX1);
            }
            double startX = hull.Count > 0 ? SnapUp(loX) : 0;
            double startY = hull.Count > 0 ? SnapUp(loY) : 0;
            double endX = Math.Min(startX + maxRowWidthM, hiX);
            // In a hull a room keeps its size, so what stands in it moves with it. One with no area gets some.
            double Side(double m) =>
                m <= 0 || hull.Count == 0 ? Math.Max(10, Math.Round(m, MidpointRounding.AwayFromZero)) : m;

            JsonNode nextDoc = doc;
            double cursorX = startX;
            double cursorY = startY;
            double rowHeight = 0;

            for (int i = 0; i < deckRooms.Count; i++)
            {
                var rm = deckRooms[i];
                double w = Side(Math.Round((double)rm.X1 - rm.X0, 2));
                double h = Side(Math.Round((double)rm.Y1 - rm.Y0, 2));
                if (cursorX > startX && cursorX + w > endX)
                {
                    cursorX = startX;
                    cursorY = SnapUp(cursorY + rowHeight + gapM);
                    rowHeight = 0;
                }
                double x0 = SnapUp(cursorX);
                double y0 = SnapUp(cursorY);
                var block = TacSimStationAtlasRules.RectRing(x0, y0, x0 + w, y0 + h);
                if (block == null || !hull.TrueForAll(outer => TacSimStationAtlasRules.RingInside(outer, block)))
                {
                    movedCount = 0;
                    error = $"The rooms of Deck {deckIndex} do not fit inside the hull in rows. Nothing moved.";
                    return doc;
                }
                if (Math.Abs(x0 - rm.X0) > 0.005 || Math.Abs(y0 - rm.Y0) > 0.005 ||
                    Math.Abs((x0 + w) - rm.X1) > 0.005 || Math.Abs((y0 + h) - rm.Y1) > 0.005)
                {
                    movedCount++;
                    nextDoc = TacSimStationLayoutModel.UpdateRoomRect(
                        nextDoc, rm.Id, (float)x0, (float)y0, (float)(x0 + w), (float)(y0 + h), deckIndex);
                }
                cursorX = x0 + w + gapM;
                if (h > rowHeight) rowHeight = h;
            }
            return nextDoc;
        }

        /// <summary>
        /// Stamp a wing onto free ground of a deck inside the hull. With no free place, or no rooms left in
        /// the budget, nothing is stamped and `Error` says why.
        /// </summary>
        public static StudioWingStampResult StampWingTemplate(
            JsonNode doc,
            int deckIndex,
            string kind = "market_wing",
            string anchorRoomId = "")
        {
            var result = new StudioWingStampResult { Doc = doc };
            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            if (bp == null) return result;

            bool hasExistingDock = bp.Rooms.Exists(r => r.Markers.Contains("port.dock"));
            // Every wing has three rooms.
            result.Error = TacSimStationLayoutModel.RoomBudgetProblem(bp, 3);
            if (result.Error.Length > 0) return result;

            // The free place nearest to the right of the rooms that the deck holds.
            bool PlaceOn(JsonNode on, int floorIndex, float w, float h, out float x, out float y)
            {
                var onBp = TacSimStationLayoutModel.ParseBlueprint(on);
                bool any = false;
                float maxX = float.MinValue;
                float minY = float.MaxValue;
                foreach (var r in onBp.Rooms)
                {
                    if (r.FloorIndex != floorIndex) continue;
                    any = true;
                    maxX = Math.Max(maxX, r.X1);
                    minY = Math.Min(minY, r.Y0);
                }
                bool found = TacSimStationLayoutModel.FindSpot(
                    on, onBp, onBp.PrimaryStructureId, floorIndex, w, h,
                    any ? SnapHalfUp(maxX + 10f, 5f) : 0f,
                    any ? SnapHalfUp(minY, 5f) : 0f,
                    out double spotX, out double spotY);
                x = (float)spotX;
                y = (float)spotY;
                if (!found) result.Error = $"Deck {floorIndex} has no free {w:0} by {h:0} m inside the hull for this wing.";
                return found;
            }

            if (kind == "vertical_core")
            {
                JsonNode curV = doc;
                int upperDeckIndex = -1;
                for (int i = 0; i < bp.Decks.Count; i++)
                {
                    if (bp.Decks[i].Index > deckIndex && (upperDeckIndex < 0 || bp.Decks[i].Index < upperDeckIndex))
                        upperDeckIndex = bp.Decks[i].Index;
                }
                if (upperDeckIndex < 0)
                {
                    curV = TacSimStationLayoutModel.AddDeck(curV, "Upper Mezzanine", 4.5f);
                    var nextBp = TacSimStationLayoutModel.ParseBlueprint(curV);
                    if (nextBp != null)
                    {
                        for (int i = 0; i < nextBp.Decks.Count; i++)
                        {
                            if (nextBp.Decks[i].Index > deckIndex && (upperDeckIndex < 0 || nextBp.Decks[i].Index < upperDeckIndex))
                                upperDeckIndex = nextBp.Decks[i].Index;
                        }
                    }
                    if (upperDeckIndex < 0) upperDeckIndex = deckIndex + 1;
                }
                if (!PlaceOn(curV, deckIndex, 20f, 15f, out float originX, out float originY)) return result;
                if (!PlaceOn(curV, upperDeckIndex, 45f, 15f, out float uOriginX, out float uOriginY)) return result;

                curV = TacSimStationLayoutModel.AddRoom(curV, "Lower Lift Lobby", deckIndex, originX, originY, originX + 20f, originY + 15f, out string r0, "indoor", "public");
                curV = TacSimStationLayoutModel.UpdateRoomMeta(curV, r0, "Lower Lift Lobby", "Vertical transit core landing.", "Brushed steel lift doors and deck call indicators anchor the lower transit shaft.");
                SetRoomDetails(curV, r0, new[] { ("lift", "Twin counterweighted cabin doors framed in caution striping."), ("directory", "Illuminated deck directory listing concourse levels.") });

                curV = TacSimStationLayoutModel.AddRoom(curV, "Upper Lift Mezzanine", upperDeckIndex, uOriginX, uOriginY, uOriginX + 20f, uOriginY + 15f, out string r1, "indoor", "public");
                curV = TacSimStationLayoutModel.UpdateRoomMeta(curV, r1, "Upper Lift Mezzanine", "Upper deck lift landing.", "A cantilevered steel mezzanine opens out from the upper lift bulkhead.");
                SetRoomDetails(curV, r1, new[] { ("balcony", "Waist-high guard rails overlooking the lower shaft indicator."), ("lift", "Reinforced pressure-rated lift doors with manual crank override.") });

                curV = TacSimStationLayoutModel.AddRoom(curV, "Observation Gallery", upperDeckIndex, uOriginX + 20f, uOriginY, uOriginX + 45f, uOriginY + 15f, out string r2, "indoor", "public");
                curV = TacSimStationLayoutModel.UpdateRoomMeta(curV, r2, "Observation Gallery", "Upper promenade overlooking the yard.", "Thick armored viewports and bolted benches line the upper station gallery.");
                SetRoomDetails(curV, r2, new[] { ("viewports", "Multi-layered quartz panes looking out over the docking ring."), ("benches", "Riveted alloy benches bolted along the inner bulkhead.") });

                result.CreatedRoomIds.Add(r0);
                result.CreatedRoomIds.Add(r1);
                result.CreatedRoomIds.Add(r2);

                curV = TacSimStationLayoutModel.AddExit(curV, r0, r1, out _, mode: "ladder", forwardName: "up", reverseName: "down");
                curV = TacSimStationLayoutModel.AddExit(curV, r1, r2, out _, forwardName: "gallery", reverseName: "mezzanine");
                result.CreatedExitCount = 2;

                if (!string.IsNullOrEmpty(anchorRoomId))
                {
                    bool hasAnchor = false;
                    for (int i = 0; i < bp.Rooms.Count; i++)
                        if (string.Equals(bp.Rooms[i].Id, anchorRoomId, StringComparison.Ordinal)) hasAnchor = true;
                    if (hasAnchor)
                    {
                        curV = TacSimStationLayoutModel.AddExit(curV, anchorRoomId, r0, out _, forwardName: "lifts", reverseName: "main");
                        result.CreatedExitCount += 1;
                    }
                }
                result.Doc = curV;
                return result;
            }

            (string name, string shortDesc, string desc, float dx, float dy, float w, float h, string access, string marker, (string k, string v)[] details)[] specs;
            (int a, int b, string fwd, string rev)[] edges;
            int manifoldIdx = -1;
            string manifoldName = "Exchange Cargo Manifold";

            if (kind == "dock_airlock")
            {
                specs = new[]
                {
                    ("Berth Gantry", "Pressurized docking umbilical gallery.", "Heavy mooring clamps and yellow safety rails frame the primary docking collar.", 0f, 0f, 25f, 15f, "public", "port.dock",
                        new[] { ("clamps", "Hydraulic mooring jaws scarred by repeated freighter berthings."), ("collar", "A ribbed pressure sleeve bolted to the outer station flange.") }),
                    ("Pressure Lock", "Dual-bulkhead airlock vestibule.", "Green pressure gauges and steel deck grates separate the gantry from the concourse.", 25f, 0f, 20f, 15f, "public", string.Empty,
                        new[] { ("gauges", "Matched barometric dials steadied at 101 kPa."), ("grates", "Perforated alloy grating set over drainage channels.") }),
                    ("Dockmaster Office", "Berth clearance and manifest desk.", "Glass-fronted dispatch consoles track inbound clearances and tug assignments.", 25f, 15f, 20f, 15f, "restricted", string.Empty,
                        new[] { ("consoles", "Backlit berth schedules and radio log terminals."), ("window", "Reinforced sight glass overlooking the umbilical bay.") }),
                };
                edges = new[] { (0, 1, "airlock", "gantry"), (1, 2, "office", "airlock") };
            }
            else if (kind == "repair_bay")
            {
                specs = new[]
                {
                    ("Maintenance Spine", "Utility service corridor.", "Color-coded coolant pipes and overhead hoists line the steel service walkway.", 0f, 0f, 25f, 15f, "public", string.Empty,
                        new[] { ("pipes", "Insulated glycol and compressed-air trunks bolted along the bulkhead."), ("hoists", "Chain falls rated for two-tonne thruster assemblies.") }),
                    ("Drydock Fitting Bay", "Armor plate and thruster workbay.", "Welding gantries surround a recessed chassis cradle with overhead crane tracks.", 25f, 0f, 30f, 20f, "public", string.Empty,
                        new[] { ("cradle", "Heavy hydraulic jacks scored by tracked and legged hulls."), ("crane", "An overhead bridge trolley parked above the main service pit.") }),
                    ("Parts Crib", "Spares and actuator storeroom.", "Labeled steel bins hold spare servo linkages, seals, and diagnostic harnesses.", 0f, 15f, 25f, 15f, "public", string.Empty,
                        new[] { ("bins", "Barcoded drawers packed with gaskets, bearings, and drive belts."), ("bench", "A grounded diagnostic bench with torque wrenches racked above it.") }),
                };
                edges = new[] { (0, 1, "bay", "spine"), (0, 2, "crib", "spine") };
            }
            else if (kind == "hab_quarters")
            {
                specs = new[]
                {
                    ("Quarters Corridor", "Quiet residential ring passage.", "Numbered cabin doors and acoustic wall panels soften the hum of the station fans.", 0f, 0f, 25f, 15f, "public", string.Empty,
                        new[] { ("panels", "Perforated acoustic cladding painted in muted slate."), ("vents", "Low-velocity air grilles circulating warm filtered air.") }),
                    ("Crew Cabins", "Compact shift-berth sleeping bay.", "Stacked bunk alcoves and bolted kit lockers serve off-watch crews between runs.", 25f, 0f, 25f, 15f, "public", string.Empty,
                        new[] { ("bunks", "Curtained sleeping berths with individual reading lamps."), ("lockers", "Stamped aluminum footlockers anchored to the deck frame.") }),
                    ("Galley Mess", "Communal dining and hot-brew hall.", "Bolted alloy tables and a steam-vented serving counter anchor the off-duty lounge.", 0f, 15f, 25f, 15f, "public", string.Empty,
                        new[] { ("counter", "A stainless serving line smelling of roasted grain tea and broth."), ("tables", "Magnetic tray strips inlaid along narrow bolted mess tables.") }),
                };
                edges = new[] { (0, 1, "cabins", "corridor"), (0, 2, "galley", "corridor") };
            }
            else if (kind == "mining_outpost")
            {
                specs = new[]
                {
                    ("Assay Office", "Ore grade testing and claim ledger desk.", "Spectrometer hoods and core-tray scales track mineral yields across local claims.", 0f, 0f, 25f, 15f, "public", string.Empty,
                        new[] { ("spectrometer", "A shielded laser-assay bench stained with silicate dust."), ("ledger", "Claim yield charts pinned beneath plastic sleeves.") }),
                    ("Core Sample Vault", "Sealed geological sample archive.", "Climate-locked drawers store numbered drill cores and certified assay seals.", 25f, 0f, 25f, 15f, "restricted", string.Empty,
                        new[] { ("drawers", "Heavy steel core cabinets stamped with claim block coordinates."), ("seals", "Lead-wired wax stamps authenticating assayed ore lots.") }),
                    ("Ore Loading Lock", "Bulk hopper and freight chute bay.", "Dust curtains and conveyor hoppers transfer bulk ore pods toward docked haulers.", 0f, 15f, 25f, 15f, "public", string.Empty,
                        new[] { ("hopper", "An armored transfer chute fitted with strain-gauge weight cells."), ("curtains", "Weighted vinyl strips trapping loose regolith dust.") }),
                };
                edges = new[] { (0, 1, "vault", "assay"), (0, 2, "loading", "assay") };
                manifoldIdx = 2;
                manifoldName = "Ore Assay Manifold";
            }
            else if (kind == "relay_ops")
            {
                specs = new[]
                {
                    ("Comms Concourse", "Public message dispatch lobby.", "Acoustic booths and relay tariff boards serve captains filing corridor traffic.", 0f, 0f, 25f, 15f, "public", string.Empty,
                        new[] { ("booths", "Sound-baffled message terminals lined with copper mesh."), ("board", "Current entanglement burst tariffs and queue estimates.") }),
                    ("Relay Vault", "Shielded entanglement core chamber.", "Cryogenic waveguides and optical isolators protect the station's paired relay crystals.", 25f, 0f, 25f, 15f, "restricted", string.Empty,
                        new[] { ("waveguides", "Frost-rimmed cryolines humming softly around the shielded core."), ("isolators", "Gold-plated Faraday baffles guarding the transceiver rack.") }),
                    ("Signal Ops Deck", "Relay routing and SLA watch floor.", "Watch officers monitor packet latencies, bandwidth shares, and link health across the Belt.", 0f, 15f, 25f, 15f, "staff", string.Empty,
                        new[] { ("consoles", "Stacked oscilloscope waterfalls tracing active relay links."), ("logs", "Shift handover binders recording outage windows.") }),
                };
                edges = new[] { (0, 1, "vault", "comms"), (0, 2, "ops", "comms") };
            }
            else if (kind == "medical_triage")
            {
                specs = new[]
                {
                    ("Triage Reception", "Clean clinic intake desk.", "White composite bulkheads and pressure-sealed curtain bays receive injured dockhands.", 0f, 0f, 25f, 15f, "public", string.Empty,
                        new[] { ("desk", "A sanitized intake counter stocked with dosimeter badges."), ("cabinet", "Glass-fronted trauma kits sealed with tamper tape.") }),
                    ("Medbay Ward", "Pressurized diagnostic treatment bay.", "Stabilized exam frames and overhead biometric monitors line the quiet ward.", 25f, 0f, 25f, 15f, "public", string.Empty,
                        new[] { ("monitors", "Low-glare vital telemetry screens tracking oxygen saturation."), ("frames", "Gyrostabilized medical berths bolted to shock mounts.") }),
                    ("Cryo Recovery", "Zero-g trauma and decompression recovery room.", "Reinforced hyperbaric chambers stand ready for vacuum exposure incidents.", 0f, 15f, 25f, 15f, "public", string.Empty,
                        new[] { ("chambers", "Cylindrical hyperbaric pods with heavy brass pressure valves."), ("tanks", "Color-coded oxygen and nitrogen breathing gas manifolds.") }),
                };
                edges = new[] { (0, 1, "ward", "triage"), (0, 2, "recovery", "triage") };
            }
            else
            {
                specs = new[]
                {
                    ("Concourse Arcade", "Main public trade promenade.", "Overhead price tickers and cargo lockers flank the bustling station promenade.", 0f, 0f, 30f, 15f, "public", string.Empty,
                        new[] { ("tickers", "Amber LED strips scrolling spot commodity lots along the lintel."), ("lockers", "Numbered freight parcel lockers fitted with brass seal plates.") }),
                    ("Exchange Floor", "Commodity clearing and quote hall.", "Illuminated quote boards display spot lots for water, ore, and manufactured stock.", 30f, 0f, 25f, 20f, "public", string.Empty,
                        new[] { ("boards", "Columnar freight ledgers listing bid and ask lots per tonne."), ("desks", "Bolted factor counters equipped with receipt printers.") }),
                    ("Chandlery Counter", "Provisions and ship stores counter.", "Reinforced glass counters showcase vacuum seals, rations, and deck consumables.", 0f, 15f, 25f, 15f, "public", string.Empty,
                        new[] { ("counters", "Scratch-proof display cases holding suit patches and filter cartridges."), ("shelves", "Wire racks stocked with dehydrated rations and coolant jugs.") }),
                };
                edges = new[] { (0, 1, "exchange", "arcade"), (0, 2, "chandlery", "arcade") };
                manifoldIdx = 1;
            }

            float wingW = 0f, wingH = 0f;
            foreach (var s in specs)
            {
                wingW = Math.Max(wingW, s.dx + s.w);
                wingH = Math.Max(wingH, s.dy + s.h);
            }
            if (!PlaceOn(doc, deckIndex, wingW, wingH, out float wingX, out float wingY)) return result;

            JsonNode cur = doc;
            for (int i = 0; i < specs.Length; i++)
            {
                var s = specs[i];
                cur = TacSimStationLayoutModel.AddRoom(
                    cur,
                    s.name,
                    deckIndex,
                    wingX + s.dx,
                    wingY + s.dy,
                    wingX + s.dx + s.w,
                    wingY + s.dy + s.h,
                    out string roomId,
                    "indoor",
                    s.access);
                cur = TacSimStationLayoutModel.UpdateRoomMeta(cur, roomId, s.name, s.shortDesc, s.desc);
                if (!string.IsNullOrEmpty(s.marker) && !(s.marker == "port.dock" && hasExistingDock))
                    cur = TacSimStationLayoutModel.ToggleRoomMarker(cur, roomId, s.marker);
                SetRoomDetails(cur, roomId, s.details);
                result.CreatedRoomIds.Add(roomId);
            }

            for (int i = 0; i < edges.Length; i++)
            {
                string a = result.CreatedRoomIds[edges[i].a];
                string b = result.CreatedRoomIds[edges[i].b];
                cur = TacSimStationLayoutModel.AddExit(cur, a, b, out _, forwardName: edges[i].fwd, reverseName: edges[i].rev);
                result.CreatedExitCount += 1;
            }

            if (!string.IsNullOrEmpty(anchorRoomId) && result.CreatedRoomIds.Count > 0)
            {
                bool hasAnchor = false;
                for (int i = 0; i < bp.Rooms.Count; i++)
                    if (string.Equals(bp.Rooms[i].Id, anchorRoomId, StringComparison.Ordinal)) hasAnchor = true;
                if (hasAnchor)
                {
                    string wingLabel = kind == "dock_airlock" ? "gantry"
                        : kind == "repair_bay" ? "maintenance"
                        : kind == "hab_quarters" ? "quarters"
                        : kind == "mining_outpost" ? "assay"
                        : kind == "relay_ops" ? "comms"
                        : kind == "medical_triage" ? "triage"
                        : "arcade";
                    cur = TacSimStationLayoutModel.AddExit(cur, anchorRoomId, result.CreatedRoomIds[0], out _, forwardName: wingLabel, reverseName: "main");
                    result.CreatedExitCount += 1;
                }
            }

            if (manifoldIdx >= 0 && manifoldIdx < result.CreatedRoomIds.Count)
            {
                cur = TacSimStationLayoutModel.AddStorefrontItem(
                    cur,
                    manifoldName,
                    "Metered freight manifold linking station storage to the trade counter.",
                    result.CreatedRoomIds[manifoldIdx],
                    out string mfId);
                result.CreatedManifoldId = mfId;
            }

            result.Doc = cur;
            return result;
        }

        private static void SetRoomDetails(JsonNode doc, string roomId, (string k, string v)[] details)
        {
            if (details == null || details.Length == 0 || doc == null || !doc["entries"][roomId]["def"].IsObject) return;
            var det = JsonNode.NewObject();
            for (int d = 0; d < details.Length; d++)
                det[details[d].k] = JsonNode.FromString(details[d].v);
            doc["entries"][roomId]["def"]["details"] = det;
        }

        public static string RenderDeckBlueprintSvg(StationBlueprint bp, int deckIndex)
        {
            if (bp == null) return string.Empty;
            var rooms = new List<StationRoomInfo>();
            var roomMap = new Dictionary<string, StationRoomInfo>(StringComparer.Ordinal);
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < bp.Rooms.Count; i++)
            {
                var r = bp.Rooms[i];
                if (r.FloorIndex != deckIndex) continue;
                rooms.Add(r);
                roomMap[r.Id] = r;
                if (r.X0 < minX) minX = r.X0;
                if (r.Y0 < minY) minY = r.Y0;
                if (r.X1 > maxX) maxX = r.X1;
                if (r.Y1 > maxY) maxY = r.Y1;
            }
            if (rooms.Count == 0) { minX = 0; minY = 0; maxX = 100; maxY = 80; }
            minX -= 10f; minY -= 10f; maxX += 10f; maxY += 10f;
            int wPx = Math.Max(360, (int)Math.Round((maxX - minX) * 6f) + 40);
            int hPx = Math.Max(240, (int)Math.Round((maxY - minY) * 6f) + 66);

            int Tx(float x) => (int)Math.Round((x - minX) * 6f + 20f);
            int Ty(float y) => (int)Math.Round(hPx - 20f - (y - minY) * 6f);

            var sb = new StringBuilder();
            sb.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {wPx} {hPx}\" width=\"{wPx}\" height=\"{hPx}\">");
            sb.AppendLine("<rect width=\"100%\" height=\"100%\" fill=\"#0b1018\"/>");
            sb.AppendLine($"<text x=\"16\" y=\"22\" fill=\"#e6edf3\" font-family=\"monospace\" font-size=\"13\">{EscapeXml(bp.Name)} - Deck {deckIndex} ({rooms.Count} rooms)</text>");

            for (int e = 0; e < bp.Exits.Count; e++)
            {
                var ex = bp.Exits[e];
                string f = StripPackRoomRef(ex.From, bp.PackId);
                string t = StripPackRoomRef(ex.To, bp.PackId);
                if (!roomMap.TryGetValue(f, out var a) || !roomMap.TryGetValue(t, out var b)) continue;
                int x1 = Tx((a.X0 + a.X1) * 0.5f);
                int y1 = Ty((a.Y0 + a.Y1) * 0.5f);
                int x2 = Tx((b.X0 + b.X1) * 0.5f);
                int y2 = Ty((b.Y0 + b.Y1) * 0.5f);
                sb.AppendLine($"<line x1=\"{x1}\" y1=\"{y1}\" x2=\"{x2}\" y2=\"{y2}\" stroke=\"#58a6ff\" stroke-width=\"2\" opacity=\"0.7\"/>");
            }

            for (int i = 0; i < rooms.Count; i++)
            {
                var rm = rooms[i];
                int x0 = Tx(rm.X0);
                int yTop = Ty(rm.Y1);
                int rw = Math.Max(12, (int)Math.Round((rm.X1 - rm.X0) * 6f));
                int rh = Math.Max(12, (int)Math.Round((rm.Y1 - rm.Y0) * 6f));
                bool isDock = rm.Markers.Contains("port.dock");
                string fill = isDock ? "#16354d" : "#131c29";
                string stroke = isDock ? "#58a6ff" : "#3fb950";
                sb.AppendLine($"<rect x=\"{x0}\" y=\"{yTop}\" width=\"{rw}\" height=\"{rh}\" rx=\"3\" fill=\"{fill}\" stroke=\"{stroke}\" stroke-width=\"1.5\"/>");
                sb.AppendLine($"<text x=\"{x0 + rw / 2}\" y=\"{yTop + rh / 2 - 2}\" text-anchor=\"middle\" fill=\"#e6edf3\" font-size=\"10\">{EscapeXml(rm.Name)}</text>");
                sb.AppendLine($"<text x=\"{x0 + rw / 2}\" y=\"{yTop + rh / 2 + 10}\" text-anchor=\"middle\" fill=\"#8b949e\" font-family=\"monospace\" font-size=\"8.5\">{(int)Math.Round(rm.X1 - rm.X0)}x{(int)Math.Round(rm.Y1 - rm.Y0)}m</text>");
            }
            sb.Append("</svg>");
            return sb.ToString();
        }

        private static string StripPackRoomRef(string raw, string packId)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string prefix = !string.IsNullOrEmpty(packId) ? packId + "." : string.Empty;
            if (!string.IsNullOrEmpty(prefix) && raw.StartsWith(prefix, StringComparison.Ordinal))
                return raw.Substring(prefix.Length);
            int idx = raw.LastIndexOf(".room.", StringComparison.Ordinal);
            return idx >= 0 ? raw.Substring(idx + 1) : raw;
        }

        /// <summary>`snapToGrid` of the web twin: a half rounds up.</summary>
        private static float SnapHalfUp(float v, float grid) => (float)(Math.Floor((double)v / grid + 0.5) * grid);

        private static string EscapeXml(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        private static float SnapAway(float v, float grid)
        {
            if (grid <= 0f) return (float)Math.Round(v, MidpointRounding.AwayFromZero);
            return (float)Math.Round(v / grid, MidpointRounding.AwayFromZero) * grid;
        }

        public sealed class StudioStationGeometryAuditOptions
        {
            public int MinRoomDimM = 6;
            public int GridSnapM = 1;
        }

        public sealed class StudioStationGeometryFinding
        {
            public string Code = string.Empty;
            public string Severity = "warn";
            public bool AutoFixable;
            public int DeckIndex;
            public string RoomId = string.Empty;
            public string OtherRoomId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioStationDeckGeometrySummary
        {
            public int DeckIndex;
            public string DeckName = string.Empty;
            public int RoomCount;
            public int TotalAreaM2;
            public int OverlapPairCount;
            public int BoundingWidthM;
            public int BoundingHeightM;
            public bool ConnectedToPrimary;
        }

        public sealed class StudioStationGeometryAuditReport
        {
            public string PackId = string.Empty;
            public int PrimaryDeckIndex;
            public int DeckCount;
            public int PopulatedDeckCount;
            public int RoomCount;
            public int TotalFloorAreaM2;
            public int OverlapPairCount;
            public int DegenerateRoomCount;
            public int OffGridRoomCount;
            public int CrossDeckExitCount;
            public int DisconnectedDeckCount;
            public int MisalignedShaftCount;
            public int EmptyDeckCount;
            public readonly List<StudioStationDeckGeometrySummary> Decks = new List<StudioStationDeckGeometrySummary>();
            public int ErrorCount;
            public int WarnCount;
            public int AutoFixableCount;
            public int GeometryScore = 100;
            public string Grade = "A";
            public bool Ready = true;
            public readonly List<StudioStationGeometryFinding> Findings = new List<StudioStationGeometryFinding>();
            public string Summary = string.Empty;
        }

        public sealed class StudioStationGeometryRepairResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int FixesApplied;
            public int RepairedRooms;
            public int PackedDecks;
            public int AddedLiftExits;
            public int AlignedShafts;
            public readonly List<string> Actions = new List<string>();
            public StudioStationGeometryAuditReport BeforeReport;
            public StudioStationGeometryAuditReport AfterReport;
        }

        private static (int minRoomDimM, int gridSnapM) ResolveGeometryOptions(StudioStationGeometryAuditOptions options)
        {
            int minDim = options != null ? Math.Max(2, Math.Min(20, options.MinRoomDimM)) : 6;
            int grid = options != null ? Math.Max(1, Math.Min(10, options.GridSnapM)) : 1;
            return (minDim, grid);
        }

        private static string GeoGradeFromScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        private static bool RectsOverlap2D(float ax0, float ay0, float ax1, float ay1, float bx0, float by0, float bx1, float by1, out int area)
        {
            float ovX = Math.Min(ax1, bx1) - Math.Max(ax0, bx0);
            float ovY = Math.Min(ay1, by1) - Math.Max(ay0, by0);
            if (ovX > 0.01f && ovY > 0.01f)
            {
                area = (int)Math.Round(ovX * ovY, MidpointRounding.AwayFromZero);
                return true;
            }
            area = 0;
            return false;
        }

        private static bool IsOffGrid(StationRoomInfo rm, int gridSnapM)
        {
            float[] vals = { rm.X0, rm.Y0, rm.X1, rm.Y1 };
            for (int i = 0; i < 4; i++)
            {
                if (Math.Abs(vals[i] - SnapAway(vals[i], gridSnapM)) > 0.01f) return true;
            }
            return false;
        }

        private static int ResolvePrimaryDeckIndex(StationBlueprint bp)
        {
            int? dockDeck = null;
            for (int i = 0; i < bp.Rooms.Count; i++)
            {
                if (bp.Rooms[i].Markers.Contains("port.dock"))
                {
                    if (!dockDeck.HasValue || bp.Rooms[i].FloorIndex < dockDeck.Value)
                        dockDeck = bp.Rooms[i].FloorIndex;
                }
            }
            if (dockDeck.HasValue) return dockDeck.Value;
            int? lowestPop = null;
            for (int i = 0; i < bp.Rooms.Count; i++)
            {
                if (!lowestPop.HasValue || bp.Rooms[i].FloorIndex < lowestPop.Value)
                    lowestPop = bp.Rooms[i].FloorIndex;
            }
            if (lowestPop.HasValue) return lowestPop.Value;
            return bp.Decks.Count > 0 ? bp.Decks[0].Index : 0;
        }

        public static StudioStationGeometryAuditReport AuditFloorplanGeometry(
            JsonNode doc,
            StudioStationGeometryAuditOptions options = null)
        {
            var opts = ResolveGeometryOptions(options);
            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            if (bp == null)
            {
                return new StudioStationGeometryAuditReport
                {
                    Summary = "Grade A (100%): 0 rooms / 0 decks | 0 overlaps, 0 isolated decks, 0 shaft drift (0e/0w)",
                };
            }

            int primaryDeck = ResolvePrimaryDeckIndex(bp);
            var roomById = new Dictionary<string, StationRoomInfo>(StringComparer.Ordinal);
            for (int i = 0; i < bp.Rooms.Count; i++) roomById[bp.Rooms[i].Id] = bp.Rooms[i];

            var deckAdj = new Dictionary<int, HashSet<int>>();
            var crossDeckPairs = new Dictionary<string, (StationRoomInfo a, StationRoomInfo b)>(StringComparer.Ordinal);
            var deckIndexSet = new HashSet<int>();
            var deckNameByIdx = new Dictionary<int, string>();
            for (int i = 0; i < bp.Decks.Count; i++)
            {
                deckIndexSet.Add(bp.Decks[i].Index);
                deckNameByIdx[bp.Decks[i].Index] = bp.Decks[i].Name;
                if (!deckAdj.ContainsKey(bp.Decks[i].Index)) deckAdj[bp.Decks[i].Index] = new HashSet<int>();
            }
            for (int i = 0; i < bp.Rooms.Count; i++)
            {
                int fl = bp.Rooms[i].FloorIndex;
                deckIndexSet.Add(fl);
                if (!deckAdj.ContainsKey(fl)) deckAdj[fl] = new HashSet<int>();
            }

            for (int i = 0; i < bp.Exits.Count; i++)
            {
                var ex = bp.Exits[i];
                string fId = StripPackRoomRef(ex.From, bp.PackId);
                string tId = StripPackRoomRef(ex.To, bp.PackId);
                if (!roomById.TryGetValue(fId, out var rA) || !roomById.TryGetValue(tId, out var rB)) continue;
                if (rA.FloorIndex == rB.FloorIndex) continue;
                deckAdj[rA.FloorIndex].Add(rB.FloorIndex);
                deckAdj[rB.FloorIndex].Add(rA.FloorIndex);
                string key = string.CompareOrdinal(rA.Id, rB.Id) <= 0 ? (rA.Id + "|" + rB.Id) : (rB.Id + "|" + rA.Id);
                if (!crossDeckPairs.ContainsKey(key))
                {
                    var lower = (rA.FloorIndex < rB.FloorIndex ||
                        (rA.FloorIndex == rB.FloorIndex && string.CompareOrdinal(rA.Id, rB.Id) <= 0)) ? rA : rB;
                    var upper = ReferenceEquals(lower, rA) ? rB : rA;
                    crossDeckPairs[key] = (lower, upper);
                }
            }

            var connectedDecks = new HashSet<int> { primaryDeck };
            var queue = new Queue<int>();
            queue.Enqueue(primaryDeck);
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                if (!deckAdj.TryGetValue(cur, out var nbrs)) continue;
                foreach (int nxt in nbrs)
                {
                    if (connectedDecks.Add(nxt)) queue.Enqueue(nxt);
                }
            }

            var report = new StudioStationGeometryAuditReport
            {
                PackId = bp.PackId,
                PrimaryDeckIndex = primaryDeck,
                RoomCount = bp.Rooms.Count,
            };

            var deckIndices = new List<int>(deckIndexSet);
            deckIndices.Sort();

            for (int di = 0; di < deckIndices.Count; di++)
            {
                int dIdx = deckIndices[di];
                var deckRooms = new List<StationRoomInfo>();
                for (int ri = 0; ri < bp.Rooms.Count; ri++)
                    if (bp.Rooms[ri].FloorIndex == dIdx) deckRooms.Add(bp.Rooms[ri]);
                deckRooms.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                string deckName = deckNameByIdx.TryGetValue(dIdx, out string dn) ? dn : $"Deck {dIdx}";
                bool connected = connectedDecks.Contains(dIdx);

                int deckArea = 0;
                int deckOverlaps = 0;
                float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;

                for (int ri = 0; ri < deckRooms.Count; ri++)
                {
                    var rm = deckRooms[ri];
                    float w = rm.X1 - rm.X0;
                    float h = rm.Y1 - rm.Y0;
                    int area = Math.Max(0, (int)Math.Round(w * h, MidpointRounding.AwayFromZero));
                    deckArea += area;
                    report.TotalFloorAreaM2 += area;
                    if (rm.X0 < minX) minX = rm.X0;
                    if (rm.Y0 < minY) minY = rm.Y0;
                    if (rm.X1 > maxX) maxX = rm.X1;
                    if (rm.Y1 > maxY) maxY = rm.Y1;

                    if (w < opts.minRoomDimM - 0.01f || h < opts.minRoomDimM - 0.01f)
                    {
                        report.DegenerateRoomCount++;
                        report.Findings.Add(new StudioStationGeometryFinding
                        {
                            Code = "DEGENERATE_ROOM_SIZE",
                            Severity = "error",
                            AutoFixable = true,
                            DeckIndex = dIdx,
                            RoomId = rm.Id,
                            OtherRoomId = string.Empty,
                            Message = $"Room '{rm.Id}' on Deck {dIdx} is too small ({(int)Math.Round(w, MidpointRounding.AwayFromZero)}x{(int)Math.Round(h, MidpointRounding.AwayFromZero)} m < {opts.minRoomDimM} m minimum).",
                        });
                    }
                    if (IsOffGrid(rm, opts.gridSnapM))
                    {
                        report.OffGridRoomCount++;
                        report.Findings.Add(new StudioStationGeometryFinding
                        {
                            Code = "OFF_GRID_COORDINATES",
                            Severity = "warn",
                            AutoFixable = true,
                            DeckIndex = dIdx,
                            RoomId = rm.Id,
                            OtherRoomId = string.Empty,
                            Message = $"Room '{rm.Id}' on Deck {dIdx} is not snapped to the {opts.gridSnapM} m architectural grid.",
                        });
                    }
                }

                for (int i = 0; i < deckRooms.Count; i++)
                {
                    for (int j = i + 1; j < deckRooms.Count; j++)
                    {
                        var a = deckRooms[i];
                        var b = deckRooms[j];
                        if (RectsOverlap2D(a.X0, a.Y0, a.X1, a.Y1, b.X0, b.Y0, b.X1, b.Y1, out int ovArea))
                        {
                            deckOverlaps++;
                            report.OverlapPairCount++;
                            report.Findings.Add(new StudioStationGeometryFinding
                            {
                                Code = "DECK_ROOM_OVERLAP",
                                Severity = "error",
                                AutoFixable = true,
                                DeckIndex = dIdx,
                                RoomId = a.Id,
                                OtherRoomId = b.Id,
                                Message = $"Rooms '{a.Id}' and '{b.Id}' overlap on Deck {dIdx} by {ovArea} m2.",
                            });
                        }
                    }
                }

                if (deckRooms.Count == 0)
                {
                    report.EmptyDeckCount++;
                    report.Findings.Add(new StudioStationGeometryFinding
                    {
                        Code = "EMPTY_DECK",
                        Severity = "warn",
                        AutoFixable = false,
                        DeckIndex = dIdx,
                        RoomId = string.Empty,
                        OtherRoomId = string.Empty,
                        Message = $"Deck {dIdx} ({deckName}) is declared with 0 rooms.",
                    });
                }
                else
                {
                    report.PopulatedDeckCount++;
                    if (!connected)
                    {
                        report.DisconnectedDeckCount++;
                        report.Findings.Add(new StudioStationGeometryFinding
                        {
                            Code = "DISCONNECTED_DECK",
                            Severity = "error",
                            AutoFixable = true,
                            DeckIndex = dIdx,
                            RoomId = deckRooms[0].Id,
                            OtherRoomId = string.Empty,
                            Message = $"Deck {dIdx} ({deckName}) has {deckRooms.Count} room(s) unreachable from primary Deck {primaryDeck}.",
                        });
                    }
                }

                report.Decks.Add(new StudioStationDeckGeometrySummary
                {
                    DeckIndex = dIdx,
                    DeckName = deckName,
                    RoomCount = deckRooms.Count,
                    TotalAreaM2 = deckArea,
                    OverlapPairCount = deckOverlaps,
                    BoundingWidthM = deckRooms.Count > 0 ? Math.Max(0, (int)Math.Round(maxX - minX, MidpointRounding.AwayFromZero)) : 0,
                    BoundingHeightM = deckRooms.Count > 0 ? Math.Max(0, (int)Math.Round(maxY - minY, MidpointRounding.AwayFromZero)) : 0,
                    ConnectedToPrimary = connected,
                });
            }

            report.DeckCount = report.Decks.Count;

            var sortedPairKeys = new List<string>(crossDeckPairs.Keys);
            sortedPairKeys.Sort(StringComparer.Ordinal);
            for (int pi = 0; pi < sortedPairKeys.Count; pi++)
            {
                var pair = crossDeckPairs[sortedPairKeys[pi]];
                report.CrossDeckExitCount++;
                if (!RectsOverlap2D(pair.a.X0, pair.a.Y0, pair.a.X1, pair.a.Y1, pair.b.X0, pair.b.Y0, pair.b.X1, pair.b.Y1, out _))
                {
                    report.MisalignedShaftCount++;
                    report.Findings.Add(new StudioStationGeometryFinding
                    {
                        Code = "MISALIGNED_VERTICAL_SHAFT",
                        Severity = "warn",
                        AutoFixable = true,
                        DeckIndex = pair.b.FloorIndex,
                        RoomId = pair.a.Id,
                        OtherRoomId = pair.b.Id,
                        Message = $"Vertical transit between '{pair.a.Id}' (D{pair.a.FloorIndex}) and '{pair.b.Id}' (D{pair.b.FloorIndex}) has non-overlapping footprints.",
                    });
                }
            }

            report.Findings.Sort((a, b) =>
            {
                int sa = a.Severity == "error" ? 0 : 1;
                int sb = b.Severity == "error" ? 0 : 1;
                if (sa != sb) return sa.CompareTo(sb);
                int cc = string.CompareOrdinal(a.Code, b.Code);
                if (cc != 0) return cc;
                if (a.DeckIndex != b.DeckIndex) return a.DeckIndex.CompareTo(b.DeckIndex);
                int rc = string.CompareOrdinal(a.RoomId, b.RoomId);
                if (rc != 0) return rc;
                return string.CompareOrdinal(a.OtherRoomId, b.OtherRoomId);
            });

            int penalty = 0;
            for (int i = 0; i < report.Findings.Count; i++)
            {
                var f = report.Findings[i];
                if (f.Severity == "error") report.ErrorCount++;
                else report.WarnCount++;
                if (f.AutoFixable) report.AutoFixableCount++;
                if (f.Code == "DECK_ROOM_OVERLAP") penalty += 18;
                else if (f.Code == "DEGENERATE_ROOM_SIZE") penalty += 18;
                else if (f.Code == "DISCONNECTED_DECK") penalty += 25;
                else if (f.Code == "MISALIGNED_VERTICAL_SHAFT") penalty += 10;
                else if (f.Code == "OFF_GRID_COORDINATES") penalty += 5;
                else if (f.Code == "EMPTY_DECK") penalty += 6;
            }

            report.GeometryScore = Math.Max(0, 100 - Math.Min(100, penalty));
            report.Grade = GeoGradeFromScore(report.GeometryScore);
            report.Ready = report.ErrorCount == 0;
            report.Summary = $"Grade {report.Grade} ({report.GeometryScore}%): {report.RoomCount} rooms / {report.DeckCount} decks | {report.OverlapPairCount} overlaps, {report.DisconnectedDeckCount} isolated decks, {report.MisalignedShaftCount} shaft drift ({report.ErrorCount}e/{report.WarnCount}w)";
            return report;
        }

        /// <summary>Rooms that stand outside their hull.</summary>
        private static int StrayRooms(JsonNode doc)
        {
            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            return bp == null ? 0 : bp.Atlas.Issues.FindAll(i => i.Code == "outside_hull").Count;
        }

        public static StudioStationGeometryRepairResult AutoPackAndRepairGeometry(
            JsonNode doc,
            StudioStationGeometryAuditOptions options = null)
        {
            var opts = ResolveGeometryOptions(options);
            var beforeReport = AuditFloorplanGeometry(doc, options);
            var res = new StudioStationGeometryRepairResult
            {
                Doc = doc,
                BeforeReport = beforeReport,
            };
            if (beforeReport.AutoFixableCount == 0)
            {
                res.AfterReport = beforeReport;
                return res;
            }

            var curDoc = doc;

            // Pass 1: Repair degenerate room sizes and off-grid coordinates
            var bp1 = TacSimStationLayoutModel.ParseBlueprint(curDoc);
            if (bp1 != null)
            {
                var sortedRooms = new List<StationRoomInfo>(bp1.Rooms);
                sortedRooms.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                int minDim = Math.Max(opts.minRoomDimM, opts.gridSnapM);
                for (int ri = 0; ri < sortedRooms.Count; ri++)
                {
                    var rm = sortedRooms[ri];
                    float rawW = rm.X1 - rm.X0;
                    float rawH = rm.Y1 - rm.Y0;
                    bool tooSmall = rawW < opts.minRoomDimM - 0.01f || rawH < opts.minRoomDimM - 0.01f;
                    bool offG = IsOffGrid(rm, opts.gridSnapM);
                    if (!tooSmall && !offG) continue;

                    float x0 = SnapAway(rm.X0, opts.gridSnapM);
                    float y0 = SnapAway(rm.Y0, opts.gridSnapM);
                    float w = Math.Max(minDim, SnapAway(Math.Max(rawW, minDim), opts.gridSnapM));
                    float h = Math.Max(minDim, SnapAway(Math.Max(rawH, minDim), opts.gridSnapM));
                    if (w < opts.minRoomDimM) w += opts.gridSnapM;
                    if (h < opts.minRoomDimM) h += opts.gridSnapM;
                    var candDoc = TacSimStationLayoutModel.UpdateRoomRect(curDoc, rm.Id, x0, y0, x0 + w, y0 + h, rm.FloorIndex);
                    if (StrayRooms(candDoc) > StrayRooms(curDoc)) continue;
                    curDoc = candDoc;
                    res.RepairedRooms++;
                    res.Actions.Add($"Normalized room '{rm.Id}' on Deck {rm.FloorIndex} to {(int)w}x{(int)h} m on {opts.gridSnapM} m grid.");
                }
            }

            // Pass 2: Auto-pack overlapping decks only
            var repP1 = AuditFloorplanGeometry(curDoc, options);
            for (int di = 0; di < repP1.Decks.Count; di++)
            {
                var d = repP1.Decks[di];
                if (d.OverlapPairCount <= 0) continue;
                var packed = AutoArrangeDeck(curDoc, d.DeckIndex, out int moved, out _, 0f, Math.Max(1, opts.gridSnapM));
                if (moved > 0)
                {
                    curDoc = packed;
                    res.PackedDecks++;
                    res.Actions.Add($"Auto-packed Deck {d.DeckIndex} ({moved} room(s) repositioned with zero overlaps).");
                }
            }

            // Pass 3: Connect isolated populated decks via bidirectional lift exits
            var repP2 = AuditFloorplanGeometry(curDoc, options);
            if (repP2.DisconnectedDeckCount > 0)
            {
                var bp3 = TacSimStationLayoutModel.ParseBlueprint(curDoc);
                if (bp3 != null)
                {
                    var degree = new Dictionary<string, int>(StringComparer.Ordinal);
                    for (int ei = 0; ei < bp3.Exits.Count; ei++)
                    {
                        string f = StripPackRoomRef(bp3.Exits[ei].From, bp3.PackId);
                        string t = StripPackRoomRef(bp3.Exits[ei].To, bp3.PackId);
                        degree[f] = degree.TryGetValue(f, out int df) ? df + 1 : 1;
                        degree[t] = degree.TryGetValue(t, out int dt) ? dt + 1 : 1;
                    }
                    StationRoomInfo PickHub(int deckIdx)
                    {
                        var list = new List<StationRoomInfo>();
                        for (int ri = 0; ri < bp3.Rooms.Count; ri++)
                            if (bp3.Rooms[ri].FloorIndex == deckIdx) list.Add(bp3.Rooms[ri]);
                        list.Sort((a, b) =>
                        {
                            int da = degree.TryGetValue(a.Id, out int va) ? va : 0;
                            int db = degree.TryGetValue(b.Id, out int vb) ? vb : 0;
                            return db != da ? db.CompareTo(da) : string.CompareOrdinal(a.Id, b.Id);
                        });
                        return list.Count > 0 ? list[0] : null;
                    }

                    var connectedSet = new List<int>();
                    var isolatedDecks = new List<int>();
                    for (int di = 0; di < repP2.Decks.Count; di++)
                    {
                        var d = repP2.Decks[di];
                        if (d.RoomCount <= 0) continue;
                        if (d.ConnectedToPrimary) connectedSet.Add(d.DeckIndex);
                        else isolatedDecks.Add(d.DeckIndex);
                    }
                    isolatedDecks.Sort();

                    for (int ii = 0; ii < isolatedDecks.Count; ii++)
                    {
                        int isoDeck = isolatedDecks[ii];
                        var targetRm = PickHub(isoDeck);
                        if (targetRm == null || connectedSet.Count == 0) continue;
                        connectedSet.Sort((a, b) =>
                        {
                            int da = Math.Abs(a - isoDeck);
                            int db = Math.Abs(b - isoDeck);
                            return da != db ? da.CompareTo(db) : a.CompareTo(b);
                        });
                        int anchorDeck = connectedSet[0];
                        var anchorRm = PickHub(anchorDeck);
                        if (anchorRm == null) continue;
                        bool goingUp = isoDeck > anchorDeck;
                        curDoc = TacSimStationLayoutModel.AddExit(
                            curDoc,
                            anchorRm.Id,
                            targetRm.Id,
                            out _,
                            mode: "ladder",
                            forwardName: goingUp ? "up" : "down",
                            reverseName: goingUp ? "down" : "up");
                        connectedSet.Add(isoDeck);
                        res.AddedLiftExits++;
                        res.Actions.Add($"Connected isolated Deck {isoDeck} via ladder between '{anchorRm.Id}' (D{anchorDeck}) and '{targetRm.Id}' (D{isoDeck}).");
                    }
                }
            }

            // Pass 4: Align misaligned vertical shafts without creating deck overlaps
            var shiftedDecks = new HashSet<int>();
            for (int attempt = 0; attempt < 16; attempt++)
            {
                var repCur = AuditFloorplanGeometry(curDoc, options);
                StudioStationGeometryFinding misFinding = null;
                for (int fi = 0; fi < repCur.Findings.Count; fi++)
                {
                    if (repCur.Findings[fi].Code == "MISALIGNED_VERTICAL_SHAFT")
                    {
                        misFinding = repCur.Findings[fi];
                        break;
                    }
                }
                if (misFinding == null) break;
                var bp4 = TacSimStationLayoutModel.ParseBlueprint(curDoc);
                if (bp4 == null) break;
                StationRoomInfo rA = null, rB = null;
                for (int ri = 0; ri < bp4.Rooms.Count; ri++)
                {
                    if (bp4.Rooms[ri].Id == misFinding.RoomId) rA = bp4.Rooms[ri];
                    if (bp4.Rooms[ri].Id == misFinding.OtherRoomId) rB = bp4.Rooms[ri];
                }
                if (rA == null || rB == null) break;

                var anchor = Math.Abs(rA.FloorIndex - repCur.PrimaryDeckIndex) <= Math.Abs(rB.FloorIndex - repCur.PrimaryDeckIndex) ? rA : rB;
                var mover = ReferenceEquals(anchor, rA) ? rB : rA;

                float mw = mover.X1 - mover.X0;
                float mh = mover.Y1 - mover.Y0;
                float ax0 = SnapAway(anchor.X0, opts.gridSnapM);
                float ay0 = SnapAway(anchor.Y0, opts.gridSnapM);

                var moverDeckRooms = new List<StationRoomInfo>();
                bool singleOverlaps = false;
                for (int ri = 0; ri < bp4.Rooms.Count; ri++)
                {
                    var r = bp4.Rooms[ri];
                    if (r.FloorIndex != mover.FloorIndex) continue;
                    moverDeckRooms.Add(r);
                    if (r.Id != mover.Id && RectsOverlap2D(ax0, ay0, ax0 + mw, ay0 + mh, r.X0, r.Y0, r.X1, r.Y1, out _))
                        singleOverlaps = true;
                }

                bool appliedShift = false;
                if (!singleOverlaps)
                {
                    var candDoc = TacSimStationLayoutModel.UpdateRoomRect(curDoc, mover.Id, ax0, ay0, ax0 + mw, ay0 + mh, mover.FloorIndex);
                    var candRep = AuditFloorplanGeometry(candDoc, options);
                    if (candRep.MisalignedShaftCount < repCur.MisalignedShaftCount &&
                        candRep.OverlapPairCount <= repCur.OverlapPairCount &&
                        StrayRooms(candDoc) <= StrayRooms(curDoc))
                    {
                        curDoc = candDoc;
                        res.AlignedShafts++;
                        appliedShift = true;
                        res.Actions.Add($"Aligned vertical shaft room '{mover.Id}' (D{mover.FloorIndex}) directly over '{anchor.Id}' (D{anchor.FloorIndex}).");
                    }
                }

                if (!appliedShift && !shiftedDecks.Contains(mover.FloorIndex))
                {
                    float dx = SnapAway(anchor.X0 - mover.X0, opts.gridSnapM);
                    float dy = SnapAway(anchor.Y0 - mover.Y0, opts.gridSnapM);
                    if (Math.Abs(dx) > 0.01f || Math.Abs(dy) > 0.01f)
                    {
                        var candDoc = curDoc;
                        for (int ri = 0; ri < moverDeckRooms.Count; ri++)
                        {
                            var dr = moverDeckRooms[ri];
                            candDoc = TacSimStationLayoutModel.UpdateRoomRect(
                                candDoc, dr.Id, dr.X0 + dx, dr.Y0 + dy, dr.X1 + dx, dr.Y1 + dy, dr.FloorIndex);
                        }
                        var candRep = AuditFloorplanGeometry(candDoc, options);
                        if (candRep.MisalignedShaftCount < repCur.MisalignedShaftCount &&
                            candRep.OverlapPairCount <= repCur.OverlapPairCount &&
                            StrayRooms(candDoc) <= StrayRooms(curDoc))
                        {
                            curDoc = candDoc;
                            shiftedDecks.Add(mover.FloorIndex);
                            res.AlignedShafts++;
                            appliedShift = true;
                            res.Actions.Add($"Translated Deck {mover.FloorIndex} rigidly by ({(int)dx}, {(int)dy}) m to align lift shaft with '{anchor.Id}'.");
                        }
                    }
                }

                if (!appliedShift) break;
            }

            res.FixesApplied = res.RepairedRooms + res.PackedDecks + res.AddedLiftExits + res.AlignedShafts;
            res.Changed = res.FixesApplied > 0;
            res.Doc = res.Changed ? curDoc : doc;
            res.AfterReport = AuditFloorplanGeometry(res.Doc, options);
            return res;
        }
    }
}
