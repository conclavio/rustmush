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
    }

    /// <summary>
    /// Pure C# parity Station Deck Auto-Layout (overlap elimination), Architectural Wing
    /// Stamp Templates, and Standalone Technical Floorplan SVG Exporter
    /// (mirrors `web/src/lib/content/station-autolayout.ts`).
    /// </summary>
    public static class TacSimStationAutoLayoutModel
    {
        public static JsonNode AutoArrangeDeck(
            JsonNode doc,
            int deckIndex,
            out int movedCount,
            float gapM = 5f,
            float gridSize = 5f,
            float maxRowWidthM = 110f)
        {
            movedCount = 0;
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

            JsonNode nextDoc = doc;
            float cursorX = 0f;
            float cursorY = 0f;
            float rowHeight = 0f;

            for (int i = 0; i < deckRooms.Count; i++)
            {
                var rm = deckRooms[i];
                float w = Math.Max(10f, (float)Math.Round(rm.X1 - rm.X0));
                float h = Math.Max(10f, (float)Math.Round(rm.Y1 - rm.Y0));
                if (cursorX > 0f && cursorX + w > maxRowWidthM)
                {
                    cursorX = 0f;
                    cursorY = Snap(cursorY + rowHeight + gapM, gridSize);
                    rowHeight = 0f;
                }
                float x0 = Snap(cursorX, gridSize);
                float y0 = Snap(cursorY, gridSize);
                if (Math.Abs(x0 - rm.X0) > 0.01f || Math.Abs(y0 - rm.Y0) > 0.01f ||
                    Math.Abs((x0 + w) - rm.X1) > 0.01f || Math.Abs((y0 + h) - rm.Y1) > 0.01f)
                {
                    movedCount++;
                    nextDoc = TacSimStationLayoutModel.UpdateRoomRect(nextDoc, rm.Id, x0, y0, x0 + w, y0 + h, deckIndex);
                }
                cursorX = x0 + w + gapM;
                if (h > rowHeight) rowHeight = h;
            }
            return nextDoc;
        }

        public static StudioWingStampResult StampWingTemplate(
            JsonNode doc,
            int deckIndex,
            string kind = "market_wing",
            string anchorRoomId = "")
        {
            var result = new StudioWingStampResult { Doc = doc };
            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            if (bp == null) return result;

            float originX = 0f;
            float originY = 0f;
            bool anyOnDeck = false;
            float maxX = float.MinValue;
            float minY = float.MaxValue;
            for (int i = 0; i < bp.Rooms.Count; i++)
            {
                var r = bp.Rooms[i];
                if (r.FloorIndex != deckIndex) continue;
                anyOnDeck = true;
                if (r.X1 > maxX) maxX = r.X1;
                if (r.Y0 < minY) minY = r.Y0;
            }
            if (anyOnDeck)
            {
                originX = Snap(maxX + 10f, 5f);
                originY = Snap(minY, 5f);
            }

            (string name, string shortDesc, string desc, float dx, float dy, float w, float h, string access, string marker, (string k, string v)[] details)[] specs;
            (int a, int b, string fwd, string rev)[] edges;
            int manifoldIdx = -1;

            if (kind == "dock_airlock")
            {
                specs = new[]
                {
                    ("Berth Gantry", "Pressurized docking umbilical gallery.", "Heavy mooring clamps and yellow safety rails frame the primary docking collar.", 0f, 0f, 25f, 15f, "public", "port.dock",
                        new[] { ("clamps", "Hydraulic mooring jaws scarred by repeated freighter berthings."), ("collar", "A ribbed pressure sleeve bolted to the outer station flange.") }),
                    ("Pressure Lock", "Dual-bulkhead airlock vestibule.", "Green pressure gauges and steel deck grates separate the gantry from the concourse.", 30f, 0f, 20f, 15f, "public", string.Empty,
                        new[] { ("gauges", "Matched barometric dials steadied at 101 kPa."), ("grates", "Perforated alloy grating set over drainage channels.") }),
                    ("Dockmaster Office", "Berth clearance and manifest desk.", "Glass-fronted dispatch consoles track inbound clearances and tug assignments.", 30f, 20f, 20f, 15f, "staff", string.Empty,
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
                    ("Drydock Fitting Bay", "Armor plate and thruster workbay.", "Welding gantries surround a recessed chassis cradle with overhead crane tracks.", 30f, 0f, 30f, 20f, "public", string.Empty,
                        new[] { ("cradle", "Heavy hydraulic jacks scored by tracked and legged hulls."), ("crane", "An overhead bridge trolley parked above the main service pit.") }),
                    ("Parts Crib", "Spares and actuator storeroom.", "Labeled steel bins hold spare servo linkages, seals, and diagnostic harnesses.", 0f, 20f, 25f, 15f, "public", string.Empty,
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
                    ("Crew Cabins", "Compact shift-berth sleeping bay.", "Stacked bunk alcoves and bolted kit lockers serve off-watch crews between runs.", 30f, 0f, 25f, 15f, "public", string.Empty,
                        new[] { ("bunks", "Curtained sleeping berths with individual reading lamps."), ("lockers", "Stamped aluminum footlockers anchored to the deck frame.") }),
                    ("Galley Mess", "Communal dining and hot-brew hall.", "Bolted alloy tables and a steam-vented serving counter anchor the off-duty lounge.", 0f, 20f, 25f, 15f, "public", string.Empty,
                        new[] { ("counter", "A stainless serving line smelling of roasted grain tea and broth."), ("tables", "Magnetic tray strips inlaid along narrow bolted mess tables.") }),
                };
                edges = new[] { (0, 1, "cabins", "corridor"), (0, 2, "galley", "corridor") };
            }
            else
            {
                specs = new[]
                {
                    ("Concourse Arcade", "Main public trade promenade.", "Overhead price tickers and cargo lockers flank the bustling station promenade.", 0f, 0f, 30f, 15f, "public", string.Empty,
                        new[] { ("tickers", "Amber LED strips scrolling spot commodity lots along the lintel."), ("lockers", "Numbered freight parcel lockers fitted with brass seal plates.") }),
                    ("Exchange Floor", "Commodity clearing and quote hall.", "Illuminated quote boards display spot lots for water, ore, and manufactured stock.", 35f, 0f, 25f, 20f, "public", string.Empty,
                        new[] { ("boards", "Columnar freight ledgers listing bid and ask lots per tonne."), ("desks", "Bolted factor counters equipped with receipt printers.") }),
                    ("Chandlery Counter", "Provisions and ship stores counter.", "Reinforced glass counters showcase vacuum seals, rations, and deck consumables.", 0f, 20f, 25f, 15f, "public", string.Empty,
                        new[] { ("counters", "Scratch-proof display cases holding suit patches and filter cartridges."), ("shelves", "Wire racks stocked with dehydrated rations and coolant jugs.") }),
                };
                edges = new[] { (0, 1, "exchange", "arcade"), (0, 2, "chandlery", "arcade") };
                manifoldIdx = 1;
            }

            JsonNode cur = doc;
            for (int i = 0; i < specs.Length; i++)
            {
                var s = specs[i];
                cur = TacSimStationLayoutModel.AddRoom(
                    cur,
                    s.name,
                    deckIndex,
                    originX + s.dx,
                    originY + s.dy,
                    originX + s.dx + s.w,
                    originY + s.dy + s.h,
                    out string roomId,
                    "indoor",
                    s.access);
                cur = TacSimStationLayoutModel.UpdateRoomMeta(cur, roomId, s.name, s.shortDesc, s.desc);
                if (!string.IsNullOrEmpty(s.marker))
                    cur = TacSimStationLayoutModel.ToggleRoomMarker(cur, roomId, s.marker);
                if (s.details != null && s.details.Length > 0 && cur["entries"][roomId]["def"].IsObject)
                {
                    var det = JsonNode.NewObject();
                    for (int d = 0; d < s.details.Length; d++)
                        det[s.details[d].k] = JsonNode.FromString(s.details[d].v);
                    cur["entries"][roomId]["def"]["details"] = det;
                }
                result.CreatedRoomIds.Add(roomId);
            }

            for (int i = 0; i < edges.Length; i++)
            {
                string a = result.CreatedRoomIds[edges[i].a];
                string b = result.CreatedRoomIds[edges[i].b];
                cur = TacSimStationLayoutModel.AddExit(cur, a, b, out _, forwardName: edges[i].fwd);
                cur = TacSimStationLayoutModel.AddExit(cur, b, a, out _, forwardName: edges[i].rev);
                result.CreatedExitCount += 2;
            }

            if (!string.IsNullOrEmpty(anchorRoomId) && result.CreatedRoomIds.Count > 0)
            {
                bool hasAnchor = false;
                for (int i = 0; i < bp.Rooms.Count; i++)
                    if (string.Equals(bp.Rooms[i].Id, anchorRoomId, StringComparison.Ordinal)) hasAnchor = true;
                if (hasAnchor)
                {
                    string wingLabel = kind == "dock_airlock" ? "gantry" : kind == "repair_bay" ? "maintenance" : kind == "hab_quarters" ? "quarters" : "arcade";
                    cur = TacSimStationLayoutModel.AddExit(cur, anchorRoomId, result.CreatedRoomIds[0], out _, forwardName: wingLabel);
                    cur = TacSimStationLayoutModel.AddExit(cur, result.CreatedRoomIds[0], anchorRoomId, out _, forwardName: "main");
                    result.CreatedExitCount += 2;
                }
            }

            if (manifoldIdx >= 0 && manifoldIdx < result.CreatedRoomIds.Count)
            {
                cur = TacSimStationLayoutModel.AddStorefrontItem(
                    cur,
                    "Exchange Cargo Manifold",
                    "Metered freight manifold linking station storage to the trade counter.",
                    result.CreatedRoomIds[manifoldIdx],
                    out string mfId);
                result.CreatedManifoldId = mfId;
            }

            result.Doc = cur;
            return result;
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

        private static float Snap(float v, float grid)
        {
            if (grid <= 0f) return (float)Math.Round(v);
            return (float)Math.Round(v / grid) * grid;
        }

        private static string EscapeXml(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }
    }
}
