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
                degree[e.From] = degree.TryGetValue(e.From, out int df) ? df + 1 : 1;
                degree[e.To] = degree.TryGetValue(e.To, out int dt) ? dt + 1 : 1;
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

            (string name, float dx, float dy, float w, float h)[] specs;
            (int a, int b)[] edges;
            int manifoldIdx = -1;

            if (kind == "dock_airlock")
            {
                specs = new[]
                {
                    ("Berth Gantry", 0f, 0f, 25f, 15f),
                    ("Pressure Lock", 30f, 0f, 20f, 15f),
                    ("Dockmaster Office", 30f, 20f, 20f, 15f),
                };
                edges = new[] { (0, 1), (1, 2) };
            }
            else if (kind == "repair_bay")
            {
                specs = new[]
                {
                    ("Maintenance Spine", 0f, 0f, 25f, 15f),
                    ("Drydock Fitting Bay", 30f, 0f, 30f, 20f),
                    ("Parts Crib", 0f, 20f, 25f, 15f),
                };
                edges = new[] { (0, 1), (0, 2) };
            }
            else
            {
                specs = new[]
                {
                    ("Concourse Arcade", 0f, 0f, 30f, 15f),
                    ("Exchange Floor", 35f, 0f, 25f, 20f),
                    ("Chandlery Counter", 0f, 20f, 25f, 15f),
                };
                edges = new[] { (0, 1), (0, 2) };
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
                    out string roomId);
                result.CreatedRoomIds.Add(roomId);
            }

            for (int i = 0; i < edges.Length; i++)
            {
                string a = result.CreatedRoomIds[edges[i].a];
                string b = result.CreatedRoomIds[edges[i].b];
                cur = TacSimStationLayoutModel.AddExit(cur, a, b, out _);
                cur = TacSimStationLayoutModel.AddExit(cur, b, a, out _);
                result.CreatedExitCount += 2;
            }

            if (!string.IsNullOrEmpty(anchorRoomId) && result.CreatedRoomIds.Count > 0)
            {
                bool hasAnchor = false;
                for (int i = 0; i < bp.Rooms.Count; i++)
                    if (string.Equals(bp.Rooms[i].Id, anchorRoomId, StringComparison.Ordinal)) hasAnchor = true;
                if (hasAnchor)
                {
                    cur = TacSimStationLayoutModel.AddExit(cur, anchorRoomId, result.CreatedRoomIds[0], out _);
                    cur = TacSimStationLayoutModel.AddExit(cur, result.CreatedRoomIds[0], anchorRoomId, out _);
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
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < bp.Rooms.Count; i++)
            {
                var r = bp.Rooms[i];
                if (r.FloorIndex != deckIndex) continue;
                rooms.Add(r);
                if (r.X0 < minX) minX = r.X0;
                if (r.Y0 < minY) minY = r.Y0;
                if (r.X1 > maxX) maxX = r.X1;
                if (r.Y1 > maxY) maxY = r.Y1;
            }
            if (rooms.Count == 0) { minX = 0; minY = 0; maxX = 100; maxY = 80; }
            minX -= 10f; minY -= 10f; maxX += 10f; maxY += 10f;
            int wPx = Math.Max(360, (int)Math.Round((maxX - minX) * 6f) + 40);
            int hPx = Math.Max(240, (int)Math.Round((maxY - minY) * 6f) + 66);

            var sb = new StringBuilder();
            sb.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {wPx} {hPx}\" width=\"{wPx}\" height=\"{hPx}\">");
            sb.AppendLine("<rect width=\"100%\" height=\"100%\" fill=\"#0b1018\"/>");
            sb.AppendLine($"<text x=\"16\" y=\"22\" fill=\"#e6edf3\" font-family=\"monospace\" font-size=\"13\">{EscapeXml(bp.Name)} - Deck {deckIndex} ({rooms.Count} rooms)</text>");
            for (int i = 0; i < rooms.Count; i++)
            {
                var rm = rooms[i];
                int x0 = (int)Math.Round((rm.X0 - minX) * 6f + 20f);
                int yTop = (int)Math.Round(hPx - 20f - (rm.Y1 - minY) * 6f);
                int rw = Math.Max(12, (int)Math.Round((rm.X1 - rm.X0) * 6f));
                int rh = Math.Max(12, (int)Math.Round((rm.Y1 - rm.Y0) * 6f));
                sb.AppendLine($"<rect x=\"{x0}\" y=\"{yTop}\" width=\"{rw}\" height=\"{rh}\" rx=\"3\" fill=\"#131c29\" stroke=\"#3fb950\" stroke-width=\"1.5\"/>");
                sb.AppendLine($"<text x=\"{x0 + rw / 2}\" y=\"{yTop + rh / 2}\" text-anchor=\"middle\" fill=\"#e6edf3\" font-size=\"10\">{EscapeXml(rm.Name)}</text>");
            }
            sb.Append("</svg>");
            return sb.ToString();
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
