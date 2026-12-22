// Pure DOM-free Station Layout, NPC, and Storefront blueprint model & geometry
// validator for the Unity Content Studio (parity with web station-layout-editor.ts).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StationDeckInfo
    {
        public string StructureId = string.Empty;
        public int Index;
        public string Name = "Deck";
        public float ZOffsetM;
        public float HeightM = 4.5f;
    }

    public sealed class StationRoomInfo
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string ShortDesc = string.Empty;
        public string Desc = string.Empty;
        public string Kind = "indoor";
        public string Access = string.Empty;
        public string Site = string.Empty;
        public string StructureId = string.Empty;
        public int FloorIndex;
        public bool HasSurface;
        public bool HasRect;
        public float X0, Y0, X1, Y1;
        public readonly List<string> Markers = new List<string>();
        public readonly Dictionary<string, string> Details = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public sealed class StationExitInfo
    {
        public string Id = string.Empty;
        public string From = string.Empty;
        public string To = string.Empty;
        public string Lock = string.Empty;
        public string PortalMode = "door";
        public float? DzM;
        public bool HasPortalAt;
        public int? DistanceM;
        public string Visibility = string.Empty;
        public readonly List<string> Names = new List<string>();
    }

    public sealed class StationFeatureInfo
    {
        public string Id = string.Empty;
        public string FeatureKind = "wall";
        public string Room = string.Empty;
        public int FloorIndex;
        public bool BlocksMovement;
        public bool BlocksSight;
        public readonly List<(float x, float y)> Polyline = new List<(float x, float y)>();
    }

    public sealed class StationItemInfo
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Desc = string.Empty;
        public string Room = string.Empty;
    }

    public sealed class StationValidationIssue
    {
        public bool IsError;
        public string Code = string.Empty;
        public string Message = string.Empty;
        public string FocusId = string.Empty;
    }

    public sealed class StationBlueprint
    {
        public string PackId = string.Empty;
        public string Name = string.Empty;
        public string Region = string.Empty;
        public string Setting = "station";
        public string SiteKind = string.Empty;
        public string Category = "station";
        public string PrimaryStructureId = string.Empty;
        public string PrimarySiteId = string.Empty;
        public int CrossPackExitCount;
        public float MinX, MinY, MaxX, MaxY;
        public readonly List<StationDeckInfo> Decks = new List<StationDeckInfo>();
        public readonly List<StationRoomInfo> Rooms = new List<StationRoomInfo>();
        public readonly List<StationExitInfo> Exits = new List<StationExitInfo>();
        public readonly List<StationFeatureInfo> Features = new List<StationFeatureInfo>();
        public readonly List<StationItemInfo> Items = new List<StationItemInfo>();
        /// <summary>What the atlas validator would refuse, and the limits the deck tools keep to.</summary>
        public StationAtlasFacts Atlas = new StationAtlasFacts();
    }

    public static class TacSimStationLayoutModel
    {
        public static bool IsCrossPackRoomRef(string roomRef, string currentPackId)
        {
            string trimmed = (roomRef ?? string.Empty).Trim();
            if (!trimmed.StartsWith("neighborhood.", StringComparison.Ordinal)) return false;
            if (!string.IsNullOrEmpty(currentPackId) &&
                trimmed.StartsWith(currentPackId + ".", StringComparison.Ordinal))
            {
                return false;
            }
            return trimmed.Contains(".room.");
        }
        public static float SnapToGrid(float value, float gridSize)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
            if (float.IsNaN(gridSize) || float.IsInfinity(gridSize) || gridSize <= 0f)
                return (float)Math.Round(value, 1, MidpointRounding.AwayFromZero);
            return (float)(Math.Round(value / gridSize, MidpointRounding.AwayFromZero) * gridSize);
        }

        private static string StripLeadingRoomPrefix(string raw)
        {
            string s = (raw ?? string.Empty).Trim();
            return s.StartsWith("room.", StringComparison.Ordinal) ? s.Substring(5) : s;
        }

        public static string SlugifyToken(string raw, string fallback = "entry")
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            var sb = new StringBuilder();
            bool prevUnderscore = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = char.ToLowerInvariant(raw[i]);
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                    prevUnderscore = false;
                }
                else if (sb.Length > 0 && !prevUnderscore)
                {
                    sb.Append('_');
                    prevUnderscore = true;
                }
            }
            string s = sb.ToString().Trim('_');
            return s.Length > 0 ? s : fallback;
        }

        public static string CastPackIdForStation(string stationPackId)
        {
            if (string.IsNullOrEmpty(stationPackId)) return "tacsim.cast.station";
            const string prefix = "neighborhood.";
            string slug = stationPackId.StartsWith(prefix, StringComparison.Ordinal)
                ? stationPackId.Substring(prefix.Length)
                : stationPackId;
            return "tacsim.cast." + slug;
        }

        public static StationBlueprint ParseBlueprint(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return null;
            var entries = doc["entries"].AsObject();
            if (entries == null) return null;

            var bp = new StationBlueprint
            {
                PackId = doc["manifest"].Str("id", "neighborhood.custom"),
                Atlas = TacSimStationAtlasRules.Facts(doc),
            };

            if (entries.TryGetValue("neighborhood", out JsonNode nbEntry) && nbEntry.IsObject)
            {
                var nbDef = nbEntry["def"];
                bp.Name = nbDef.Str("name", bp.PackId);
                bp.Region = nbDef.Str("region", string.Empty);
                bp.Setting = nbDef.Str("setting", "station");
            }
            else
            {
                bp.Name = bp.PackId;
            }

            foreach (var kv in entries)
            {
                if (!kv.Value.IsObject) continue;
                string kind = kv.Value.Str("kind", string.Empty);
                var def = kv.Value["def"];
                if (!def.IsObject) continue;

                if (kind == "site")
                {
                    if (string.IsNullOrEmpty(bp.PrimarySiteId))
                        bp.PrimarySiteId = kv.Key;
                    string sk = def.Str("site_kind", string.Empty);
                    if (!string.IsNullOrEmpty(sk) &&
                        (string.IsNullOrEmpty(bp.SiteKind) || sk == "relay_compound"))
                    {
                        bp.SiteKind = sk;
                    }
                }
                else if (kind == "structure")
                {
                    if (string.IsNullOrEmpty(bp.PrimaryStructureId))
                        bp.PrimaryStructureId = kv.Key;
                    var floors = def["floors"].AsArray();
                    if (floors != null)
                    {
                        for (int i = 0; i < floors.Count; i++)
                        {
                            var fl = floors[i];
                            if (!fl.IsObject) continue;
                            int idx = fl.Int("index", 0);
                            bp.Decks.Add(new StationDeckInfo
                            {
                                StructureId = kv.Key,
                                Index = idx,
                                Name = fl.Str("name", "Deck " + idx.ToString(CultureInfo.InvariantCulture)),
                                ZOffsetM = fl.Float("z_offset_m", 0f),
                                HeightM = fl.Float("height_m", 4.5f),
                            });
                        }
                    }
                }
                else if (kind == "room")
                {
                    var room = new StationRoomInfo
                    {
                        Id = kv.Key,
                        Name = def.Str("name", kv.Key),
                        ShortDesc = def.Str("short_desc", string.Empty),
                        Desc = def.Str("desc", string.Empty),
                        Kind = def.Str("kind", "indoor"),
                        Access = def.Str("access", string.Empty),
                        Site = def.Str("site", string.Empty),
                    };

                    var floorArr = def["surface"]["floor"].AsArray();
                    bool isGroundSurface = def["surface"].Kind == JsonKind.String &&
                        string.Equals(def["surface"].AsString(string.Empty), "ground", StringComparison.Ordinal);
                    room.HasSurface = isGroundSurface || (floorArr != null && floorArr.Count >= 2);
                    if (!def.ContainsKey("kind") && isGroundSurface)
                        room.Kind = "outdoor";
                    if (floorArr != null && floorArr.Count >= 2)
                    {
                        room.StructureId = floorArr[0].AsString(string.Empty);
                        room.FloorIndex = floorArr[1].AsInt(0);
                    }

                    var rectArr = def["footprint"]["rect"].AsArray();
                    if (rectArr != null && rectArr.Count == 2)
                    {
                        var p0 = rectArr[0].AsArray();
                        var p1 = rectArr[1].AsArray();
                        if (p0 != null && p0.Count >= 2 && p1 != null && p1.Count >= 2)
                        {
                            room.X0 = p0[0].AsFloat(0f);
                            room.Y0 = p0[1].AsFloat(0f);
                            room.X1 = p1[0].AsFloat(20f);
                            room.Y1 = p1[1].AsFloat(20f);
                            room.HasRect = true;
                        }
                    }

                    ContentStudioCatalog.ReadStringList(def["markers"], room.Markers);
                    var detailsObj = def["details"].AsObject();
                    if (detailsObj != null)
                    {
                        foreach (var dk in detailsObj)
                        {
                            string s = dk.Value.AsString();
                            if (s != null) room.Details[dk.Key] = s;
                        }
                    }
                    bp.Rooms.Add(room);
                }
                else if (kind == "exit")
                {
                    var portal = def["portal"];
                    var ex = new StationExitInfo
                    {
                        Id = kv.Key,
                        From = def.Str("from", string.Empty),
                        To = def.Str("to", string.Empty),
                        Lock = def.Str("lock", string.Empty),
                        PortalMode = portal.IsObject ? portal.Str("mode", "door") : "door",
                        DzM = portal.IsObject &&
                              portal.ContainsKey("dz_m") &&
                              (portal["dz_m"].Kind == JsonKind.Int || portal["dz_m"].Kind == JsonKind.Float)
                            ? (float?)portal.Float("dz_m", 0f)
                            : null,
                        HasPortalAt = portal.IsObject && portal.ContainsKey("at") && !portal["at"].IsNull,
                        DistanceM = portal.IsObject &&
                                    portal.ContainsKey("distance_m") &&
                                    (portal["distance_m"].Kind == JsonKind.Int || portal["distance_m"].Kind == JsonKind.Float)
                            ? (int?)portal.Int("distance_m", 0)
                            : null,
                        Visibility = portal.IsObject ? portal.Str("visibility", string.Empty) : string.Empty,
                    };
                    ContentStudioCatalog.ReadStringList(def["names"], ex.Names);
                    bp.Exits.Add(ex);
                }
                else if (kind == "feature")
                {
                    var floorArr = def["surface"]["floor"].AsArray();
                    var blocks = def["blocks"];
                    var feat = new StationFeatureInfo
                    {
                        Id = kv.Key,
                        FeatureKind = def.Str("feature_kind", "wall"),
                        Room = def.Str("room", string.Empty),
                        FloorIndex = floorArr != null && floorArr.Count >= 2 ? floorArr[1].AsInt(0) : 0,
                        BlocksMovement = blocks.IsObject && blocks.Bool("movement", false),
                        BlocksSight = blocks.IsObject && blocks.Bool("sight", false),
                    };
                    var poly = def["polyline"].AsArray();
                    if (poly != null)
                    {
                        for (int i = 0; i < poly.Count; i++)
                        {
                            var pt = poly[i].AsArray();
                            if (pt != null && pt.Count >= 2)
                                feat.Polyline.Add((pt[0].AsFloat(0f), pt[1].AsFloat(0f)));
                        }
                    }
                    bp.Features.Add(feat);
                }
                else if (kind == "item")
                {
                    bp.Items.Add(new StationItemInfo
                    {
                        Id = kv.Key,
                        Name = def.Str("name", kv.Key),
                        Desc = def.Str("desc", string.Empty),
                        Room = def.Str("room", string.Empty),
                    });
                }
            }

            bp.Decks.Sort((a, b) => a.Index.CompareTo(b.Index));
            bp.Rooms.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.Ordinal));
            bp.Exits.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.Ordinal));
            bp.Features.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.Ordinal));
            bp.Items.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.Ordinal));

            int fallbackIdx = 0;
            for (int i = 0; i < bp.Rooms.Count; i++)
            {
                var r = bp.Rooms[i];
                if (!r.HasRect)
                {
                    int col = fallbackIdx % 3;
                    int row = fallbackIdx / 3;
                    r.X0 = 100f + col * 35f;
                    r.Y0 = 100f + row * 30f;
                    r.X1 = r.X0 + 30f;
                    r.Y1 = r.Y0 + 25f;
                    fallbackIdx++;
                }
            }

            if (bp.Decks.Count == 0)
            {
                var floorSet = new SortedSet<int>();
                for (int i = 0; i < bp.Rooms.Count; i++) floorSet.Add(bp.Rooms[i].FloorIndex);
                if (floorSet.Count == 0) floorSet.Add(0);
                foreach (int fl in floorSet)
                {
                    bp.Decks.Add(new StationDeckInfo
                    {
                        StructureId = bp.PrimaryStructureId,
                        Index = fl,
                        Name = fl == 0 ? "Surface / Deck 0" : "Deck " + fl.ToString(CultureInfo.InvariantCulture),
                        ZOffsetM = fl * 5f,
                        HeightM = 4.5f,
                    });
                }
            }

            float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            for (int i = 0; i < bp.Rooms.Count; i++)
            {
                var r = bp.Rooms[i];
                minX = Math.Min(minX, Math.Min(r.X0, r.X1));
                minY = Math.Min(minY, Math.Min(r.Y0, r.Y1));
                maxX = Math.Max(maxX, Math.Max(r.X0, r.X1));
                maxY = Math.Max(maxY, Math.Max(r.Y0, r.Y1));
            }
            for (int i = 0; i < bp.Features.Count; i++)
            {
                var pts = bp.Features[i].Polyline;
                for (int p = 0; p < pts.Count; p++)
                {
                    minX = Math.Min(minX, pts[p].x);
                    minY = Math.Min(minY, pts[p].y);
                    maxX = Math.Max(maxX, pts[p].x);
                    maxY = Math.Max(maxY, pts[p].y);
                }
            }
            if (float.IsInfinity(minX))
            {
                minX = 90f; minY = 90f; maxX = 220f; maxY = 200f;
            }
            bp.Category = string.Equals(bp.SiteKind, "relay_compound", StringComparison.Ordinal)
                ? "relay_compound"
                : (string.Equals(bp.Setting, "surface", StringComparison.Ordinal) ? "surface_site" : "station");
            int crossPackCount = 0;
            for (int i = 0; i < bp.Exits.Count; i++)
            {
                if (IsCrossPackRoomRef(bp.Exits[i].From, bp.PackId) ||
                    IsCrossPackRoomRef(bp.Exits[i].To, bp.PackId))
                {
                    crossPackCount++;
                }
            }
            bp.CrossPackExitCount = crossPackCount;

            bp.MinX = minX - 10f;
            bp.MinY = minY - 10f;
            bp.MaxX = maxX + 10f;
            bp.MaxY = maxY + 10f;
            return bp;
        }

        public const int MaxAtlasNameBytes = 128;
        public const int MaxAtlasShortDescBytes = 256;
        public const int MaxAtlasTextBytes = 8192;

        private static bool IsValidAtlasRoomKind(string kind) =>
            string.Equals(kind, "indoor", StringComparison.Ordinal) ||
            string.Equals(kind, "outdoor", StringComparison.Ordinal) ||
            string.Equals(kind, "circulation", StringComparison.Ordinal);

        private static bool IsValidAtlasRoomAccess(string access) =>
            string.IsNullOrEmpty(access) ||
            string.Equals(access, "public", StringComparison.Ordinal) ||
            string.Equals(access, "restricted", StringComparison.Ordinal);

        public static bool RectsShareEdge(float ax0, float ay0, float ax1, float ay1, float bx0, float by0, float bx1, float by1)
        {
            const float eps = 0.01f;
            bool verticalTouch =
                (Math.Abs(ax1 - bx0) <= eps || Math.Abs(bx1 - ax0) <= eps) &&
                Math.Min(ay1, by1) - Math.Max(ay0, by0) > eps;
            bool horizontalTouch =
                (Math.Abs(ay1 - by0) <= eps || Math.Abs(by1 - ay0) <= eps) &&
                Math.Min(ax1, bx1) - Math.Max(ax0, bx0) > eps;
            return verticalTouch || horizontalTouch;
        }

        public static double RectEdgeDistanceM(float ax0, float ay0, float ax1, float ay1, float bx0, float by0, float bx1, float by1)
        {
            double dx = Math.Max(0.0, Math.Max(ax0 - bx1, bx0 - ax1));
            double dy = Math.Max(0.0, Math.Max(ay0 - by1, by0 - ay1));
            return Math.Sqrt(dx * dx + dy * dy);
        }

        public static bool SameSurface(StationRoomInfo a, StationRoomInfo b) =>
            string.Equals(a.StructureId, b.StructureId, StringComparison.Ordinal) && a.FloorIndex == b.FloorIndex;

        /// <summary>A coordinate of the blueprint as the pack writes it: floats carry a tail.</summary>
        private static double M(float v) => Math.Round((double)v, 2);

        private static double Round1(double v) => Math.Round(v, 1, MidpointRounding.AwayFromZero);

        private static double Round2(double v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

        private static StationRoomInfo FindRoom(StationBlueprint bp, string id) =>
            bp?.Rooms.Find(r => string.Equals(r.Id, id, StringComparison.Ordinal));

        private static int Utf8ByteCount(string s) =>
            string.IsNullOrEmpty(s) ? 0 : System.Text.Encoding.UTF8.GetByteCount(s);

        public static List<StationValidationIssue> Validate(StationBlueprint bp)
        {
            var issues = new List<StationValidationIssue>();
            if (bp == null) return issues;
            issues.AddRange(bp.Atlas.Issues);

            var roomById = new Dictionary<string, StationRoomInfo>(StringComparer.Ordinal);
            for (int i = 0; i < bp.Rooms.Count; i++)
            {
                var r = bp.Rooms[i];
                roomById[r.Id] = r;
                if (r.X1 <= r.X0 || r.Y1 <= r.Y0)
                {
                    issues.Add(new StationValidationIssue
                    {
                        IsError = true,
                        Code = "degenerate_rect",
                        Message = $"Room {r.Id} has non-positive footprint dimensions.",
                        FocusId = r.Id,
                    });
                }
                if (!IsValidAtlasRoomKind(r.Kind))
                {
                    issues.Add(new StationValidationIssue
                    {
                        IsError = true,
                        Code = "invalid_room_kind",
                        Message = $"Room {r.Id} has invalid kind \"{r.Kind}\" (allowed: indoor, outdoor, circulation).",
                        FocusId = r.Id,
                    });
                }
                if (!IsValidAtlasRoomAccess(r.Access))
                {
                    issues.Add(new StationValidationIssue
                    {
                        IsError = true,
                        Code = "invalid_room_access",
                        Message = $"Room {r.Id} has invalid access \"{r.Access}\" (allowed: public, restricted).",
                        FocusId = r.Id,
                    });
                }
                if (!r.HasSurface)
                {
                    issues.Add(new StationValidationIssue
                    {
                        IsError = true,
                        Code = "missing_room_surface",
                        Message = $"Room {r.Id} is missing required surface (\"ground\" or floor).",
                        FocusId = r.Id,
                    });
                }
                if (Utf8ByteCount(r.Name) > MaxAtlasNameBytes)
                {
                    issues.Add(new StationValidationIssue
                    {
                        IsError = true,
                        Code = "room_name_too_long",
                        Message = $"Room {r.Id} name exceeds mush-atlas limit ({MaxAtlasNameBytes} bytes).",
                        FocusId = r.Id,
                    });
                }
                if (Utf8ByteCount(r.ShortDesc) > MaxAtlasShortDescBytes)
                {
                    issues.Add(new StationValidationIssue
                    {
                        IsError = true,
                        Code = "short_desc_too_long",
                        Message = $"Room {r.Id} short_desc exceeds mush-atlas limit ({MaxAtlasShortDescBytes} bytes).",
                        FocusId = r.Id,
                    });
                }
                if (Utf8ByteCount(r.Desc) > MaxAtlasTextBytes)
                {
                    issues.Add(new StationValidationIssue
                    {
                        IsError = true,
                        Code = "desc_too_long",
                        Message = $"Room {r.Id} desc exceeds mush-atlas limit ({MaxAtlasTextBytes} bytes).",
                        FocusId = r.Id,
                    });
                }
                var seenMarkers = new HashSet<string>(StringComparer.Ordinal);
                for (int m = 0; m < r.Markers.Count; m++)
                {
                    string marker = r.Markers[m];
                    if (!string.Equals(marker, "port.dock", StringComparison.Ordinal))
                    {
                        issues.Add(new StationValidationIssue
                        {
                            IsError = true,
                            Code = "invalid_room_marker",
                            Message = $"Room {r.Id} declares unknown marker \"{marker}\" (allowed: port.dock).",
                            FocusId = r.Id,
                        });
                    }
                    else if (!seenMarkers.Add(marker))
                    {
                        issues.Add(new StationValidationIssue
                        {
                            IsError = true,
                            Code = "duplicate_room_marker",
                            Message = $"Room {r.Id} lists marker \"{marker}\" more than once.",
                            FocusId = r.Id,
                        });
                    }
                }
            }

            // Same-deck overlap detection (shared walls where overlap == 0 are allowed)
            for (int i = 0; i < bp.Rooms.Count; i++)
            {
                var a = bp.Rooms[i];
                if (!a.HasRect) continue;
                for (int j = i + 1; j < bp.Rooms.Count; j++)
                {
                    var b = bp.Rooms[j];
                    if (!b.HasRect || !SameSurface(a, b)) continue;
                    float ox = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0);
                    float oy = Math.Min(a.Y1, b.Y1) - Math.Max(a.Y0, b.Y0);
                    if (ox > 0.01f && oy > 0.01f)
                    {
                        // The atlas refuses two rooms that share a cell; a thinner lap is a drafting slip.
                        bool refused = bp.Atlas.RoomRings.TryGetValue(a.Id, out var ringA) &&
                            bp.Atlas.RoomRings.TryGetValue(b.Id, out var ringB) &&
                            TacSimStationAtlasRules.RingsOverlap(ringA, ringB, bp.Atlas.ResolutionCm);
                        issues.Add(new StationValidationIssue
                        {
                            IsError = refused,
                            Code = "room_overlap",
                            Message = $"Deck {a.FloorIndex}: {a.Name} overlaps {b.Name} ({ox:0.#}m x {oy:0.#}m).",
                            FocusId = a.Id,
                        });
                    }
                }
            }

            // Exit endpoints & undirected BFS connectivity
            var adj = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < bp.Rooms.Count; i++)
                adj[bp.Rooms[i].Id] = new HashSet<string>(StringComparer.Ordinal);

            string limboTarget = null;
            for (int i = 0; i < bp.Exits.Count; i++)
            {
                var ex = bp.Exits[i];
                bool hasName = false;
                for (int ni = 0; ni < ex.Names.Count; ni++)
                {
                    if (!string.IsNullOrWhiteSpace(ex.Names[ni])) { hasName = true; break; }
                }
                if (!hasName || ex.Names.Count > 2)
                {
                    issues.Add(new StationValidationIssue
                    {
                        IsError = true,
                        Code = "empty_exit_names",
                        Message = $"Exit {ex.Id} must declare 1 or 2 exit names (found {ex.Names.Count}).",
                        FocusId = ex.Id,
                    });
                }
                if (string.Equals(ex.From, "limbo", StringComparison.Ordinal))
                {
                    if (!roomById.ContainsKey(ex.To))
                    {
                        issues.Add(new StationValidationIssue
                        {
                            IsError = true,
                            Code = "dangling_exit",
                            Message = $"Limbo exit {ex.Id} targets missing room {ex.To}.",
                            FocusId = ex.Id,
                        });
                    }
                    else
                    {
                        limboTarget = ex.To;
                    }
                    continue;
                }
                if (string.Equals(ex.From, ex.To, StringComparison.Ordinal))
                {
                    issues.Add(new StationValidationIssue
                    {
                        IsError = true,
                        Code = "self_loop_exit",
                        Message = $"Exit {ex.Id} loops room {ex.From} back to itself.",
                        FocusId = ex.Id,
                    });
                    continue;
                }
                bool hasFrom = roomById.ContainsKey(ex.From);
                bool hasTo = roomById.ContainsKey(ex.To);
                bool fromCross = !hasFrom && IsCrossPackRoomRef(ex.From, bp.PackId);
                bool toCross = !hasTo && IsCrossPackRoomRef(ex.To, bp.PackId);
                if (fromCross && hasTo)
                {
                    if (string.IsNullOrEmpty(limboTarget)) limboTarget = ex.To;
                    continue;
                }
                if (toCross && hasFrom)
                {
                    if (string.IsNullOrEmpty(limboTarget)) limboTarget = ex.From;
                    continue;
                }
                if (!hasFrom || !hasTo)
                {
                    issues.Add(new StationValidationIssue
                    {
                        IsError = true,
                        Code = "dangling_exit",
                        Message = $"Exit {ex.Id} links {ex.From} -> {ex.To} with missing room.",
                        FocusId = ex.Id,
                    });
                    continue;
                }
                var rA = roomById[ex.From];
                var rB = roomById[ex.To];
                if (!ex.HasPortalAt)
                {
                    if (!SameSurface(rA, rB))
                    {
                        issues.Add(new StationValidationIssue
                        {
                            IsError = true,
                            Code = "cross_deck_missing_portal_at",
                            Message = $"Cross-surface exit {ex.Id} ({ex.From} -> {ex.To}) must specify portal.at.",
                            FocusId = ex.Id,
                        });
                    }
                    else if (rA.HasRect && rB.HasRect &&
                        !RectsShareEdge(rA.X0, rA.Y0, rA.X1, rA.Y1, rB.X0, rB.Y0, rB.X1, rB.Y1) &&
                        !ex.DistanceM.HasValue)
                    {
                        issues.Add(new StationValidationIssue
                        {
                            IsError = true,
                            Code = "non_touching_missing_portal_distance",
                            Message = $"Exit {ex.Id} joins non-touching rooms {ex.From} and {ex.To} without portal.distance_m or portal.at.",
                            FocusId = ex.Id,
                        });
                    }
                }
                adj[ex.From].Add(ex.To);
                adj[ex.To].Add(ex.From);
            }

            if (bp.Rooms.Count > 1)
            {
                string start = null;
                for (int i = 0; i < bp.Rooms.Count; i++)
                {
                    if (bp.Rooms[i].Markers.Contains("port.dock"))
                    {
                        start = bp.Rooms[i].Id;
                        break;
                    }
                }
                if (string.IsNullOrEmpty(start))
                    start = !string.IsNullOrEmpty(limboTarget) ? limboTarget : bp.Rooms[0].Id;

                var visited = new HashSet<string>(StringComparer.Ordinal) { start };
                var queue = new Queue<string>();
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    string cur = queue.Dequeue();
                    foreach (string nxt in adj[cur])
                    {
                        if (visited.Add(nxt))
                            queue.Enqueue(nxt);
                    }
                }
                for (int i = 0; i < bp.Rooms.Count; i++)
                {
                    if (!visited.Contains(bp.Rooms[i].Id))
                    {
                        issues.Add(new StationValidationIssue
                        {
                            IsError = false,
                            Code = "unreachable_room",
                            Message = $"Room {bp.Rooms[i].Name} ({bp.Rooms[i].Id}) is unreachable from {start}.",
                            FocusId = bp.Rooms[i].Id,
                        });
                    }
                }
            }

            // Storefront item room references
            for (int i = 0; i < bp.Items.Count; i++)
            {
                var item = bp.Items[i];
                if (!roomById.ContainsKey(item.Room))
                {
                    issues.Add(new StationValidationIssue
                    {
                        IsError = true,
                        Code = "dangling_item_room",
                        Message = $"Storefront manifold {item.Id} points to missing room {item.Room}.",
                        FocusId = item.Id,
                    });
                }
            }

            return issues;
        }

        public static JsonNode AddDeck(JsonNode doc, string name, float heightM = 4.5f)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!next["entries"].IsObject) next["entries"] = JsonNode.NewObject();
            var entries = next["entries"];

            JsonNode structEntry = null;
            foreach (var kv in entries.AsObject())
            {
                if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "structure")
                {
                    structEntry = kv.Value;
                    break;
                }
            }
            if (structEntry == null)
            {
                string slug = SlugifyToken(next["manifest"].Str("id", "station"), "station");
                var bp = ParseBlueprint(doc);
                JsonNode defaultFp = entries["neighborhood"].IsObject && entries["neighborhood"]["def"]["footprint"].IsArray && entries["neighborhood"]["def"]["footprint"].Count >= 3
                    ? entries["neighborhood"]["def"]["footprint"].Clone()
                    : BuildDefaultPolygonNode(100.0, 100.0, 210.0, 190.0);

                string siteId = bp != null ? bp.PrimarySiteId : string.Empty;
                JsonNode siteFp = defaultFp;
                if (!string.IsNullOrEmpty(siteId) && entries[siteId].IsObject && entries[siteId]["def"]["footprint"].IsArray && entries[siteId]["def"]["footprint"].Count >= 3)
                {
                    siteFp = entries[siteId]["def"]["footprint"].Clone();
                }
                else if (string.IsNullOrEmpty(siteId))
                {
                    siteId = "site." + slug;
                    var siteEntry = JsonNode.NewObject();
                    siteEntry["kind"] = JsonNode.FromString("site");
                    var siteDef = JsonNode.NewObject();
                    siteDef["name"] = JsonNode.FromString(bp != null && !string.IsNullOrEmpty(bp.Name) ? bp.Name : slug);
                    siteDef["site_kind"] = JsonNode.FromString("site.transit");
                    siteDef["footprint"] = siteFp.Clone();
                    siteEntry["def"] = siteDef;
                    entries[siteId] = siteEntry;
                }

                structEntry = JsonNode.NewObject();
                structEntry["kind"] = JsonNode.FromString("structure");
                var sDef = JsonNode.NewObject();
                sDef["site"] = JsonNode.FromString(siteId);
                sDef["footprint"] = siteFp.Clone();
                var initFloors = JsonNode.NewArray();
                var fl0 = JsonNode.NewObject();
                fl0["index"] = JsonNode.FromLong(0);
                fl0["name"] = JsonNode.FromString("Deck 0");
                fl0["height_m"] = JsonNode.FromDouble(4.5);
                fl0["z_offset_m"] = JsonNode.FromDouble(0.0);
                initFloors.Add(fl0);
                sDef["floors"] = initFloors;
                structEntry["def"] = sDef;
                entries["structure." + slug] = structEntry;
            }

            if (!structEntry["def"].IsObject) structEntry["def"] = JsonNode.NewObject();
            if (!structEntry["def"]["floors"].IsArray) structEntry["def"]["floors"] = JsonNode.NewArray();
            var floors = structEntry["def"]["floors"];
            int maxIdx = -1;
            double topZ = 0.0;
            for (int i = 0; i < floors.Count; i++)
            {
                int idx = floors[i].Int("index", 0);
                if (idx > maxIdx) maxIdx = idx;
                double zt = floors[i].Double("z_offset_m", 0.0) + floors[i].Double("height_m", 4.5);
                if (zt > topZ) topZ = zt;
            }

            var flNew = JsonNode.NewObject();
            flNew["index"] = JsonNode.FromLong(maxIdx + 1);
            flNew["name"] = JsonNode.FromString(string.IsNullOrWhiteSpace(name) ? "Deck " + (maxIdx + 1) : name.Trim());
            float safeHeight = !float.IsNaN(heightM) && !float.IsInfinity(heightM) && heightM > 0f ? heightM : 4.5f;
            flNew["height_m"] = JsonNode.FromDouble(safeHeight);
            flNew["z_offset_m"] = JsonNode.FromDouble(Math.Round(topZ, 1, MidpointRounding.AwayFromZero));
            floors.Add(flNew);
            return next;
        }

        public static JsonNode RenameDeck(JsonNode doc, int deckIndex, string newName)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(newName)) return doc;
            string trimmed = newName.Trim();
            var next = doc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject) return doc;
            bool changed = false;
            foreach (var kv in entries.AsObject())
            {
                if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "structure") continue;
                var floors = kv.Value["def"]["floors"];
                if (!floors.IsArray) break;
                for (int i = 0; i < floors.Count; i++)
                {
                    if (floors[i].IsObject && floors[i].Int("index", -999) == deckIndex)
                    {
                        floors[i]["name"] = JsonNode.FromString(trimmed);
                        changed = true;
                    }
                }
                break;
            }
            return changed ? next : doc;
        }

        public static JsonNode RemoveDeck(JsonNode doc, int deckIndex, out string error)
        {
            error = string.Empty;
            var bp = ParseBlueprint(doc);
            if (bp == null)
            {
                error = "Invalid station document.";
                return doc;
            }
            if (bp.Decks.Count <= 1)
            {
                error = "At least one deck is required on a station.";
                return doc;
            }
            int roomsOnDeck = 0;
            for (int i = 0; i < bp.Rooms.Count; i++)
                if (bp.Rooms[i].FloorIndex == deckIndex) roomsOnDeck++;
            if (roomsOnDeck > 0)
            {
                error = $"Deck {deckIndex} still contains {roomsOnDeck} room(s); move or remove them first.";
                return doc;
            }
            int featsOnDeck = 0;
            for (int i = 0; i < bp.Features.Count; i++)
                if (bp.Features[i].FloorIndex == deckIndex) featsOnDeck++;
            if (featsOnDeck > 0)
            {
                error = $"Deck {deckIndex} still contains {featsOnDeck} feature(s); remove them first.";
                return doc;
            }
            var next = doc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject)
            {
                error = "Missing entries table.";
                return doc;
            }
            foreach (var kv in entries.AsObject())
            {
                if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "structure") continue;
                var floors = kv.Value["def"]["floors"];
                if (!floors.IsArray) break;
                var kept = JsonNode.NewArray();
                bool removed = false;
                for (int i = 0; i < floors.Count; i++)
                {
                    if (floors[i].IsObject && floors[i].Int("index", -999) == deckIndex)
                    {
                        removed = true;
                        continue;
                    }
                    kept.Add(floors[i].Clone());
                }
                if (removed)
                {
                    kv.Value["def"]["floors"] = kept;
                    return next;
                }
                break;
            }
            error = $"Deck {deckIndex} was not found.";
            return doc;
        }

        /// <summary>
        /// The place nearest to `near` where a block of `w` by `h` meters stands on a deck: inside the
        /// neighborhood, site and structure, and clear of every other room there. False when there is none.
        /// </summary>
        public static bool FindSpot(
            JsonNode doc, StationBlueprint bp, string structureId, int floorIndex,
            double w, double h, double nearX, double nearY, out double spotX, out double spotY)
        {
            spotX = spotY = 0;
            var hull = TacSimStationAtlasRules.HullRings(doc, bp.PrimarySiteId, structureId);
            var others = new List<(double x0, double y0, double x1, double y1)>();
            // Rooms drawn as a polygon or an anchor have a ring but no rectangle.
            var shapes = new List<List<AtlasPoint>>();
            foreach (var r in bp.Rooms)
            {
                if (!string.Equals(r.StructureId, structureId, StringComparison.Ordinal) || r.FloorIndex != floorIndex) continue;
                if (r.HasRect) others.Add((M(r.X0), M(r.Y0), M(r.X1), M(r.Y1)));
                else if (bp.Atlas.RoomRings.TryGetValue(r.Id, out var ring)) shapes.Add(ring);
            }
            bool Free(double x, double y)
            {
                var block = TacSimStationAtlasRules.RectRing(x, y, x + w, y + h);
                return block != null &&
                    hull.TrueForAll(outer => TacSimStationAtlasRules.RingInside(outer, block)) &&
                    !shapes.Exists(ring => TacSimStationAtlasRules.RingsOverlap(ring, block, bp.Atlas.ResolutionCm)) &&
                    !others.Exists(r =>
                        Math.Min(x + w, r.x1) - Math.Max(x, r.x0) > 0.01 &&
                        Math.Min(y + h, r.y1) - Math.Max(y, r.y0) > 0.01);
            }
            // A nearest place always touches a wall, a neighbor or the 5 m grid.
            HashSet<double> Stops(bool alongX, double len)
            {
                double near = alongX ? nearX : nearY;
                var at = new HashSet<double> { near };
                foreach (var r in others)
                {
                    at.Add(Round2((alongX ? r.x0 : r.y0) - len));
                    at.Add(alongX ? r.x1 : r.y1);
                }
                double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
                foreach (var ring in hull)
                {
                    foreach (var p in ring)
                    {
                        double wall = (alongX ? p.X : p.Y) / 100;
                        lo = Math.Min(lo, wall);
                        hi = Math.Max(hi, wall);
                        at.Add(wall);
                        at.Add(Round2(wall - len));
                    }
                }
                if (hull.Count == 0)
                {
                    lo = Math.Min(near, alongX ? bp.MinX : bp.MinY);
                    hi = Math.Max(near, alongX ? bp.MaxX : bp.MaxY) + len;
                }
                for (double g = Math.Ceiling(lo / 5) * 5; g <= hi; g += 5) at.Add(g);
                return at;
            }
            bool found = false;
            double bestGap = double.PositiveInfinity;
            var ys = Stops(false, h);
            foreach (double x in Stops(true, w))
            {
                foreach (double y in ys)
                {
                    double gap = Math.Sqrt((x - nearX) * (x - nearX) + (y - nearY) * (y - nearY));
                    bool nearer = gap < bestGap ||
                        (gap == bestGap && found && (y < spotY || (y == spotY && x < spotX)));
                    if (!nearer || !Free(x, y)) continue;
                    found = true;
                    bestGap = gap;
                    spotX = x;
                    spotY = y;
                }
            }
            return found;
        }

        /// <summary>Why `added` more rooms break the pack's room budget, or an empty string when they fit.</summary>
        public static string RoomBudgetProblem(StationBlueprint bp, int added) =>
            bp.Atlas.MaxRooms.HasValue && bp.Rooms.Count + added > bp.Atlas.MaxRooms.Value
                ? $"The station has {bp.Rooms.Count} rooms and its budget allows {bp.Atlas.MaxRooms.Value}. Raise room_budget.maximum first."
                : string.Empty;

        /// <summary>
        /// Copy a room into the nearest free place on its deck. With no free place, or no room left in the
        /// budget, nothing changes and `error` says why.
        /// </summary>
        public static JsonNode DuplicateRoom(JsonNode doc, string sourceRoomId, out string createdRoomId, out string error)
        {
            error = string.Empty;
            createdRoomId = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(sourceRoomId)) return doc;
            var next = doc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject || !entries.ContainsKey(sourceRoomId)) return doc;
            var srcEntry = entries[sourceRoomId];
            if (!srcEntry.IsObject || srcEntry.Str("kind", string.Empty) != "room" || !srcEntry["def"].IsObject)
                return doc;

            var bp = ParseBlueprint(doc);
            var srcRoom = FindRoom(bp, sourceRoomId);
            if (bp != null) error = RoomBudgetProblem(bp, 1);
            if (error.Length > 0) return doc;

            string baseId = sourceRoomId + "_copy";
            string roomId = baseId;
            int suffix = 2;
            while (entries.ContainsKey(roomId))
            {
                roomId = baseId + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }

            var clonedDef = srcEntry["def"].Clone();
            string origName = clonedDef.Str("name", sourceRoomId);
            clonedDef["name"] = JsonNode.FromString(origName + " (Copy)");

            if (clonedDef["markers"].IsArray)
            {
                var keptMarkers = JsonNode.NewArray();
                var mArr = clonedDef["markers"].AsArray();
                for (int i = 0; i < mArr.Count; i++)
                {
                    string m = mArr[i].AsString(string.Empty);
                    if (!string.Equals(m, "port.dock", StringComparison.Ordinal))
                        keptMarkers.Add(JsonNode.FromString(m));
                }
                if (keptMarkers.Count > 0) clonedDef["markers"] = keptMarkers;
                else clonedDef.RemoveKey("markers");
            }

            if (srcRoom != null)
            {
                double w = Math.Max(5, Round2(M(srcRoom.X1) - M(srcRoom.X0)));
                double h = Math.Max(5, Round2(M(srcRoom.Y1) - M(srcRoom.Y0)));
                if (!FindSpot(doc, bp, srcRoom.StructureId, srcRoom.FloorIndex, w, h, Round2(M(srcRoom.X1) + 5), M(srcRoom.Y0), out double x, out double y))
                {
                    error = $"Deck {srcRoom.FloorIndex} has no free {Round1(w).ToString(CultureInfo.InvariantCulture)} by {Round1(h).ToString(CultureInfo.InvariantCulture)} m inside the hull.";
                    return doc;
                }
                clonedDef["footprint"] = BuildRectNode(x, y, x + w, y + h);
            }

            var newEntry = JsonNode.NewObject();
            newEntry["kind"] = JsonNode.FromString("room");
            newEntry["def"] = clonedDef;
            entries[roomId] = newEntry;
            createdRoomId = roomId;
            return next;
        }

        public static JsonNode AddRoom(
            JsonNode doc,
            string name,
            int floorIndex,
            float x0,
            float y0,
            float x1,
            float y1,
            out string createdRoomId,
            string kind = "indoor",
            string access = "")
        {
            createdRoomId = string.Empty;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!next["entries"].IsObject) next["entries"] = JsonNode.NewObject();
            var entries = next["entries"];
            var bp = ParseBlueprint(doc);

            string baseId = "room." + SlugifyToken(name, "chamber");
            string roomId = baseId;
            int suffix = 2;
            while (entries.ContainsKey(roomId))
            {
                roomId = baseId + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }
            createdRoomId = roomId;

            bool hasStructure = bp != null && !string.IsNullOrEmpty(bp.PrimaryStructureId);
            string rawKind = string.IsNullOrWhiteSpace(kind) ? (hasStructure ? "indoor" : "outdoor") : kind.Trim();
            string resolvedKind = IsValidAtlasRoomKind(rawKind) ? rawKind : (hasStructure ? "indoor" : "outdoor");
            string rawAccess = string.IsNullOrWhiteSpace(access) ? string.Empty : access.Trim();
            string resolvedAccess = string.Equals(rawAccess, "staff", StringComparison.Ordinal)
                ? "restricted"
                : (IsValidAtlasRoomAccess(rawAccess) ? rawAccess : string.Empty);

            var def = JsonNode.NewObject();
            def["name"] = JsonNode.FromString(string.IsNullOrWhiteSpace(name) ? "New Compartment" : name.Trim());
            def["short_desc"] = JsonNode.FromString("A newly commissioned station compartment.");
            def["desc"] = JsonNode.FromString("Clean deck plates run between service panels and bright wayfinding strips.");
            def["kind"] = JsonNode.FromString(resolvedKind);
            if (!string.IsNullOrEmpty(resolvedAccess))
                def["access"] = JsonNode.FromString(resolvedAccess);
            if (bp != null && !string.IsNullOrEmpty(bp.PrimarySiteId))
                def["site"] = JsonNode.FromString(bp.PrimarySiteId);
            if (hasStructure)
            {
                var surface = JsonNode.NewObject();
                var fl = JsonNode.NewArray();
                fl.Add(JsonNode.FromString(bp.PrimaryStructureId));
                fl.Add(JsonNode.FromLong(floorIndex));
                surface["floor"] = fl;
                def["surface"] = surface;
            }
            else
            {
                def["surface"] = JsonNode.FromString("ground");
            }
            float rx0 = Math.Min(x0, x1);
            float ry0 = Math.Min(y0, y1);
            float rx1 = Math.Max(rx0 + 2f, Math.Max(x0, x1));
            float ry1 = Math.Max(ry0 + 2f, Math.Max(y0, y1));
            def["footprint"] = BuildRectNode(rx0, ry0, rx1, ry1);
            def["details"] = JsonNode.NewObject();

            var entry = JsonNode.NewObject();
            entry["kind"] = JsonNode.FromString("room");
            entry["def"] = def;
            entries[roomId] = entry;
            return next;
        }

        /// <summary>
        /// Bring the exits of a room that moved up to date: where the way between two decks stands and how
        /// far it climbs, and how far apart two rooms of one deck are. An exit whose rooms touched before
        /// and still touch keeps what its author wrote.
        /// </summary>
        private static void RefreshMovedExits(JsonNode next, StationBlueprint before, string roomId)
        {
            var after = ParseBlueprint(next);
            var oldRoom = FindRoom(before, roomId);
            var newRoom = FindRoom(after, roomId);
            if (after == null || oldRoom == null || newRoom == null) return;
            foreach (var ex in before.Exits)
            {
                string from = TacSimStationAtlasRules.LocalEntryRef(ex.From, before.PackId);
                string to = TacSimStationAtlasRules.LocalEntryRef(ex.To, before.PackId);
                bool leaves = string.Equals(from, roomId, StringComparison.Ordinal);
                if (!leaves && !string.Equals(to, roomId, StringComparison.Ordinal)) continue;
                var def = next["entries"][ex.Id]["def"];
                if (!def.IsObject) continue;
                var portal = def["portal"].IsObject ? def["portal"] : JsonNode.NewObject();
                var other = FindRoom(after, leaves ? to : from);
                if (other == null)
                {
                    // The far end is in another pack: carry this room's end of the way along with the room.
                    var at = portal["at"];
                    if (!at.IsArray) continue;
                    double[] by =
                    {
                        M(newRoom.X0) - M(oldRoom.X0),
                        M(newRoom.Y0) - M(oldRoom.Y0),
                        DeckZ(after, newRoom) - DeckZ(before, oldRoom),
                    };
                    if (at[0].IsArray)
                    {
                        var ends = JsonNode.NewArray();
                        for (int i = 0; i < at.Count; i++) ends.Add(i == (leaves ? 0 : 1) ? Shift(at[i], by) : at[i]);
                        portal["at"] = ends;
                    }
                    else
                    {
                        portal["at"] = Shift(at, by);
                    }
                    continue;
                }
                bool wasSame = SameSurface(oldRoom, other);
                if (!SameSurface(newRoom, other))
                {
                    double climb = SetCrossDeckPortal(portal, after, leaves ? newRoom : other, leaves ? other : newRoom);
                    if (wasSame)
                    {
                        portal.RemoveKey("distance_m");
                        portal["mode"] = JsonNode.FromString(ClimbMode(climb));
                    }
                }
                else
                {
                    if (!oldRoom.HasRect || !newRoom.HasRect || !other.HasRect) continue;
                    if (!wasSame)
                    {
                        portal.RemoveKey("dz_m");
                        portal["mode"] = JsonNode.FromString("door");
                    }
                    portal.RemoveKey("at");
                    if (!RectsShareEdge(newRoom.X0, newRoom.Y0, newRoom.X1, newRoom.Y1, other.X0, other.Y0, other.X1, other.Y1))
                    {
                        double gap = RectEdgeDistanceM(newRoom.X0, newRoom.Y0, newRoom.X1, newRoom.Y1, other.X0, other.Y0, other.X1, other.Y1);
                        portal["distance_m"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Round(gap, MidpointRounding.AwayFromZero)));
                    }
                    else if (!wasSame ||
                        !RectsShareEdge(oldRoom.X0, oldRoom.Y0, oldRoom.X1, oldRoom.Y1, other.X0, other.Y0, other.X1, other.Y1))
                    {
                        portal.RemoveKey("distance_m");
                    }
                }
                def["portal"] = portal;
            }
        }

        /// <summary>A point of the pack, moved. Axes past the end of `by` stay.</summary>
        private static JsonNode Shift(JsonNode point, double[] by)
        {
            if (!point.IsArray) return point;
            var moved = JsonNode.NewArray();
            for (int i = 0; i < point.Count; i++)
                moved.Add(JsonNode.FromDouble(Round2(point[i].AsDouble() + (i < by.Length ? by[i] : 0))));
            return moved;
        }

        /// <summary>A stair for a climb of 4 m or more, a ladder for less.</summary>
        private static string ClimbMode(double dzM) => Math.Abs(dzM) >= 4 ? "stair" : "ladder";

        private static double DeckZ(StationBlueprint bp, StationRoomInfo r)
        {
            var deck = bp.Decks.Find(d => d.Index == r.FloorIndex && string.Equals(d.StructureId, r.StructureId, StringComparison.Ordinal))
                ?? bp.Decks.Find(d => d.Index == r.FloorIndex);
            return deck != null ? M(deck.ZOffsetM) : 0;
        }

        /// <summary>
        /// Write `at` and `dz_m` of a way between two decks: over the ground the two rooms share, if any.
        /// Returns the climb.
        /// </summary>
        private static double SetCrossDeckPortal(JsonNode portal, StationBlueprint bp, StationRoomInfo from, StationRoomInfo to)
        {
            double Mid(double a0, double a1, double b0, double b1)
            {
                double lo = Math.Max(a0, b0);
                double hi = Math.Min(a1, b1);
                return Round1(hi > lo ? (lo + hi) / 2 : (a0 + a1 + b0 + b1) / 4);
            }
            double x = Mid(M(from.X0), M(from.X1), M(to.X0), M(to.X1));
            double y = Mid(M(from.Y0), M(from.Y1), M(to.Y0), M(to.Y1));
            double zFrom = Round1(DeckZ(bp, from));
            double zTo = Round1(DeckZ(bp, to));
            double climb = Round1(DeckZ(bp, to) - DeckZ(bp, from));
            var at = JsonNode.NewArray();
            foreach (double z in new[] { zFrom, zTo })
            {
                var p = JsonNode.NewArray();
                p.Add(JsonNode.FromDouble(x));
                p.Add(JsonNode.FromDouble(y));
                p.Add(JsonNode.FromDouble(z));
                at.Add(p);
            }
            portal["dz_m"] = JsonNode.FromDouble(climb);
            portal["at"] = at;
            return climb;
        }

        /// <summary>
        /// Move or resize a room. The features that name it move with it, and its exits are brought up to
        /// date.
        /// </summary>
        public static JsonNode UpdateRoomRect(JsonNode doc, string roomId, float x0, float y0, float x1, float y1, int? floorIndex = null)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(roomId)) return doc;
            var next = doc.Clone();
            var def = next["entries"][roomId]["def"];
            if (!def.IsObject) return doc;

            float rx0 = Math.Min(x0, x1);
            float ry0 = Math.Min(y0, y1);
            float rx1 = Math.Max(rx0 + 2f, Math.Max(x0, x1));
            float ry1 = Math.Max(ry0 + 2f, Math.Max(y0, y1));
            def["footprint"] = BuildRectNode(rx0, ry0, rx1, ry1);
            var before = ParseBlueprint(doc);

            if (floorIndex.HasValue)
            {
                string structId = def["surface"]["floor"].IsArray && def["surface"]["floor"].Count >= 1
                    ? def["surface"]["floor"][0].AsString(string.Empty)
                    : (before != null ? before.PrimaryStructureId : string.Empty);
                if (!string.IsNullOrEmpty(structId))
                {
                    var surface = JsonNode.NewObject();
                    var fl = JsonNode.NewArray();
                    fl.Add(JsonNode.FromString(structId));
                    fl.Add(JsonNode.FromLong(floorIndex.Value));
                    surface["floor"] = fl;
                    def["surface"] = surface;
                }
            }

            var old = FindRoom(before, roomId);
            if (old == null) return next;
            // A drag of one wall is a resize: what stands in the room stays where it is.
            double[] by = { M(rx0) - M(old.X0), M(ry0) - M(old.Y0) };
            bool moved = old.HasRect &&
                Round2(M(rx1) - M(old.X1)) == Round2(by[0]) &&
                Round2(M(ry1) - M(old.Y1)) == Round2(by[1]);
            foreach (var f in before.Features)
            {
                if (TacSimStationAtlasRules.LocalEntryRef(f.Room, before.PackId) != roomId) continue;
                var fd = next["entries"][f.Id]["def"];
                fd["surface"] = def.ContainsKey("surface") ? def["surface"].Clone() : JsonNode.FromString("ground");
                if (!moved) continue;
                if (fd["point"].IsArray) fd["point"] = Shift(fd["point"], by);
                foreach (string shape in new[] { "polyline", "polygon" })
                {
                    if (!fd[shape].IsArray) continue;
                    var points = JsonNode.NewArray();
                    foreach (var p in fd[shape].AsArray()) points.Add(Shift(p, by));
                    fd[shape] = points;
                }
            }
            RefreshMovedExits(next, before, roomId);
            return next;
        }

        public static JsonNode UpdateRoomMeta(JsonNode doc, string roomId, string name, string shortDesc, string desc)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(roomId)) return doc;
            var next = doc.Clone();
            var def = next["entries"][roomId]["def"];
            if (!def.IsObject) return doc;
            if (name != null) def["name"] = JsonNode.FromString(name);
            if (shortDesc != null) def["short_desc"] = JsonNode.FromString(shortDesc);
            if (desc != null) def["desc"] = JsonNode.FromString(desc);
            return next;
        }

        public static JsonNode ToggleRoomMarker(JsonNode doc, string roomId, string marker)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(roomId) || string.IsNullOrEmpty(marker))
                return doc;
            var next = doc.Clone();
            var def = next["entries"][roomId]["def"];
            if (!def.IsObject) return doc;

            var list = new List<string>();
            ContentStudioCatalog.ReadStringList(def["markers"], list);
            if (list.Contains(marker)) list.RemoveAll(m => string.Equals(m, marker, StringComparison.Ordinal));
            else list.Add(marker);

            if (list.Count == 0)
            {
                def.RemoveKey("markers");
            }
            else
            {
                var arr = JsonNode.NewArray();
                for (int i = 0; i < list.Count; i++) arr.Add(JsonNode.FromString(list[i]));
                def["markers"] = arr;
            }
            return next;
        }

        /// <summary>Take exits out of the pack, and out of the entrances that sites list.</summary>
        private static void DropExits(JsonNode entries, HashSet<string> gone)
        {
            foreach (string id in gone) entries.RemoveKey(id);
            foreach (var kv in entries.AsObject())
            {
                if (!kv.Value.IsObject || kv.Value.Str("kind") != "site") continue;
                var entrances = kv.Value["def"]["entrances"].AsArray();
                if (entrances != null) entrances.RemoveAll(e => gone.Contains(e.AsString(string.Empty)));
            }
        }

        /// <summary>Remove a room with all that names it in this pack: its exits, features, items and hooks.</summary>
        public static JsonNode RemoveRoom(JsonNode doc, string roomId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(roomId)) return doc;
            var next = doc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject || !entries.ContainsKey(roomId)) return doc;

            entries.RemoveKey(roomId);
            string packId = next["manifest"].Str("id", string.Empty);
            bool IsRoom(JsonNode reference) =>
                reference.Kind == JsonKind.String &&
                TacSimStationAtlasRules.LocalEntryRef(reference.AsString(), packId) == roomId;
            var exits = new HashSet<string>(StringComparer.Ordinal);
            var inside = new List<string>();
            foreach (var kv in entries.AsObject())
            {
                if (!kv.Value.IsObject) continue;
                string kind = kv.Value.Str("kind", string.Empty);
                var d = kv.Value["def"];
                if (kind == "exit" && (IsRoom(d["from"]) || IsRoom(d["to"]))) exits.Add(kv.Key);
                else if ((kind == "feature" || kind == "item" || kind == "hook") && IsRoom(d["room"])) inside.Add(kv.Key);
            }
            foreach (string id in inside) entries.RemoveKey(id);
            DropExits(entries, exits);
            return next;
        }

        /// <summary>
        /// What goes when a room is removed, and what stays behind pointing at it: people, port roles and
        /// storefronts live in other packs, so the author has to move them. Empty when nothing is bound.
        /// </summary>
        public static List<string> RoomRemovalWarnings(
            StationBlueprint bp, ContentStudioCatalog catalog, JsonNode castDoc, JsonNode laneDoc, string roomId)
        {
            bool Here(string reference) => TacSimStationAtlasRules.LocalEntryRef(reference, bp.PackId) == roomId;
            var warnings = new List<string>();
            int features = bp.Features.FindAll(f => Here(f.Room)).Count;
            if (features > 0) warnings.Add($"{features} feature(s) go with it");
            var items = bp.Items.FindAll(it => Here(it.Room));
            if (items.Count > 0) warnings.Add("items that go with it: " + string.Join(", ", items.ConvertAll(it => it.Name)));

            // The loaded cast stands in for what the catalog holds of it.
            var people = new List<string>();
            string castPackId = CastPackIdForStation(bp.PackId);
            var cast = castDoc != null ? castDoc["entries"].AsObject() : null;
            if (cast != null)
            {
                foreach (var kv in cast)
                    if (kv.Value.Str("kind") == "npc" && Here(kv.Value["def"].Str("room", string.Empty)))
                        people.Add(kv.Value["def"].Str("name", kv.Key));
            }
            if (catalog != null)
            {
                foreach (var n in catalog.Npcs)
                    if (n.RoomPack == bp.PackId && Here(n.Room) && (cast == null || n.PackId != castPackId)) people.Add(n.Name);
            }
            people.Sort(StringComparer.Ordinal);
            if (people.Count > 0) warnings.Add("people left without a room: " + string.Join(", ", people));

            var roles = new List<string>();
            var vendors = new List<string>();
            var lane = laneDoc != null ? laneDoc["entries"].AsObject() : null;
            if (lane != null)
            {
                foreach (var kv in lane)
                {
                    var def = kv.Value["def"];
                    if (kv.Value.Str("kind") != "port" || def.Str("area") != bp.PackId) continue;
                    var rooms = def["rooms"].AsObject();
                    if (rooms != null)
                        foreach (var role in rooms) if (Here(role.Value.AsString(string.Empty))) roles.Add(role.Key);
                    if (Here(def.Str("gallery", string.Empty)) && !roles.Contains("gallery")) roles.Add("gallery");
                    var stores = def["vendors"].AsArray();
                    if (stores == null) continue;
                    foreach (var v in stores)
                    {
                        string place = v.Str("storefront", string.Empty);
                        if (Here(place) || items.Exists(it => it.Id == TacSimStationAtlasRules.LocalEntryRef(place, bp.PackId)))
                            vendors.Add(v.Str("org", string.Empty));
                    }
                }
            }
            else
            {
                var port = catalog?.Ports.Find(p => p.Area == bp.PackId);
                if (port != null)
                    foreach (var role in port.Rooms) if (Here(role.Value)) roles.Add(role.Key);
            }
            if (roles.Count > 0) warnings.Add("port roles left without a room: " + string.Join(", ", roles));
            if (vendors.Count > 0) warnings.Add("storefronts left without a place: " + string.Join(", ", vendors));
            return warnings;
        }

        public static JsonNode AddExit(JsonNode doc, string fromRoom, string toRoom, out string createdExitId, string mode = "", string lockKind = "", string forwardName = "", string reverseName = "", bool oneWay = false)
        {
            createdExitId = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(fromRoom) || string.IsNullOrEmpty(toRoom))
                return doc;
            var next = doc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject) return doc;

            var bp = ParseBlueprint(doc);
            var rFrom = FindRoom(bp, fromRoom);
            var rTo = FindRoom(bp, toRoom);

            string fSlug = SlugifyToken(StripLeadingRoomPrefix(fromRoom), "a");
            string tSlug = SlugifyToken(StripLeadingRoomPrefix(toRoom), "b");
            string baseId = "exit." + fSlug + "_" + tSlug;
            string exitId = baseId;
            int suffix = 2;
            while (entries.ContainsKey(exitId))
            {
                exitId = baseId + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }
            createdExitId = exitId;

            var portal = JsonNode.NewObject();
            bool climbs = rFrom != null && rTo != null && !SameSurface(rFrom, rTo);
            double climb = climbs ? SetCrossDeckPortal(portal, bp, rFrom, rTo) : 0;
            string resolvedMode = !string.IsNullOrWhiteSpace(mode) ? mode : (climbs ? ClimbMode(climb) : "door");
            portal["mode"] = JsonNode.FromString(resolvedMode);
            if (!climbs && rFrom != null && rTo != null && rFrom.HasRect && rTo.HasRect &&
                !RectsShareEdge(rFrom.X0, rFrom.Y0, rFrom.X1, rFrom.Y1, rTo.X0, rTo.Y0, rTo.X1, rTo.Y1))
            {
                long distM = Math.Max(1L, (long)Math.Round(RectEdgeDistanceM(rFrom.X0, rFrom.Y0, rFrom.X1, rFrom.Y1, rTo.X0, rTo.Y0, rTo.X1, rTo.Y1), MidpointRounding.AwayFromZero));
                portal["distance_m"] = JsonNode.FromLong(distM);
            }

            var names = JsonNode.NewArray();
            string fwdLbl = !string.IsNullOrWhiteSpace(forwardName)
                ? forwardName.Trim()
                : $"{(rTo != null ? rTo.Name : toRoom)} <{char.ToUpperInvariant(tSlug[0])}>;{tSlug}";
            string revLbl = !string.IsNullOrWhiteSpace(reverseName)
                ? reverseName.Trim()
                : $"{(rFrom != null ? rFrom.Name : fromRoom)} <{char.ToUpperInvariant(fSlug[0])}>;{fSlug}";
            names.Add(JsonNode.FromString(fwdLbl));
            if (!oneWay)
                names.Add(JsonNode.FromString(revLbl));

            var def = JsonNode.NewObject();
            def["from"] = JsonNode.FromString(fromRoom);
            def["to"] = JsonNode.FromString(toRoom);
            def["names"] = names;
            def["portal"] = portal;
            // The atlas refuses an open way from public ground into a restricted room.
            bool fromRestricted = rFrom != null && rFrom.Access == "restricted";
            bool toRestricted = rTo != null && rTo.Access == "restricted";
            bool intoRestricted = fromRestricted != toRestricted && (toRestricted || !oneWay);
            string resolvedLock = !string.IsNullOrWhiteSpace(lockKind) ? lockKind.Trim() : (intoRestricted ? "staff" : string.Empty);
            if (resolvedLock.Length > 0)
                def["lock"] = JsonNode.FromString(resolvedLock);

            var entry = JsonNode.NewObject();
            entry["kind"] = JsonNode.FromString("exit");
            entry["def"] = def;
            entries[exitId] = entry;
            return next;
        }

        public static JsonNode UpdateExit(JsonNode doc, string exitId, string mode = null, string lockKind = null, string visibility = null)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(exitId)) return doc;
            var next = doc.Clone();
            var entry = next["entries"][exitId];
            if (!entry.IsObject || entry.Str("kind", string.Empty) != "exit" || !entry["def"].IsObject)
                return doc;
            var def = entry["def"];
            if (!def["portal"].IsObject) def["portal"] = JsonNode.NewObject();
            var portal = def["portal"];
            if (mode != null && !string.IsNullOrWhiteSpace(mode))
                portal["mode"] = JsonNode.FromString(mode.Trim());
            if (visibility != null)
            {
                if (!string.IsNullOrWhiteSpace(visibility)) portal["visibility"] = JsonNode.FromString(visibility.Trim());
                else portal.RemoveKey("visibility");
            }
            if (lockKind != null)
            {
                if (!string.IsNullOrWhiteSpace(lockKind)) def["lock"] = JsonNode.FromString(lockKind.Trim());
                else def.RemoveKey("lock");
            }
            return next;
        }

        public static JsonNode RemoveExit(JsonNode doc, string exitId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(exitId)) return doc;
            var next = doc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject || !entries.ContainsKey(exitId)) return doc;
            DropExits(entries, new HashSet<string>(StringComparer.Ordinal) { exitId });
            return next;
        }

        public static JsonNode AddFeature(JsonNode doc, string featureKind, string roomId, int floorIndex, float x0, float y0, float x1, float y1, out string createdFeatureId)
        {
            createdFeatureId = string.Empty;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject) return doc;
            var bp = ParseBlueprint(doc);

            string kSlug = SlugifyToken(featureKind, "feature");
            string rSlug = !string.IsNullOrEmpty(roomId) ? SlugifyToken(StripLeadingRoomPrefix(roomId), "r") : "deck";
            string baseId = "feature." + kSlug + "_" + rSlug;
            string featId = baseId;
            int suffix = 2;
            while (entries.ContainsKey(featId))
            {
                featId = baseId + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }
            createdFeatureId = featId;

            bool isWall = string.Equals(featureKind, "wall", StringComparison.Ordinal);
            var blocks = JsonNode.NewObject();
            blocks["movement"] = JsonNode.FromBool(isWall);
            blocks["sight"] = JsonNode.FromBool(isWall);

            var poly = JsonNode.NewArray();
            var p0 = JsonNode.NewArray(); p0.Add(JsonNode.FromDouble(x0)); p0.Add(JsonNode.FromDouble(y0));
            var p1 = JsonNode.NewArray(); p1.Add(JsonNode.FromDouble(x1)); p1.Add(JsonNode.FromDouble(y1));
            poly.Add(p0); poly.Add(p1);

            var zRange = JsonNode.NewArray();
            zRange.Add(JsonNode.FromDouble(0.0));
            zRange.Add(JsonNode.FromDouble(isWall ? 4.5 : 1.1));

            var def = JsonNode.NewObject();
            def["feature_kind"] = JsonNode.FromString(featureKind);
            def["blocks"] = blocks;
            def["polyline"] = poly;
            def["z_range"] = zRange;
            if (!string.IsNullOrEmpty(roomId))
                def["room"] = JsonNode.FromString(roomId);
            if (bp != null && !string.IsNullOrEmpty(bp.PrimaryStructureId))
            {
                var surface = JsonNode.NewObject();
                var fl = JsonNode.NewArray();
                fl.Add(JsonNode.FromString(bp.PrimaryStructureId));
                fl.Add(JsonNode.FromLong(floorIndex));
                surface["floor"] = fl;
                def["surface"] = surface;
            }
            else
            {
                def["surface"] = JsonNode.FromString("ground");
            }

            var entry = JsonNode.NewObject();
            entry["kind"] = JsonNode.FromString("feature");
            entry["def"] = def;
            entries[featId] = entry;
            return next;
        }

        public static JsonNode RemoveFeature(JsonNode doc, string featureId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(featureId)) return doc;
            var next = doc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject || !entries.ContainsKey(featureId)) return doc;
            entries.RemoveKey(featureId);
            return next;
        }

        public static JsonNode AddStorefrontItem(JsonNode doc, string name, string desc, string roomId, out string createdItemId)
        {
            createdItemId = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(roomId)) return doc;
            var next = doc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject) return doc;

            string baseId = "item." + SlugifyToken(name, "storefront");
            string itemId = baseId;
            int suffix = 2;
            while (entries.ContainsKey(itemId))
            {
                itemId = baseId + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }
            createdItemId = itemId;

            var def = JsonNode.NewObject();
            def["name"] = JsonNode.FromString(string.IsNullOrWhiteSpace(name) ? "Storefront Manifold" : name.Trim());
            def["desc"] = JsonNode.FromString(string.IsNullOrWhiteSpace(desc) ? "Tagged stock manifold serving the station board." : desc.Trim());
            def["room"] = JsonNode.FromString(roomId);

            var entry = JsonNode.NewObject();
            entry["kind"] = JsonNode.FromString("item");
            entry["def"] = def;
            entries[itemId] = entry;
            return next;
        }

        public static JsonNode UpdateStorefrontItem(JsonNode doc, string itemId, string name = null, string desc = null, string roomId = null)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(itemId)) return doc;
            var next = doc.Clone();
            var entry = next["entries"][itemId];
            if (!entry.IsObject || entry.Str("kind", string.Empty) != "item" || !entry["def"].IsObject)
                return doc;
            var def = entry["def"];
            if (name != null) def["name"] = JsonNode.FromString(name);
            if (desc != null) def["desc"] = JsonNode.FromString(desc);
            if (!string.IsNullOrWhiteSpace(roomId)) def["room"] = JsonNode.FromString(roomId.Trim());
            return next;
        }

        public static JsonNode RemoveStorefrontItem(JsonNode doc, string itemId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(itemId)) return doc;
            var next = doc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject || !entries.ContainsKey(itemId)) return doc;
            entries.RemoveKey(itemId);
            return next;
        }

        // ---------------------------------------------------------------------
        // Companion Cast (`cast/<station>.json`) & Lane (`lane/*.json`) Parity
        // ---------------------------------------------------------------------

        public static string ResolveStorefrontRefForRoom(StationBlueprint blueprint, string roomId)
        {
            if (blueprint == null || string.IsNullOrWhiteSpace(roomId)) return string.Empty;
            string cleanRoom = roomId.Trim();
            for (int i = 0; i < blueprint.Items.Count; i++)
            {
                if (string.Equals(blueprint.Items[i].Room, cleanRoom, StringComparison.Ordinal))
                    return blueprint.PackId + "." + blueprint.Items[i].Id;
            }
            return blueprint.PackId + "." + cleanRoom;
        }

        public static JsonNode UpsertStationNpcInCastDoc(
            JsonNode castDoc,
            string stationPackId,
            string entryId,
            string name,
            string roomId,
            string tier,
            string persona,
            out string createdEntryId,
            string background = null,
            string speechStyle = null)
        {
            createdEntryId = string.Empty;
            if (castDoc == null || !castDoc.IsObject || string.IsNullOrWhiteSpace(stationPackId))
                return castDoc;
            var next = castDoc.Clone();
            if (!next["entries"].IsObject) next["entries"] = JsonNode.NewObject();
            var entries = next["entries"];

            string resolvedId = string.IsNullOrWhiteSpace(entryId) ? string.Empty : entryId.Trim();
            if (string.IsNullOrEmpty(resolvedId))
            {
                string baseId = "npc." + SlugifyToken(name, "clerk");
                resolvedId = baseId;
                int suffix = 2;
                while (entries.ContainsKey(resolvedId))
                {
                    resolvedId = baseId + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                    suffix++;
                }
            }
            else if (!resolvedId.StartsWith("npc.", StringComparison.Ordinal))
            {
                resolvedId = "npc." + SlugifyToken(resolvedId, "clerk");
            }
            createdEntryId = resolvedId;

            JsonNode existingEntry = entries.ContainsKey(resolvedId) ? entries[resolvedId] : null;
            JsonNode existingDef = existingEntry != null && existingEntry.IsObject && existingEntry["def"].IsObject
                ? existingEntry["def"].Clone()
                : JsonNode.NewObject();
            JsonNode profile = existingDef["profile"].IsObject
                ? existingDef["profile"].Clone()
                : JsonNode.NewObject();

            string cleanPersona = !string.IsNullOrWhiteSpace(persona)
                ? persona.Trim()
                : profile.Str("persona", "Practical station specialist who keeps the ledger moving.");
            string cleanBackground = !string.IsNullOrWhiteSpace(background)
                ? background.Trim()
                : profile.Str("background", "Assigned to the station desk and familiar with port traffic.");
            string cleanSpeech = !string.IsNullOrWhiteSpace(speechStyle)
                ? speechStyle.Trim()
                : profile.Str("speech_style", "Concise, direct dockside register.");

            profile["persona"] = JsonNode.FromString(cleanPersona);
            profile["background"] = JsonNode.FromString(cleanBackground);
            profile["speech_style"] = JsonNode.FromString(cleanSpeech);
            if (!profile["knows"].IsArray)
            {
                var knows = JsonNode.NewArray();
                knows.Add(JsonNode.FromString("Station berth procedures and local desk postings."));
                profile["knows"] = knows;
            }
            if (!profile["does_not_know"].IsArray)
            {
                var dnk = JsonNode.NewArray();
                dnk.Add(JsonNode.FromString("Unpublished council deliberations."));
                profile["does_not_know"] = dnk;
            }
            if (!profile["fallback"].IsArray)
            {
                var fb = JsonNode.NewArray();
                fb.Add(JsonNode.FromString("Check the public board for current figures."));
                profile["fallback"] = fb;
            }

            string normalizedTier = (tier == "major" || tier == "minor" || tier == "extra")
                ? tier
                : (existingDef.Str("tier", string.Empty) == "major" || existingDef.Str("tier", string.Empty) == "minor" || existingDef.Str("tier", string.Empty) == "extra"
                    ? existingDef.Str("tier", "minor")
                    : "minor");

            existingDef["name"] = JsonNode.FromString(string.IsNullOrWhiteSpace(name) ? "Station Clerk" : name.Trim());
            existingDef["room_pack"] = JsonNode.FromString(stationPackId.Trim());
            if (!string.IsNullOrWhiteSpace(roomId))
                existingDef["room"] = JsonNode.FromString(roomId.Trim());
            existingDef["tier"] = JsonNode.FromString(normalizedTier);
            existingDef["profile"] = profile;
            if (!existingDef["tags"].IsArray)
            {
                var tags = JsonNode.NewArray();
                tags.Add(JsonNode.FromString("corridor_trade"));
                existingDef["tags"] = tags;
            }

            var entry = JsonNode.NewObject();
            entry["kind"] = JsonNode.FromString("npc");
            entry["def"] = existingDef;
            entries[resolvedId] = entry;
            return next;
        }

        public static JsonNode ReassignStationNpcRoom(JsonNode castDoc, string entryId, string targetRoomId)
        {
            if (castDoc == null || !castDoc.IsObject || string.IsNullOrWhiteSpace(entryId) || string.IsNullOrWhiteSpace(targetRoomId))
                return castDoc;
            string cleanId = entryId.Trim();
            var next = castDoc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject || !entries.ContainsKey(cleanId)) return castDoc;
            var entry = entries[cleanId];
            if (!entry.IsObject || entry.Str("kind", string.Empty) != "npc" || !entry["def"].IsObject)
                return castDoc;
            entry["def"]["room"] = JsonNode.FromString(targetRoomId.Trim());
            return next;
        }

        public static JsonNode RemoveStationNpcInCastDoc(JsonNode castDoc, string entryId)
        {
            if (castDoc == null || !castDoc.IsObject || string.IsNullOrWhiteSpace(entryId))
                return castDoc;
            string cleanId = entryId.Trim();
            var next = castDoc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject || !entries.ContainsKey(cleanId)) return castDoc;
            entries.RemoveKey(cleanId);
            return next;
        }

        public static JsonNode UpsertStationStorefrontInLaneDoc(
            JsonNode laneDoc,
            string portId,
            int? vendorIndex,
            string org,
            string storefront,
            string signatory,
            string initialGood = "provisions",
            long initialAskMajor = 12,
            long initialStockQty = 500,
            string agent = null)
        {
            if (laneDoc == null || !laneDoc.IsObject || string.IsNullOrWhiteSpace(portId))
                return laneDoc;
            var next = laneDoc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject || !entries.ContainsKey(portId)) return laneDoc;
            var def = entries[portId]["def"];
            if (!def.IsObject) return laneDoc;

            var existingVendors = def["vendors"].IsArray ? def["vendors"] : JsonNode.NewArray();
            var nextVendors = JsonNode.NewArray();
            bool replacing = vendorIndex.HasValue && vendorIndex.Value >= 0 && vendorIndex.Value < existingVendors.Count;

            JsonNode updated = replacing && existingVendors[vendorIndex.Value].IsObject
                ? existingVendors[vendorIndex.Value].Clone()
                : JsonNode.NewObject();

            updated["org"] = JsonNode.FromString(string.IsNullOrWhiteSpace(org) ? "freeport_exchange" : org.Trim());
            updated["storefront"] = JsonNode.FromString(storefront != null ? storefront.Trim() : string.Empty);
            updated["agent"] = JsonNode.FromString(!string.IsNullOrWhiteSpace(agent) ? agent.Trim() : updated.Str("agent", portId + ".clerk"));
            updated["signatory"] = JsonNode.FromString(signatory != null ? signatory.Trim() : string.Empty);

            if (!updated["stock"].IsArray)
            {
                var stock = JsonNode.NewArray();
                var line = JsonNode.NewObject();
                line["good"] = JsonNode.FromString(string.IsNullOrWhiteSpace(initialGood) ? "provisions" : initialGood.Trim());
                line["qty"] = JsonNode.FromLong(Math.Max(0L, initialStockQty));
                line["grade"] = JsonNode.FromLong(50L);
                line["issue"] = JsonNode.FromLong(1L);
                stock.Add(line);
                updated["stock"] = stock;
            }
            if (!updated["asks"].IsArray)
            {
                var asks = JsonNode.NewArray();
                var ask = JsonNode.NewObject();
                ask["good"] = JsonNode.FromString(string.IsNullOrWhiteSpace(initialGood) ? "provisions" : initialGood.Trim());
                ask["price_major"] = JsonNode.FromLong(Math.Max(1L, initialAskMajor));
                var boards = JsonNode.NewArray();
                boards.Add(JsonNode.FromString("exchange"));
                ask["boards"] = boards;
                asks.Add(ask);
                updated["asks"] = asks;
            }
            if (!updated["bids"].IsArray)
                updated["bids"] = JsonNode.NewArray();

            for (int i = 0; i < existingVendors.Count; i++)
            {
                if (replacing && i == vendorIndex.Value) nextVendors.Add(updated);
                else nextVendors.Add(existingVendors[i].Clone());
            }
            if (!replacing) nextVendors.Add(updated);
            def["vendors"] = nextVendors;
            return next;
        }

        public static JsonNode ReassignStationVendorStorefront(
            JsonNode laneDoc,
            string portId,
            int vendorIndex,
            string nextStorefront = null,
            string nextSignatory = null)
        {
            if (laneDoc == null || !laneDoc.IsObject || string.IsNullOrWhiteSpace(portId))
                return laneDoc;
            var next = laneDoc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject || !entries.ContainsKey(portId)) return laneDoc;
            var def = entries[portId]["def"];
            if (!def.IsObject || !def["vendors"].IsArray) return laneDoc;
            var vendors = def["vendors"];
            if (vendorIndex < 0 || vendorIndex >= vendors.Count || !vendors[vendorIndex].IsObject)
                return laneDoc;
            if (!string.IsNullOrWhiteSpace(nextStorefront))
                vendors[vendorIndex]["storefront"] = JsonNode.FromString(nextStorefront.Trim());
            if (nextSignatory != null)
                vendors[vendorIndex]["signatory"] = JsonNode.FromString(nextSignatory.Trim());
            return next;
        }

        public static JsonNode RemoveStationStorefrontInLaneDoc(JsonNode laneDoc, string portId, int vendorIndex)
        {
            if (laneDoc == null || !laneDoc.IsObject || string.IsNullOrWhiteSpace(portId))
                return laneDoc;
            var next = laneDoc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject || !entries.ContainsKey(portId)) return laneDoc;
            var def = entries[portId]["def"];
            if (!def.IsObject || !def["vendors"].IsArray) return laneDoc;
            var vendors = def["vendors"];
            if (vendorIndex < 0 || vendorIndex >= vendors.Count) return laneDoc;
            var kept = JsonNode.NewArray();
            for (int i = 0; i < vendors.Count; i++)
            {
                if (i != vendorIndex) kept.Add(vendors[i].Clone());
            }
            def["vendors"] = kept;
            return next;
        }

        private static JsonNode BuildRectNode(float x0, float y0, float x1, float y1) =>
            BuildRectNode(M(x0), M(y0), M(x1), M(y1));

        private static JsonNode BuildRectNode(double x0, double y0, double x1, double y1)
        {
            JsonNode Corner(double x, double y)
            {
                var p = JsonNode.NewArray();
                p.Add(JsonNode.FromDouble(Round2(x)));
                p.Add(JsonNode.FromDouble(Round2(y)));
                return p;
            }
            var rect = JsonNode.NewArray();
            rect.Add(Corner(x0, y0));
            rect.Add(Corner(x1, y1));
            var fp = JsonNode.NewObject();
            fp["rect"] = rect;
            return fp;
        }

        private static JsonNode BuildDefaultPolygonNode(double x0, double y0, double x1, double y1)
        {
            var poly = JsonNode.NewArray();
            var c0 = JsonNode.NewArray(); c0.Add(JsonNode.FromDouble(x0)); c0.Add(JsonNode.FromDouble(y0)); poly.Add(c0);
            var c1 = JsonNode.NewArray(); c1.Add(JsonNode.FromDouble(x1)); c1.Add(JsonNode.FromDouble(y0)); poly.Add(c1);
            var c2 = JsonNode.NewArray(); c2.Add(JsonNode.FromDouble(x1)); c2.Add(JsonNode.FromDouble(y1)); poly.Add(c2);
            var c3 = JsonNode.NewArray(); c3.Add(JsonNode.FromDouble(x0)); c3.Add(JsonNode.FromDouble(y1)); poly.Add(c3);
            return poly;
        }
    }
}
