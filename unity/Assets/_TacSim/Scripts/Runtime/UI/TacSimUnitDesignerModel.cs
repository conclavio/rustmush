// Pure DOM-free Ship & Combat Unit Designer model, Tsiolkovsky delta-v / flip-burn
// calculator, validation engine, and immutable pack mutations for the Unity Content Studio
// (parity with web unit-ship-editor.ts).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class UnitFacetArmor
    {
        public string Id = "front";
        public int Armor;
    }

    public sealed class UnitSectionInfo
    {
        public string Id = "hull";
        public int Internals;
        public int TotalArmor;
        public string StruckThroughSection = string.Empty;
        public string StruckThroughFacet = string.Empty;
        public readonly List<UnitFacetArmor> Facets = new List<UnitFacetArmor>();
        public readonly List<string> Consequences = new List<string>();
    }

    public sealed class UnitComponentInfo
    {
        public int Index;
        public string Id = string.Empty;
        public string Section = "hull";
        public string RoleKind = string.Empty;
        public string RefId = string.Empty;
        public bool Coaxial;
    }

    public sealed class UnitFacetWeightEntry
    {
        public string Section = string.Empty;
        public int Weight;
    }

    public sealed class UnitFacetWeightBand
    {
        public string Band = string.Empty;
        public readonly List<UnitFacetWeightEntry> Weights = new List<UnitFacetWeightEntry>();
        public int TotalWeight;
    }

    public sealed class UnitSilhouetteBand
    {
        public string Band = string.Empty;
        public int WidthCm;
        public int HeightCm;
    }

    public sealed class UnitStowageBayInfo
    {
        public string Id = string.Empty;
        public double? MaxMassKg;
        public double? MaxVolumeL;
        public int? MaxItems;
        public readonly List<string> Accepts = new List<string>();
    }

    public sealed class UnitInteriorRoomInfo
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Kind = "walkable";
        public string ShortDesc = string.Empty;
        public string Desc = string.Empty;
        public int DetailsCount;
    }

    public sealed class UnitInteriorExitInfo
    {
        public int Index;
        public string From = string.Empty;
        public string To = string.Empty;
        public readonly List<string> Names = new List<string>();
    }

    public sealed class ShipPerformanceResult
    {
        public bool HasDrive;
        public double DryMassT;
        public double PropellantMassT;
        public double WetMassT;
        public double WetDryRatio = 1.0;
        public double LoadedDeltaVKms;
        public double EmptyDeltaVKms;
        public double EffectiveAccelG;
        public double LandingAccelG;
        public double? CeresStickneyDays;
    }

    public sealed class UnitShipValidationIssue
    {
        public bool IsError;
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class UnitShipModel
    {
        public string PackId = string.Empty;
        public string UnitId = string.Empty;
        public string Label = string.Empty;
        public string UnitClass = "armour";
        public bool IsShip;
        public int SensorHeightCm = 150;
        public int? HeatMax;
        public int? HeatDissipationPerS;
        public string Note = string.Empty;
        public int TotalArmor;
        public int TotalInternals;
        public int MaxSectionArmor;

        public string MobilityKind = "none";
        public int MaxSpeedCms;
        public int AccelCms2;
        public int BrakeCms2;
        public int TurnRateMdegS;
        public int ReverseFactorPct = 50;

        public bool HasLogistics;
        public double DryMassT;
        public int Berths;
        public double OccupantAllowanceKg = 100.0;
        public double PayloadCeilingKg;
        public bool HasDrive;
        public string DriveClass = string.Empty;
        public double AccelMg;
        public double ExhaustKms;
        public double LandingAccelMg;

        public bool HasInterior;
        public string InteriorSpace = string.Empty;

        public readonly List<UnitSectionInfo> Sections = new List<UnitSectionInfo>();
        public readonly List<UnitComponentInfo> Components = new List<UnitComponentInfo>();
        public readonly List<UnitFacetWeightBand> FacetBands = new List<UnitFacetWeightBand>();
        public readonly List<UnitSilhouetteBand> Silhouettes = new List<UnitSilhouetteBand>();
        public readonly List<UnitStowageBayInfo> Stowage = new List<UnitStowageBayInfo>();
        public readonly List<UnitInteriorRoomInfo> InteriorRooms = new List<UnitInteriorRoomInfo>();
        public readonly List<UnitInteriorExitInfo> InteriorExits = new List<UnitInteriorExitInfo>();
    }

    public static class TacSimUnitDesignerModel
    {
        public static readonly string[] KnownWeapons =
        {
            "tacsim.weapon.cannon_105",
            "tacsim.weapon.mg_coax",
            "tacsim.weapon.laser_mk1",
            "tacsim.weapon.autocannon_30",
            "tacsim.weapon.missile_lr",
        };

        public static readonly string[] KnownSensors =
        {
            "tacsim.sensor.visual_mk1",
            "tacsim.sensor.thermal_mk1",
            "tacsim.sensor.ecm_mk1",
            "tacsim.sensor.eccm_mk1",
        };

        public static readonly string[] KnownCores =
        {
            "tacsim.core.doctrine",
            "tacsim.core.line",
            "tacsim.core.command",
        };

        public static readonly string[] KnownPlants =
        {
            "tacsim.plant.light_mk1",
            "tacsim.plant.vehicle_mk1",
            "tacsim.plant.walker_mk1",
            "tacsim.plant.hauler_mk1",
            "tacsim.plant.capital_mk1",
            "tacsim.plant.station_mk1",
        };

        /// <summary>
        /// The class the server reads: the authored one, else walker if the unit's first mobility mode is
        /// legged, else armour (UnitSpec::class_of and MobilityDef::modes in
        /// crates/tacsim/src/definitions/unit.rs).
        /// </summary>
        public static string UnitClassOf(JsonNode def)
        {
            string authored = def.Str("class", string.Empty).Trim();
            if (authored.Length > 0) return authored;
            var mobility = def["mobility"];
            return mobility["legged"].IsObject && !mobility["tracked"].IsObject && !mobility["wheeled"].IsObject
                ? "walker"
                : "armour";
        }

        /// <summary>
        /// False for a hull whose rack a ground preset would strip: a ship, a station, or a hull with a relay
        /// socket.
        /// </summary>
        public static bool TakesGroundLoadout(UnitShipModel m)
        {
            return m != null && !m.IsShip && m.UnitClass != "station" && !m.Components.Exists(c => c.RoleKind == "relay");
        }

        public static UnitShipModel Parse(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return null;
            if (!TryFindUnitDef(doc, out string unitId, out JsonNode def))
                return null;

            var m = new UnitShipModel
            {
                PackId = doc["manifest"].Str("id", "tacsim.pack.custom"),
                UnitId = unitId,
                Label = def.Str("label", unitId),
                UnitClass = UnitClassOf(def),
                SensorHeightCm = def.Int("sensor_height_cm", 150),
                HeatMax = def.ContainsKey("heat_max") && (def["heat_max"].Kind == JsonKind.Int || def["heat_max"].Kind == JsonKind.Float)
                    ? (int?)def.Int("heat_max", 0)
                    : null,
                HeatDissipationPerS = def.ContainsKey("heat_dissipation_per_s") && (def["heat_dissipation_per_s"].Kind == JsonKind.Int || def["heat_dissipation_per_s"].Kind == JsonKind.Float)
                    ? (int?)def.Int("heat_dissipation_per_s", 0)
                    : null,
                Note = def.Str("note", string.Empty),
            };

            var secArr = def["sections"].AsArray();
            if (secArr != null)
            {
                for (int i = 0; i < secArr.Count; i++)
                {
                    var s = secArr[i];
                    if (!s.IsObject) continue;
                    var sec = new UnitSectionInfo
                    {
                        Id = s.Str("id", "hull"),
                        Internals = Math.Max(0, s.Int("internals", 0)),
                    };
                    var st = s["struck_through"];
                    if (st.IsObject)
                    {
                        sec.StruckThroughSection = st.Str("section", string.Empty);
                        sec.StruckThroughFacet = st.Str("facet", string.Empty);
                    }
                    var fArr = s["facets"].AsArray();
                    if (fArr != null)
                    {
                        for (int j = 0; j < fArr.Count; j++)
                        {
                            var f = fArr[j];
                            if (!f.IsObject) continue;
                            int arm = Math.Max(0, f.Int("armor", 0));
                            sec.Facets.Add(new UnitFacetArmor { Id = f.Str("id", "front"), Armor = arm });
                            sec.TotalArmor += arm;
                        }
                    }
                    var cArr = s["consequences"].AsArray();
                    if (cArr != null)
                    {
                        for (int j = 0; j < cArr.Count; j++)
                        {
                            string k = cArr[j].Str("kind", string.Empty);
                            if (!string.IsNullOrEmpty(k)) sec.Consequences.Add(k);
                        }
                    }
                    m.TotalArmor += sec.TotalArmor;
                    m.TotalInternals += sec.Internals;
                    if (sec.TotalArmor > m.MaxSectionArmor) m.MaxSectionArmor = sec.TotalArmor;
                    m.Sections.Add(sec);
                }
            }

            var comps = def["components"].AsArray();
            if (comps != null)
            {
                for (int i = 0; i < comps.Count; i++)
                {
                    var c = comps[i];
                    if (!c.IsObject) continue;
                    var role = c["role"];
                    string rk = role.IsObject ? role.Str("kind", "other") : role.AsString("other");
                    string refId = string.Empty;
                    if (role.IsObject)
                    {
                        refId = role.Str("weapon", string.Empty);
                        if (string.IsNullOrEmpty(refId)) refId = role.Str("sensor", string.Empty);
                        if (string.IsNullOrEmpty(refId)) refId = role.Str("core", string.Empty);
                        if (string.IsNullOrEmpty(refId)) refId = role.Str("plant", string.Empty);
                        if (string.IsNullOrEmpty(refId)) refId = role.Str("tool", string.Empty);
                        if (string.IsNullOrEmpty(refId)) refId = role.Str("capability", string.Empty);
                    }
                    m.Components.Add(new UnitComponentInfo
                    {
                        Index = i,
                        Id = c.Str("id", "comp_" + i),
                        Section = c.Str("section", "hull"),
                        RoleKind = rk,
                        RefId = refId,
                        Coaxial = role.IsObject && role.Bool("coaxial", false),
                    });
                }
            }

            var fBands = def["facets"].AsArray();
            if (fBands != null)
            {
                for (int i = 0; i < fBands.Count; i++)
                {
                    var b = fBands[i];
                    if (!b.IsObject) continue;
                    var band = new UnitFacetWeightBand { Band = b.Str("band", string.Empty) };
                    var wArr = b["sections"].AsArray();
                    if (wArr != null)
                    {
                        for (int j = 0; j < wArr.Count; j++)
                        {
                            var w = wArr[j];
                            if (!w.IsObject) continue;
                            int wt = w.Int("weight", 0);
                            band.Weights.Add(new UnitFacetWeightEntry { Section = w.Str("section", string.Empty), Weight = wt });
                            band.TotalWeight += wt;
                        }
                    }
                    m.FacetBands.Add(band);
                }
            }

            var silArr = def["silhouettes"].AsArray();
            if (silArr != null)
            {
                for (int i = 0; i < silArr.Count; i++)
                {
                    var s = silArr[i];
                    if (!s.IsObject) continue;
                    m.Silhouettes.Add(new UnitSilhouetteBand
                    {
                        Band = s.Str("band", string.Empty),
                        WidthCm = s.Int("width_cm", 300),
                        HeightCm = s.Int("height_cm", 200),
                    });
                }
            }

            var mobObj = def["mobility"].AsObject();
            if (mobObj != null)
            {
                foreach (var kv in mobObj)
                {
                    if (!kv.Value.IsObject) continue;
                    m.MobilityKind = kv.Key;
                    m.MaxSpeedCms = kv.Value.Int("max_speed_cms", 0);
                    m.AccelCms2 = kv.Value.Int("accel_cms2", 0);
                    m.BrakeCms2 = kv.Value.Int("brake_cms2", 0);
                    m.TurnRateMdegS = kv.Value.Int("turn_rate_mdeg_s", 0);
                    m.ReverseFactorPct = kv.Value.Int("reverse_factor_pct", 50);
                    break;
                }
            }

            var log = def["logistics"];
            if (log.IsObject)
            {
                m.HasLogistics = true;
                m.DryMassT = log.Double("dry_mass_t", 0.0);
                m.Berths = log.Int("berths", 0);
                m.OccupantAllowanceKg = log.Double("occupant_allowance_kg", 100.0);
                m.PayloadCeilingKg = log.Double("payload_ceiling_kg", 0.0);

                var drive = log["drive"];
                if (drive.IsObject)
                {
                    m.HasDrive = true;
                    m.DriveClass = drive.Str("class", string.Empty);
                    var flip = drive["law"]["flip"];
                    if (flip.IsObject)
                    {
                        m.AccelMg = flip.Double("accel_mg", 0.0);
                        m.ExhaustKms = flip.Double("exhaust_kms", 0.0);
                        m.LandingAccelMg = flip.Double("landing_accel_mg", 0.0);
                    }
                }

                var stow = log["stowage"].AsObject();
                if (stow != null)
                {
                    foreach (var kv in stow)
                    {
                        if (!kv.Value.IsObject) continue;
                        var limits = kv.Value["limits"];
                        var bay = new UnitStowageBayInfo
                        {
                            Id = kv.Key,
                            MaxMassKg = limits.IsObject && limits.ContainsKey("si.mass_kg") && (limits["si.mass_kg"].Kind == JsonKind.Int || limits["si.mass_kg"].Kind == JsonKind.Float)
                                ? (double?)limits.Double("si.mass_kg", 0.0)
                                : null,
                            MaxVolumeL = limits.IsObject && limits.ContainsKey("si.volume_l") && (limits["si.volume_l"].Kind == JsonKind.Int || limits["si.volume_l"].Kind == JsonKind.Float)
                                ? (double?)limits.Double("si.volume_l", 0.0)
                                : null,
                            MaxItems = kv.Value.ContainsKey("maximum_items") && (kv.Value["maximum_items"].Kind == JsonKind.Int || kv.Value["maximum_items"].Kind == JsonKind.Float)
                                ? (int?)kv.Value.Int("maximum_items", 0)
                                : null,
                        };
                        ContentStudioCatalog.ReadStringList(kv.Value["accepts"], bay.Accepts);
                        m.Stowage.Add(bay);
                    }
                }
            }

            var interior = def["interior"];
            if (interior.IsObject)
            {
                m.HasInterior = true;
                m.InteriorSpace = interior.Str("space", string.Empty);
                var rArr = interior["rooms"].AsArray();
                if (rArr != null)
                {
                    for (int i = 0; i < rArr.Count; i++)
                    {
                        var r = rArr[i];
                        if (!r.IsObject) continue;
                        var detObj = r["details"].AsObject();
                        m.InteriorRooms.Add(new UnitInteriorRoomInfo
                        {
                            Id = r.Str("id", string.Empty),
                            Name = r.Str("name", r.Str("id", string.Empty)),
                            Kind = r.Str("kind", "walkable"),
                            ShortDesc = r.Str("short_desc", string.Empty),
                            Desc = r.Str("desc", string.Empty),
                            DetailsCount = detObj != null ? detObj.Count : 0,
                        });
                    }
                }
                var exArr = interior["exits"].AsArray();
                if (exArr != null)
                {
                    for (int i = 0; i < exArr.Count; i++)
                    {
                        var ex = exArr[i];
                        if (!ex.IsObject) continue;
                        var exInfo = new UnitInteriorExitInfo
                        {
                            Index = i,
                            From = ex.Str("from", string.Empty),
                            To = ex.Str("to", string.Empty),
                        };
                        ContentStudioCatalog.ReadStringList(ex["names"], exInfo.Names);
                        m.InteriorExits.Add(exInfo);
                    }
                }
            }

            m.IsShip = m.HasDrive || m.UnitClass == "hauler" || m.UnitClass == "capital";
            return m;
        }

        /// <summary>
        /// The catalog row the server would send for a unit that is not published yet (summarize_unit_entry in
        /// crates/tacsim/src/content_studio.rs).
        /// </summary>
        public static StudioUnitCatalogEntry UnitCatalogRow(string packId, string repoPath, string unitId, JsonNode def)
        {
            var doc = JsonNode.NewObject();
            doc["entries"] = JsonNode.NewObject();
            doc["entries"][unitId] = JsonNode.NewObject();
            doc["entries"][unitId]["kind"] = JsonNode.FromString("unit");
            doc["entries"][unitId]["def"] = def;
            var m = Parse(doc);
            if (m == null) return null;
            var row = new StudioUnitCatalogEntry
            {
                PackId = packId,
                RepoPath = repoPath,
                UnitId = unitId,
                Label = m.Label,
                UnitClass = m.UnitClass,
                IsShip = m.IsShip,
                TotalArmor = m.TotalArmor,
                TotalInternals = m.TotalInternals,
                SectionCount = m.Sections.Count,
                InteriorRoomCount = m.InteriorRooms.Count,
                DryMassT = m.DryMassT,
            };
            foreach (var sec in m.Sections)
            {
                row.Sections.Add(sec.Id);
                row.SectionFacets[sec.Id] = sec.Facets.ConvertAll(x => x.Id);
            }
            foreach (var c in m.Components)
            {
                if (c.RoleKind != "weapon") continue;
                row.WeaponCount++;
                row.WeaponSlots.Add(c.Id);
            }
            return row;
        }

        public static ShipPerformanceResult ComputeShipPerformance(UnitShipModel m)
        {
            var r = new ShipPerformanceResult();
            if (m == null) return r;
            r.HasDrive = m.HasDrive;
            r.DryMassT = Math.Max(0.0, m.DryMassT);
            for (int i = 0; i < m.Stowage.Count; i++)
            {
                if (string.Equals(m.Stowage[i].Id, "propellant", StringComparison.Ordinal) && m.Stowage[i].MaxMassKg.HasValue)
                {
                    r.PropellantMassT = m.Stowage[i].MaxMassKg.Value / 1000.0;
                    break;
                }
            }
            r.WetMassT = r.DryMassT + Math.Max(0.0, m.PayloadCeilingKg) / 1000.0;
            r.WetDryRatio = r.DryMassT > 0.0 ? r.WetMassT / r.DryMassT : 1.0;
            double dryPlusCargo = Math.Max(1.0, r.WetMassT - r.PropellantMassT);
            if (m.HasDrive && m.ExhaustKms > 0.0)
            {
                if (r.WetMassT > dryPlusCargo)
                    r.LoadedDeltaVKms = m.ExhaustKms * Math.Log(r.WetMassT / dryPlusCargo);
                if (r.DryMassT > 0.0 && r.PropellantMassT > 0.0)
                    r.EmptyDeltaVKms = m.ExhaustKms * Math.Log((r.DryMassT + r.PropellantMassT) / r.DryMassT);
            }
            r.EffectiveAccelG = m.AccelMg / 1000.0;
            r.LandingAccelG = m.LandingAccelMg / 1000.0;
            if (m.HasDrive && m.AccelMg > 0.0)
            {
                double accelMps2 = (m.AccelMg / 1000.0) * 9.80665;
                double distanceM = TacSimShipLogisticsRailAuditModel.CeresPhobosAu * TacSimShipLogisticsRailAuditModel.AuMeters;
                double seconds = 2.0 * Math.Sqrt(distanceM / accelMps2);
                r.CeresStickneyDays = seconds / 86400.0;
            }
            return r;
        }

        public static List<UnitShipValidationIssue> Validate(UnitShipModel m)
        {
            var issues = new List<UnitShipValidationIssue>();
            if (m == null) return issues;

            var secSet = new HashSet<string>(StringComparer.Ordinal);
            var secById = new Dictionary<string, UnitSectionInfo>(StringComparer.Ordinal);
            for (int i = 0; i < m.Sections.Count; i++)
            {
                var sec = m.Sections[i];
                string sid = sec.Id;
                if (!string.IsNullOrEmpty(sid) && !secSet.Add(sid))
                {
                    issues.Add(new UnitShipValidationIssue
                    {
                        IsError = true,
                        Code = "duplicate_section_id",
                        Message = $"Section id \"{sid}\" is declared more than once.",
                    });
                }
                else if (!string.IsNullOrEmpty(sid))
                {
                    secById[sid] = sec;
                }
                if (sec.Facets.Count == 0 && string.IsNullOrEmpty(sec.StruckThroughSection))
                {
                    issues.Add(new UnitShipValidationIssue
                    {
                        IsError = true,
                        Code = "missing_struck_through",
                        Message = $"Section \"{sid}\" has no facets and must declare struck_through.",
                    });
                }
                for (int j = 0; j < sec.Facets.Count; j++)
                {
                    if (sec.Facets[j].Armor >= 1) continue;
                    issues.Add(new UnitShipValidationIssue
                    {
                        IsError = true,
                        Code = "invalid_facet_armor",
                        Message = $"Section \"{sid}\" facet \"{sec.Facets[j].Id}\" has {sec.Facets[j].Armor} armor; the loader needs at least 1.",
                    });
                }
                if (sec.Internals < 1)
                {
                    issues.Add(new UnitShipValidationIssue
                    {
                        IsError = true,
                        Code = "invalid_internals",
                        Message = $"Section \"{sid}\" has {sec.Internals} internals; the loader needs at least 1.",
                    });
                }
            }

            for (int i = 0; i < m.Sections.Count; i++)
            {
                var sec = m.Sections[i];
                if (!string.IsNullOrEmpty(sec.StruckThroughSection))
                {
                    bool foundTarget = false;
                    if (secById.TryGetValue(sec.StruckThroughSection, out var host))
                    {
                        for (int j = 0; j < host.Facets.Count; j++)
                        {
                            if (string.Equals(host.Facets[j].Id, sec.StruckThroughFacet, StringComparison.Ordinal))
                            {
                                foundTarget = true;
                                break;
                            }
                        }
                    }
                    if (!foundTarget)
                    {
                        issues.Add(new UnitShipValidationIssue
                        {
                            IsError = true,
                            Code = "broken_struck_through",
                            Message = $"Section \"{sec.Id}\" struck_through \"{sec.StruckThroughSection}.{sec.StruckThroughFacet}\" does not exist.",
                        });
                    }
                }
            }

            if (m.Sections.Count == 0)
            {
                issues.Add(new UnitShipValidationIssue { IsError = true, Code = "no_sections", Message = "Unit has no structural sections." });
            }

            if (m.FacetBands.Count == 0)
            {
                issues.Add(new UnitShipValidationIssue { IsError = true, Code = "missing_facets", Message = "Unit must declare at least one facet hit-attribution band." });
            }

            var seenBands = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < m.FacetBands.Count; i++)
            {
                var band = m.FacetBands[i];
                if (!string.IsNullOrEmpty(band.Band) && !seenBands.Add(band.Band))
                {
                    issues.Add(new UnitShipValidationIssue
                    {
                        IsError = true,
                        Code = "duplicate_facet_band",
                        Message = $"Facet band \"{band.Band}\" is declared more than once.",
                    });
                }
                if (band.Weights.Count == 0 || band.TotalWeight <= 0)
                {
                    issues.Add(new UnitShipValidationIssue
                    {
                        IsError = true,
                        Code = "bad_hit_weights",
                        Message = $"Facet band \"{band.Band}\" weights sum to {band.TotalWeight} (loader requires positive total weight).",
                    });
                }
                for (int j = 0; j < band.Weights.Count; j++)
                {
                    if (!secSet.Contains(band.Weights[j].Section))
                    {
                        issues.Add(new UnitShipValidationIssue
                        {
                            IsError = true,
                            Code = "dangling_weight_section",
                            Message = $"Facet band \"{band.Band}\" references unknown section \"{band.Weights[j].Section}\".",
                        });
                    }
                }
            }

            if (m.FacetBands.Count > 0 && m.Silhouettes.Count != m.FacetBands.Count)
            {
                issues.Add(new UnitShipValidationIssue
                {
                    IsError = true,
                    Code = "silhouette_band_mismatch",
                    Message = $"Unit declares {m.FacetBands.Count} facet band(s) but {m.Silhouettes.Count} silhouette(s).",
                });
            }
            for (int i = 0; i < m.Silhouettes.Count; i++)
            {
                var sil = m.Silhouettes[i];
                if (seenBands.Count > 0 && !seenBands.Contains(sil.Band))
                {
                    issues.Add(new UnitShipValidationIssue
                    {
                        IsError = true,
                        Code = "silhouette_band_mismatch",
                        Message = $"Silhouette \"{sil.Band}\" names a band not declared in facets.",
                    });
                }
                if (sil.WidthCm <= 0 || sil.HeightCm <= 0)
                {
                    issues.Add(new UnitShipValidationIssue
                    {
                        IsError = true,
                        Code = "invalid_silhouette_size",
                        Message = $"Silhouette \"{sil.Band}\" dimensions ({sil.WidthCm}x{sil.HeightCm} cm) must be positive.",
                    });
                }
            }

            if (string.IsNullOrEmpty(m.MobilityKind) || m.MobilityKind == "none")
            {
                issues.Add(new UnitShipValidationIssue
                {
                    IsError = true,
                    Code = "no_mobility_mode",
                    Message = "Unit must declare at least one mobility mode (tracked, wheeled, or legged).",
                });
            }

            if (m.SensorHeightCm <= 0)
            {
                issues.Add(new UnitShipValidationIssue
                {
                    IsError = true,
                    Code = "invalid_sensor_height",
                    Message = $"sensor_height_cm ({m.SensorHeightCm}) must be positive.",
                });
            }

            bool hasLaser = false;
            int coreCount = 0;
            var seenCompIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < m.Components.Count; i++)
            {
                var c = m.Components[i];
                if (!string.IsNullOrEmpty(c.Id) && !seenCompIds.Add(c.Id))
                {
                    issues.Add(new UnitShipValidationIssue
                    {
                        IsError = true,
                        Code = "duplicate_component_id",
                        Message = $"Component id \"{c.Id}\" is declared more than once.",
                    });
                }
                if (!secSet.Contains(c.Section))
                {
                    issues.Add(new UnitShipValidationIssue
                    {
                        IsError = true,
                        Code = "dangling_component_section",
                        Message = $"Component {c.Id} references unknown section {c.Section}.",
                    });
                }
                if (c.RoleKind == "core") coreCount++;
                if (c.RoleKind == "sensor" && !string.IsNullOrEmpty(c.RefId) &&
                    (c.RefId.IndexOf("ecm", StringComparison.OrdinalIgnoreCase) >= 0 || c.RefId.IndexOf("eccm", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    issues.Add(new UnitShipValidationIssue
                    {
                        IsError = true,
                        Code = "pod_mounted_as_sight",
                        Message = $"Component \"{c.Id}\" mounts pod \"{c.RefId}\" with role \"sensor\"; use \"ecm\" or \"eccm\".",
                    });
                }
                if (c.RoleKind == "weapon" && c.RefId == "tacsim.weapon.laser_mk1")
                    hasLaser = true;
            }
            if (coreCount > 1)
            {
                issues.Add(new UnitShipValidationIssue
                {
                    IsError = true,
                    Code = "multiple_cores",
                    Message = $"Unit declares {coreCount} core components (loader allows at most 1).",
                });
            }
            bool hasHeatMax = m.HeatMax.HasValue && m.HeatMax.Value > 0;
            bool hasHeatDiss = m.HeatDissipationPerS.HasValue && m.HeatDissipationPerS.Value > 0;
            if (hasHeatMax != hasHeatDiss)
            {
                issues.Add(new UnitShipValidationIssue
                {
                    IsError = true,
                    Code = "mismatched_heat_pair",
                    Message = "Unit must declare heat_max and heat_dissipation_per_s together or neither.",
                });
            }
            if (hasLaser && (!hasHeatMax || !hasHeatDiss))
            {
                issues.Add(new UnitShipValidationIssue
                {
                    IsError = true,
                    Code = "missing_heat_sink",
                    Message = "Units mounting laser_mk1 require heat_max and heat_dissipation_per_s.",
                });
            }

            if (!m.HasLogistics && (m.HasInterior || m.UnitClass == "hauler" || m.UnitClass == "vehicle"))
            {
                issues.Add(new UnitShipValidationIssue
                {
                    IsError = true,
                    Code = "missing_logistics",
                    Message = "Haulers, vehicles, and units with an interior must declare a logistics block.",
                });
            }
            if (m.HasLogistics)
            {
                if (m.DryMassT <= 0.0)
                    issues.Add(new UnitShipValidationIssue { IsError = true, Code = "invalid_logistics", Message = "Logistics dry_mass_t must be positive." });
                if (m.Berths < 1 || m.Berths > 16)
                    issues.Add(new UnitShipValidationIssue { IsError = true, Code = "invalid_logistics", Message = $"Logistics berths ({m.Berths}) must lie in 1..16." });
                if (m.OccupantAllowanceKg < 1.0 || m.OccupantAllowanceKg > 1000.0)
                    issues.Add(new UnitShipValidationIssue { IsError = true, Code = "invalid_logistics", Message = $"Logistics occupant_allowance_kg ({m.OccupantAllowanceKg:0.#}) must lie in 1..1000." });
                if (m.Stowage.Count == 0)
                    issues.Add(new UnitShipValidationIssue { IsError = true, Code = "invalid_logistics", Message = "Logistics must declare at least one stowage bay." });
            }

            if (m.HasInterior)
            {
                var roomSet = new HashSet<string>(StringComparer.Ordinal);
                var walkableSet = new HashSet<string>(StringComparer.Ordinal);
                var adj = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                int storeCount = 0;
                for (int i = 0; i < m.InteriorRooms.Count; i++)
                {
                    var rm = m.InteriorRooms[i];
                    roomSet.Add(rm.Id);
                    adj[rm.Id] = new HashSet<string>(StringComparer.Ordinal);
                    if (rm.Kind == "walkable") walkableSet.Add(rm.Id);
                    else if (rm.Kind == "store") storeCount++;
                }
                if (storeCount != 1)
                {
                    issues.Add(new UnitShipValidationIssue
                    {
                        IsError = true,
                        Code = "invalid_interior_store",
                        Message = $"Ship interior must declare exactly 1 store compartment (found {storeCount}).",
                    });
                }
                if (!walkableSet.Contains(m.InteriorSpace))
                {
                    issues.Add(new UnitShipValidationIssue
                    {
                        IsError = true,
                        Code = "invalid_interior_space",
                        Message = $"Interior entry space \"{m.InteriorSpace}\" must name a walkable compartment.",
                    });
                }
                for (int i = 0; i < m.InteriorExits.Count; i++)
                {
                    var ex = m.InteriorExits[i];
                    if (!roomSet.Contains(ex.From) || !roomSet.Contains(ex.To))
                    {
                        issues.Add(new UnitShipValidationIssue { IsError = true, Code = "dangling_interior_exit", Message = $"Exit {ex.From}->{ex.To} references missing room." });
                        continue;
                    }
                    if (string.Equals(ex.From, ex.To, StringComparison.Ordinal) || !walkableSet.Contains(ex.From) || !walkableSet.Contains(ex.To))
                    {
                        issues.Add(new UnitShipValidationIssue { IsError = true, Code = "invalid_interior_exit", Message = $"Exit {ex.From}->{ex.To} must link two distinct walkable compartments." });
                    }
                    if (ex.Names.Count != 2)
                    {
                        issues.Add(new UnitShipValidationIssue { IsError = true, Code = "invalid_interior_exit", Message = $"Exit {ex.From}->{ex.To} must declare 2 bidirectional names (found {ex.Names.Count})." });
                    }
                    adj[ex.From].Add(ex.To);
                    adj[ex.To].Add(ex.From);
                }
                if (m.InteriorRooms.Count > 1)
                {
                    string start = null;
                    if (roomSet.Contains(m.InteriorSpace))
                    {
                        start = m.InteriorSpace;
                    }
                    else
                    {
                        for (int i = 0; i < m.InteriorRooms.Count; i++)
                        {
                            if (m.InteriorRooms[i].Kind == "walkable")
                            {
                                start = m.InteriorRooms[i].Id;
                                break;
                            }
                        }
                        if (string.IsNullOrEmpty(start)) start = m.InteriorRooms[0].Id;
                    }
                    var seen = new HashSet<string>(StringComparer.Ordinal) { start };
                    var q = new Queue<string>();
                    q.Enqueue(start);
                    while (q.Count > 0)
                    {
                        string cur = q.Dequeue();
                        foreach (string nxt in adj[cur])
                        {
                            if (seen.Add(nxt)) q.Enqueue(nxt);
                        }
                    }
                    for (int i = 0; i < m.InteriorRooms.Count; i++)
                    {
                        if (m.InteriorRooms[i].Kind == "walkable" && !seen.Contains(m.InteriorRooms[i].Id))
                        {
                            issues.Add(new UnitShipValidationIssue
                            {
                                IsError = false,
                                Code = "unreachable_compartment",
                                Message = $"Compartment {m.InteriorRooms[i].Name} ({m.InteriorRooms[i].Id}) is disconnected from {start}.",
                            });
                        }
                    }
                }
            }
            return issues;
        }

        public static JsonNode AdjustSectionArmor(JsonNode doc, string sectionId, int delta)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            var secArr = def["sections"].AsArray();
            if (secArr == null) return doc;
            for (int i = 0; i < secArr.Count; i++)
            {
                if (secArr[i].Str("id", string.Empty) != sectionId) continue;
                var facets = secArr[i]["facets"].AsArray();
                if (facets == null) return doc;
                for (int j = 0; j < facets.Count; j++)
                {
                    int cur = facets[j].Int("armor", 0);
                    facets[j]["armor"] = JsonNode.FromLong(Math.Max(1, cur + delta));
                }
                return next;
            }
            return doc;
        }

        /// <summary>
        /// A sensor role. A thermal sight carries the thermal channel that every shipped unit with that sight
        /// carries. Without this block the server reads no thermal signature (ComponentRole::Sensor in
        /// crates/tacsim/src/definitions/unit.rs).
        /// </summary>
        public static JsonNode SensorRole(string sensor)
        {
            var role = JsonNode.NewObject();
            role["kind"] = JsonNode.FromString("sensor");
            role["sensor"] = JsonNode.FromString(sensor);
            if (sensor == "tacsim.sensor.thermal_mk1")
            {
                var thermal = JsonNode.NewObject();
                thermal["powered_permille"] = JsonNode.FromLong(650);
                thermal["cold_permille"] = JsonNode.FromLong(120);
                role["thermal"] = thermal;
            }
            return role;
        }

        /// <summary>A power role with every field the loader needs (ComponentRole::Power has no defaults).</summary>
        public static JsonNode PowerRole(string plant)
        {
            var role = JsonNode.NewObject();
            role["kind"] = JsonNode.FromString("power");
            role["plant"] = JsonNode.FromString(plant);
            role["capability"] = JsonNode.FromString("tacsim.power");
            var states = JsonNode.NewArray();
            states.Add(JsonNode.FromString("off"));
            states.Add(JsonNode.FromString("starting"));
            states.Add(JsonNode.FromString("online"));
            role["states"] = states;
            role["initial"] = JsonNode.FromString("off");
            return role;
        }

        public static JsonNode AddComponent(JsonNode doc, string compId, string sectionId, string roleKind, string refId, bool coaxial = false)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            if (!def["components"].IsArray) def["components"] = JsonNode.NewArray();
            var comps = def["components"];

            string effectiveRole = roleKind;
            if (effectiveRole == "sensor" && !string.IsNullOrEmpty(refId))
            {
                if (refId.IndexOf("eccm", StringComparison.OrdinalIgnoreCase) >= 0) effectiveRole = "eccm";
                else if (refId.IndexOf("ecm", StringComparison.OrdinalIgnoreCase) >= 0) effectiveRole = "ecm";
            }

            var role = JsonNode.NewObject();
            role["kind"] = JsonNode.FromString(effectiveRole);
            if (effectiveRole == "weapon")
            {
                role["weapon"] = JsonNode.FromString(refId);
                role["coaxial"] = JsonNode.FromBool(coaxial);
            }
            else if (effectiveRole == "sensor")
            {
                role = SensorRole(refId);
            }
            else if (effectiveRole == "ecm" || effectiveRole == "eccm")
            {
                role["sensor"] = JsonNode.FromString(refId);
            }
            else if (effectiveRole == "core")
            {
                role["core"] = JsonNode.FromString(refId);
            }
            else
            {
                role = PowerRole(refId);
            }

            string baseId = string.IsNullOrWhiteSpace(compId) ? effectiveRole + "_" + (comps.Count + 1) : compId.Trim();
            string uniqueId = baseId;
            int suffix = 2;
            while (HasComponentId(comps, uniqueId))
            {
                uniqueId = (string.IsNullOrWhiteSpace(compId) ? effectiveRole : compId.Trim()) + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }

            var item = JsonNode.NewObject();
            item["id"] = JsonNode.FromString(uniqueId);
            item["section"] = JsonNode.FromString(sectionId);
            item["role"] = role;
            comps.Add(item);

            if (roleKind == "weapon" && refId == "tacsim.weapon.laser_mk1")
            {
                if (!def.ContainsKey("heat_max") || def.Int("heat_max", 0) <= 0)
                    def["heat_max"] = JsonNode.FromLong(100);
                if (!def.ContainsKey("heat_dissipation_per_s") || def.Int("heat_dissipation_per_s", 0) <= 0)
                    def["heat_dissipation_per_s"] = JsonNode.FromLong(10);
            }
            return next;
        }

        public static JsonNode RemoveComponent(JsonNode doc, int index)
        {
            if (doc == null || !doc.IsObject || index < 0) return doc;
            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            var comps = def["components"].AsArray();
            if (comps == null || index >= comps.Count) return doc;
            comps.RemoveAt(index);
            return next;
        }

        public static JsonNode UpdateComponentRef(JsonNode doc, int index, string newRefId)
        {
            if (doc == null || !doc.IsObject || index < 0 || string.IsNullOrWhiteSpace(newRefId)) return doc;
            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            var comps = def["components"].AsArray();
            if (comps == null || index >= comps.Count || !comps[index].IsObject) return doc;
            var role = comps[index]["role"];
            if (!role.IsObject) return doc;

            string clean = newRefId.Trim();
            string kind = role.Str("kind", string.Empty);
            if (kind == "weapon" || role.ContainsKey("weapon"))
            {
                role["weapon"] = JsonNode.FromString(clean);
                if (clean == "tacsim.weapon.laser_mk1")
                {
                    if (!def.ContainsKey("heat_max") || def.Int("heat_max", 0) <= 0)
                        def["heat_max"] = JsonNode.FromLong(100);
                    if (!def.ContainsKey("heat_dissipation_per_s") || def.Int("heat_dissipation_per_s", 0) <= 0)
                        def["heat_dissipation_per_s"] = JsonNode.FromLong(10);
                }
            }
            else if (kind == "sensor")
            {
                if (role.Str("sensor", string.Empty) == clean) return doc;
                // The thermal channel comes and goes with the sight. The rest of the role stays.
                role.RemoveKey("thermal");
                foreach (var kv in SensorRole(clean).AsObject()) role[kv.Key] = kv.Value;
            }
            else if (kind == "ecm" || kind == "eccm" || role.ContainsKey("sensor"))
            {
                role["sensor"] = JsonNode.FromString(clean);
            }
            else if (kind == "core" || role.ContainsKey("core"))
            {
                role["core"] = JsonNode.FromString(clean);
            }
            else if (kind == "power" || role.ContainsKey("plant"))
            {
                role["plant"] = JsonNode.FromString(clean);
            }
            else
            {
                return doc;
            }
            return next;
        }

        public static JsonNode UpdateUnitIdentity(
            JsonNode doc,
            string label = null,
            string unitClass = null,
            int? sensorHeightCm = null,
            int? heatMax = null,
            int? heatDissipationPerS = null,
            string note = null)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            var defObj = def.AsObject();
            if (label != null) defObj["label"] = JsonNode.FromString(label);
            if (unitClass != null) defObj["class"] = JsonNode.FromString(unitClass);
            if (sensorHeightCm.HasValue) defObj["sensor_height_cm"] = JsonNode.FromLong(Math.Max(10, sensorHeightCm.Value));
            if (heatMax.HasValue)
            {
                if (heatMax.Value <= 0) defObj.Remove("heat_max");
                else defObj["heat_max"] = JsonNode.FromLong(heatMax.Value);
            }
            if (heatDissipationPerS.HasValue)
            {
                if (heatDissipationPerS.Value <= 0) defObj.Remove("heat_dissipation_per_s");
                else defObj["heat_dissipation_per_s"] = JsonNode.FromLong(heatDissipationPerS.Value);
            }
            if (note != null) defObj["note"] = JsonNode.FromString(note);
            return next;
        }

        public static JsonNode UpdateSectionArmor(JsonNode doc, string sectionId, string facetId, int armor)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            var secArr = def["sections"].AsArray();
            if (secArr == null) return doc;
            for (int i = 0; i < secArr.Count; i++)
            {
                if (secArr[i].Str("id", string.Empty) != sectionId) continue;
                var facets = secArr[i]["facets"].AsArray();
                if (facets == null) return doc;
                for (int j = 0; j < facets.Count; j++)
                {
                    if (facets[j].Str("id", string.Empty) == facetId)
                    {
                        facets[j]["armor"] = JsonNode.FromLong(Math.Max(1, armor));
                        return next;
                    }
                }
            }
            return doc;
        }

        public static JsonNode UpdateSectionInternals(JsonNode doc, string sectionId, int internals)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            var secArr = def["sections"].AsArray();
            if (secArr == null) return doc;
            for (int i = 0; i < secArr.Count; i++)
            {
                if (secArr[i].Str("id", string.Empty) == sectionId)
                {
                    secArr[i]["internals"] = JsonNode.FromLong(Math.Max(1, internals));
                    return next;
                }
            }
            return doc;
        }

        public static JsonNode UpdateMobility(
            JsonNode doc,
            int? maxSpeedCms = null,
            int? accelCms2 = null,
            int? brakeCms2 = null,
            int? turnRateMdegS = null)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            var mobObj = def["mobility"].AsObject();
            if (mobObj == null) return doc;
            foreach (var kv in mobObj)
            {
                if (!kv.Value.IsObject) continue;
                if (maxSpeedCms.HasValue) kv.Value["max_speed_cms"] = JsonNode.FromLong(Math.Max(0, maxSpeedCms.Value));
                if (accelCms2.HasValue) kv.Value["accel_cms2"] = JsonNode.FromLong(Math.Max(1, accelCms2.Value));
                if (brakeCms2.HasValue) kv.Value["brake_cms2"] = JsonNode.FromLong(Math.Max(1, brakeCms2.Value));
                if (turnRateMdegS.HasValue) kv.Value["turn_rate_mdeg_s"] = JsonNode.FromLong(Math.Max(100, turnRateMdegS.Value));
                return next;
            }
            return doc;
        }

        public static JsonNode UpdateStowageBay(JsonNode doc, string bayId, long? maxMassKg = null, long? maxVolumeL = null)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(bayId)) return doc;
            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            var bay = def["logistics"]["stowage"][bayId];
            if (!bay.IsObject) return doc;
            if (!bay["limits"].IsObject) bay["limits"] = JsonNode.NewObject();
            if (maxMassKg.HasValue) bay["limits"]["si.mass_kg"] = JsonNode.FromLong(Math.Max(0L, maxMassKg.Value));
            if (maxVolumeL.HasValue) bay["limits"]["si.volume_l"] = JsonNode.FromLong(Math.Max(0L, maxVolumeL.Value));
            return next;
        }

        public static JsonNode RemoveInteriorRoom(JsonNode doc, string roomId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(roomId)) return doc;
            if (!TryFindUnitDef(doc, out _, out JsonNode rawDef)) return doc;
            var rawInterior = rawDef["interior"];
            var rawRooms = rawInterior.IsObject ? rawInterior["rooms"].AsArray() : null;
            if (rawRooms == null) return doc;
            bool touched = false;
            for (int i = 0; i < rawRooms.Count && !touched; i++)
                if (rawRooms[i].Str("id", string.Empty) == roomId) touched = true;
            var rawExits = rawInterior["exits"].AsArray();
            if (rawExits != null)
            {
                for (int i = 0; i < rawExits.Count && !touched; i++)
                    if (rawExits[i].Str("from", string.Empty) == roomId || rawExits[i].Str("to", string.Empty) == roomId) touched = true;
            }
            var rawGauges = rawInterior["gauges"].AsObject();
            if (rawGauges != null && !touched)
            {
                foreach (var kv in rawGauges)
                {
                    var gArr = kv.Value.AsArray();
                    if (gArr == null) continue;
                    for (int i = 0; i < gArr.Count; i++)
                    {
                        if (gArr[i].AsString(string.Empty) == roomId) { touched = true; break; }
                    }
                    if (touched) break;
                }
            }
            if (!touched) return doc;

            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            var interior = def["interior"];
            var rooms = interior.IsObject ? interior["rooms"].AsArray() : null;
            if (rooms == null) return doc;
            var keptRooms = JsonNode.NewArray();
            for (int i = 0; i < rooms.Count; i++)
            {
                if (rooms[i].Str("id", string.Empty) != roomId) keptRooms.Add(rooms[i]);
            }
            interior["rooms"] = keptRooms;
            var exits = interior["exits"].AsArray();
            if (exits != null)
            {
                var keptExits = JsonNode.NewArray();
                for (int i = 0; i < exits.Count; i++)
                {
                    if (exits[i].Str("from", string.Empty) != roomId && exits[i].Str("to", string.Empty) != roomId)
                        keptExits.Add(exits[i]);
                }
                interior["exits"] = keptExits;
            }
            var gauges = interior["gauges"].AsObject();
            if (gauges != null)
            {
                var gKeys = new List<string>(gauges.Keys);
                for (int k = 0; k < gKeys.Count; k++)
                {
                    var gArr = gauges[gKeys[k]].AsArray();
                    if (gArr == null) continue;
                    var kept = JsonNode.NewArray();
                    for (int i = 0; i < gArr.Count; i++)
                    {
                        if (gArr[i].AsString(string.Empty) != roomId) kept.Add(gArr[i]);
                    }
                    gauges[gKeys[k]] = kept;
                }
            }
            return next;
        }

        public static string NextUniqueComponentId(JsonNode doc, string basePrefix)
        {
            string clean = string.IsNullOrWhiteSpace(basePrefix) ? "mount" : basePrefix.Trim().ToLowerInvariant();
            JsonNode compsArr = null;
            if (doc != null && doc.IsObject && TryFindUnitDef(doc, out _, out JsonNode def) && def["components"].IsArray)
                compsArr = def["components"];
            int idx = 1;
            while (true)
            {
                string candidate = clean + "_" + idx;
                if (compsArr == null || !HasComponentId(compsArr, candidate))
                    return candidate;
                idx++;
            }
        }

        public static JsonNode ScaleUnitArmor(JsonNode doc, double factor)
        {
            if (doc == null || !doc.IsObject || double.IsNaN(factor) || double.IsInfinity(factor) || factor <= 0.0)
                return doc;
            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            var secArr = def["sections"].AsArray();
            if (secArr == null) return doc;
            bool changed = false;
            for (int i = 0; i < secArr.Count; i++)
            {
                var facets = secArr[i]["facets"].AsArray();
                if (facets == null) continue;
                for (int f = 0; f < facets.Count; f++)
                {
                    if (!facets[f].IsObject) continue;
                    int cur = Math.Max(0, facets[f].Int("armor", 0));
                    int scaled = Math.Max(1, (int)Math.Round(cur * factor, MidpointRounding.AwayFromZero));
                    if (scaled != cur)
                    {
                        facets[f]["armor"] = JsonNode.FromLong(scaled);
                        changed = true;
                    }
                }
            }
            return changed ? next : doc;
        }

        public static JsonNode MirrorSymmetricArmor(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            var secArr = def["sections"].AsArray();
            if (secArr == null) return doc;
            bool changed = false;

            var byId = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            for (int i = 0; i < secArr.Count; i++)
            {
                if (!secArr[i].IsObject) continue;
                string sid = secArr[i].Str("id", string.Empty);
                if (!string.IsNullOrEmpty(sid)) byId[sid] = secArr[i];
                var facets = secArr[i]["facets"].AsArray();
                if (facets == null) continue;
                JsonNode leftF = null;
                JsonNode rightF = null;
                for (int f = 0; f < facets.Count; f++)
                {
                    string fid = facets[f].Str("id", string.Empty);
                    if (fid == "left") leftF = facets[f];
                    else if (fid == "right") rightF = facets[f];
                }
                if (leftF != null && rightF != null)
                {
                    int la = Math.Max(0, leftF.Int("armor", 0));
                    int ra = Math.Max(0, rightF.Int("armor", 0));
                    int mean = Math.Max(1, (int)Math.Round((la + ra) / 2.0, MidpointRounding.AwayFromZero));
                    if (la != mean || ra != mean)
                    {
                        leftF["armor"] = JsonNode.FromLong(mean);
                        rightF["armor"] = JsonNode.FromLong(mean);
                        changed = true;
                    }
                }
            }

            for (int i = 0; i < secArr.Count; i++)
            {
                if (!secArr[i].IsObject) continue;
                string sid = secArr[i].Str("id", string.Empty);
                if (!sid.StartsWith("left_", StringComparison.Ordinal)) continue;
                if (!byId.TryGetValue("right_" + sid.Substring(5), out JsonNode twin)) continue;

                int li = Math.Max(1, secArr[i].Int("internals", 1));
                int ri = Math.Max(1, twin.Int("internals", 1));
                int meanInt = Math.Max(1, (int)Math.Round((li + ri) / 2.0, MidpointRounding.AwayFromZero));
                if (li != meanInt || ri != meanInt)
                {
                    secArr[i]["internals"] = JsonNode.FromLong(meanInt);
                    twin["internals"] = JsonNode.FromLong(meanInt);
                    changed = true;
                }

                var lFacets = secArr[i]["facets"].AsArray();
                var rFacets = twin["facets"].AsArray();
                if (lFacets == null || rFacets == null) continue;
                for (int lf = 0; lf < lFacets.Count; lf++)
                {
                    string fid = lFacets[lf].Str("id", string.Empty);
                    string targetId = fid == "left" ? "right" : (fid == "right" ? "left" : fid);
                    JsonNode rf = null;
                    for (int k = 0; k < rFacets.Count; k++)
                    {
                        if (rFacets[k].Str("id", string.Empty) == targetId)
                        {
                            rf = rFacets[k];
                            break;
                        }
                    }
                    if (rf == null) continue;
                    int la = Math.Max(0, lFacets[lf].Int("armor", 0));
                    int ra = Math.Max(0, rf.Int("armor", 0));
                    int mean = Math.Max(1, (int)Math.Round((la + ra) / 2.0, MidpointRounding.AwayFromZero));
                    if (la != mean || ra != mean)
                    {
                        lFacets[lf]["armor"] = JsonNode.FromLong(mean);
                        rf["armor"] = JsonNode.FromLong(mean);
                        changed = true;
                    }
                }
            }

            return changed ? next : doc;
        }

        private static bool HasComponentId(JsonNode compsArr, string id)
        {
            for (int i = 0; i < compsArr.Count; i++)
            {
                if (compsArr[i].Str("id", string.Empty) == id) return true;
            }
            return false;
        }

        /// <summary>The most berths a hull may have (LogisticsDef::check in crates/tacsim/src/definitions/logistics.rs).</summary>
        public const int MaxBerths = 16;

        /// <summary>Set a hull's berths, and the interior's berths slot, which InteriorDef::check wants equal.</summary>
        public static void SetUnitBerths(JsonNode def, int berths)
        {
            var log = def["logistics"];
            if (!log.IsObject) return;
            long next = Math.Min(MaxBerths, Math.Max(1, berths));
            log["berths"] = JsonNode.FromLong(next);
            var slot = def["interior"]["berths_slot"];
            if (slot.IsObject) slot["maximum_items"] = JsonNode.FromLong(next);
        }

        public static JsonNode UpdateShipDrive(JsonNode doc, double? dryMassT, double? accelMg, double? exhaustKms)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            // Refuse creating an incomplete logistics block on ground combat units lacking logistics (B-76).
            if (!def["logistics"].IsObject) return doc;
            var log = def["logistics"];
            if (dryMassT.HasValue && !double.IsNaN(dryMassT.Value) && !double.IsInfinity(dryMassT.Value))
                log["dry_mass_t"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Round(dryMassT.Value, MidpointRounding.AwayFromZero)));
            bool validAccel = accelMg.HasValue && !double.IsNaN(accelMg.Value) && !double.IsInfinity(accelMg.Value);
            bool validExhaust = exhaustKms.HasValue && !double.IsNaN(exhaustKms.Value) && !double.IsInfinity(exhaustKms.Value);
            // These are a flip drive's figures, and a drive has one law.
            if ((validAccel || validExhaust) && log["drive"].IsObject && !log["drive"]["law"]["coast"].IsObject)
            {
                if (!log["drive"]["law"].IsObject) log["drive"]["law"] = JsonNode.NewObject();
                if (!log["drive"]["law"]["flip"].IsObject) log["drive"]["law"]["flip"] = JsonNode.NewObject();
                var flip = log["drive"]["law"]["flip"];
                if (validAccel) flip["accel_mg"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Round(accelMg.Value, MidpointRounding.AwayFromZero)));
                else if (flip.Long("accel_mg", 0L) < 1L) flip["accel_mg"] = JsonNode.FromLong(1000L);
                if (validExhaust) flip["exhaust_kms"] = JsonNode.FromLong(Math.Max(100L, (long)Math.Round(exhaustKms.Value, MidpointRounding.AwayFromZero)));
                else if (flip.Long("exhaust_kms", 0L) < 1L) flip["exhaust_kms"] = JsonNode.FromLong(26833L);
            }
            return next;
        }

        public static JsonNode AddInteriorRoom(JsonNode doc, string name, string connectFrom, out string roomId)
        {
            roomId = string.Empty;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            // Refuse scaffolding a partial interior on ground units without logistics/interior (B-76).
            if (!def["interior"].IsObject || !def["logistics"].IsObject) return doc;
            var interior = def["interior"];
            if (!interior["rooms"].IsArray) interior["rooms"] = JsonNode.NewArray();
            var rooms = interior["rooms"];

            string slug = TacSimStationLayoutModel.SlugifyToken(name, "compartment");
            roomId = slug;
            int suffix = 2;
            while (HasRoomId(rooms, roomId))
            {
                roomId = slug + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }

            var rm = JsonNode.NewObject();
            rm["id"] = JsonNode.FromString(roomId);
            rm["name"] = JsonNode.FromString(string.IsNullOrWhiteSpace(name) ? "New Compartment" : name.Trim());
            rm["kind"] = JsonNode.FromString("walkable");
            rm["short_desc"] = JsonNode.FromString("A compact shipboard compartment.");
            rm["desc"] = JsonNode.FromString("Welded ribs and cable trays line this shipboard compartment.");
            rm["details"] = JsonNode.NewObject();
            rooms.Add(rm);

            if (!string.IsNullOrEmpty(connectFrom) && HasRoomId(rooms, connectFrom))
            {
                if (!interior["exits"].IsArray) interior["exits"] = JsonNode.NewArray();
                var ex = JsonNode.NewObject();
                ex["from"] = JsonNode.FromString(connectFrom);
                ex["to"] = JsonNode.FromString(roomId);
                string roomLabel = string.IsNullOrWhiteSpace(name) ? roomId : name.Trim();
                var names = JsonNode.NewArray();
                names.Add(JsonNode.FromString($"{roomLabel} <{char.ToUpperInvariant(roomId[0])}>;{roomId}"));
                names.Add(JsonNode.FromString($"{connectFrom} <O>;o;{connectFrom}"));
                ex["names"] = names;
                interior["exits"].Add(ex);
            }
            return next;
        }

        /// <summary>Each preset carries one sight: the server reads only a unit's first sensor component.</summary>
        public static readonly (string Id, string Label, (string Id, string SectionPref, string RoleKind, string RefId, bool Coaxial)[] Components)[] UnitLoadoutPresets =
        {
            (
                "line_brawler",
                "Line Brawler (105mm + Coax)",
                new[]
                {
                    ("main_gun", "turret", "weapon", "tacsim.weapon.cannon_105", false),
                    ("coax_mg", "turret", "weapon", "tacsim.weapon.mg_coax", true),
                    ("optics_vis", "turret", "sensor", "tacsim.sensor.visual_mk1", false),
                    ("core_main", "hull", "core", "tacsim.core.line", false),
                    ("plant_main", "hull", "power", "tacsim.plant.vehicle_mk1", false),
                }
            ),
            (
                "aa_escort",
                "Autocannon Escort (Twin 30mm + ECCM)",
                new[]
                {
                    ("ac_port", "turret", "weapon", "tacsim.weapon.autocannon_30", false),
                    ("ac_stbd", "turret", "weapon", "tacsim.weapon.autocannon_30", false),
                    ("optics_ir", "turret", "sensor", "tacsim.sensor.thermal_mk1", false),
                    ("eccm_pod", "hull", "eccm", "tacsim.sensor.eccm_mk1", false),
                    ("core_main", "hull", "core", "tacsim.core.line", false),
                    ("plant_main", "hull", "power", "tacsim.plant.vehicle_mk1", false),
                }
            ),
            (
                "ew_recon",
                "EW Recon Scout (ECM + ECCM + 30mm)",
                new[]
                {
                    ("ac_main", "turret", "weapon", "tacsim.weapon.autocannon_30", false),
                    ("optics_vis", "turret", "sensor", "tacsim.sensor.visual_mk1", false),
                    ("ecm_jammer", "hull", "ecm", "tacsim.sensor.ecm_mk1", false),
                    ("eccm_filter", "hull", "eccm", "tacsim.sensor.eccm_mk1", false),
                    ("core_cmd", "hull", "core", "tacsim.core.command", false),
                    ("plant_lt", "hull", "power", "tacsim.plant.light_mk1", false),
                }
            ),
            (
                "beam_skirmisher",
                "Pulse Laser Skirmisher (Twin Laser)",
                new[]
                {
                    ("laser_l", "turret", "weapon", "tacsim.weapon.laser_mk1", false),
                    ("laser_r", "turret", "weapon", "tacsim.weapon.laser_mk1", false),
                    ("optics_ir", "turret", "sensor", "tacsim.sensor.thermal_mk1", false),
                    ("core_main", "hull", "core", "tacsim.core.line", false),
                    ("plant_wlk", "hull", "power", "tacsim.plant.walker_mk1", false),
                }
            ),
            (
                "missile_support",
                "Long-Range Missile Support (LRM + Coax)",
                new[]
                {
                    ("lrm_rack", "turret", "weapon", "tacsim.weapon.missile_lr", false),
                    ("coax_mg", "turret", "weapon", "tacsim.weapon.mg_coax", true),
                    ("optics_ir", "turret", "sensor", "tacsim.sensor.thermal_mk1", false),
                    ("eccm_pod", "hull", "eccm", "tacsim.sensor.eccm_mk1", false),
                    ("core_main", "hull", "core", "tacsim.core.line", false),
                    ("plant_main", "hull", "power", "tacsim.plant.vehicle_mk1", false),
                }
            ),
        };

        public static JsonNode ApplyUnitLoadoutPreset(JsonNode doc, string presetId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(presetId)) return doc;
            (string Id, string Label, (string Id, string SectionPref, string RoleKind, string RefId, bool Coaxial)[] Components) preset = default;
            bool foundPreset = false;
            for (int i = 0; i < UnitLoadoutPresets.Length; i++)
            {
                if (string.Equals(UnitLoadoutPresets[i].Id, presetId, StringComparison.Ordinal))
                {
                    preset = UnitLoadoutPresets[i];
                    foundPreset = true;
                    break;
                }
            }
            if (!foundPreset) return doc;
            var model = Parse(doc);
            if (model == null || model.Sections.Count == 0 || !TakesGroundLoadout(model)) return doc;

            string hullSec = model.Sections[0].Id;
            for (int i = 0; i < model.Sections.Count; i++)
            {
                string sid = model.Sections[i].Id;
                if (sid == "hull" || sid == "torso" || sid == "chassis") { hullSec = sid; break; }
            }
            string turretSec = hullSec;
            for (int i = 0; i < model.Sections.Count; i++)
            {
                string sid = model.Sections[i].Id;
                if (sid == "turret" || sid == "head" || sid == "upper") { turretSec = sid; break; }
            }

            var cleared = doc.Clone();
            if (!TryFindUnitDef(cleared, out _, out JsonNode def)) return doc;
            def["components"] = JsonNode.NewArray();

            JsonNode cur = cleared;
            for (int i = 0; i < preset.Components.Length; i++)
            {
                var spec = preset.Components[i];
                string sec = spec.SectionPref == "turret" ? turretSec : hullSec;
                cur = AddComponent(cur, spec.Id, sec, spec.RoleKind, spec.RefId, spec.Coaxial);
            }
            return cur;
        }

        public static JsonNode ApplyArmorDistributionProfile(JsonNode doc, string profileId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(profileId)) return doc;
            int wFront, wLeft, wRight, wRear, wTop, wBottom;
            switch (profileId.Trim())
            {
                case "frontal_assault":
                    wFront = 45; wLeft = 17; wRight = 17; wRear = 11; wTop = 10; wBottom = 10;
                    break;
                case "balanced_line":
                    wFront = 32; wLeft = 20; wRight = 20; wRear = 16; wTop = 12; wBottom = 12;
                    break;
                case "flank_escort":
                    wFront = 24; wLeft = 26; wRight = 26; wRear = 14; wTop = 10; wBottom = 10;
                    break;
                case "all_round_brawler":
                    wFront = 25; wLeft = 25; wRight = 25; wRear = 25; wTop = 15; wBottom = 15;
                    break;
                default:
                    return doc;
            }

            int WeightFor(string fid)
            {
                switch ((fid ?? string.Empty).ToLowerInvariant())
                {
                    case "front": return wFront;
                    case "left": return wLeft;
                    case "right": return wRight;
                    case "rear": return wRear;
                    case "top": return wTop;
                    case "bottom": return wBottom;
                    default: return 15;
                }
            }

            var next = doc.Clone();
            if (!TryFindUnitDef(next, out _, out JsonNode def)) return doc;
            var sections = def["sections"].AsArray();
            if (sections == null) return doc;

            bool changed = false;
            for (int s = 0; s < sections.Count; s++)
            {
                var sec = sections[s];
                var facetsArr = sec.IsObject ? sec["facets"].AsArray() : null;
                if (facetsArr == null || facetsArr.Count == 0) continue;

                var facets = new List<JsonNode>();
                for (int i = 0; i < facetsArr.Count; i++)
                    if (facetsArr[i].IsObject) facets.Add(facetsArr[i]);
                if (facets.Count == 0) continue;

                long total = 0;
                var weights = new int[facets.Count];
                long weightSum = 0;
                for (int i = 0; i < facets.Count; i++)
                {
                    total += Math.Max(0L, (long)Math.Round(facets[i].Double("armor", 0.0), MidpointRounding.AwayFromZero));
                    int w = WeightFor(facets[i].Str("id", string.Empty));
                    weights[i] = w;
                    weightSum += w;
                }
                // The loader refuses a facet below 1, so a budget too small for that is left as it is.
                if (total < facets.Count || weightSum <= 0) continue;

                var alloc = new long[facets.Count];
                var rems = new List<(int idx, long rem)>(facets.Count);
                long assigned = 0;
                for (int i = 0; i < facets.Count; i++)
                {
                    long prod = total * weights[i];
                    long b = prod / weightSum;
                    alloc[i] = b;
                    assigned += b;
                    rems.Add((i, prod % weightSum));
                }
                rems.Sort((a, b) => b.rem != a.rem ? b.rem.CompareTo(a.rem) : a.idx.CompareTo(b.idx));
                long leftover = total - assigned;
                for (int k = 0; k < leftover && k < rems.Count; k++)
                    alloc[rems[k].idx] += 1;

                int leftIdx = -1, rightIdx = -1, frontIdx = -1, otherIdx = -1;
                for (int i = 0; i < facets.Count; i++)
                {
                    string fid = facets[i].Str("id", string.Empty).ToLowerInvariant();
                    if (fid == "left") leftIdx = i;
                    else if (fid == "right") rightIdx = i;
                    else
                    {
                        if (fid == "front") frontIdx = i;
                        if (otherIdx < 0) otherIdx = i;
                    }
                }
                if (leftIdx >= 0 && rightIdx >= 0 && weights[leftIdx] == weights[rightIdx] && alloc[leftIdx] == alloc[rightIdx] + 1)
                {
                    int sinkIdx = frontIdx >= 0 ? frontIdx : otherIdx;
                    if (sinkIdx >= 0)
                    {
                        alloc[leftIdx] -= 1;
                        alloc[sinkIdx] += 1;
                    }
                }

                // Give each empty facet 1 from the thickest one.
                for (int i = 0; i < alloc.Length; i++)
                {
                    if (alloc[i] >= 1) continue;
                    int thickest = 0;
                    for (int k = 1; k < alloc.Length; k++)
                        if (alloc[k] > alloc[thickest]) thickest = k;
                    alloc[thickest] -= 1;
                    alloc[i] = 1;
                }

                for (int i = 0; i < facets.Count; i++)
                {
                    long cur = Math.Max(0L, (long)Math.Round(facets[i].Double("armor", 0.0), MidpointRounding.AwayFromZero));
                    if (cur != alloc[i])
                    {
                        facets[i]["armor"] = JsonNode.FromLong(alloc[i]);
                        changed = true;
                    }
                }
            }
            return changed ? next : doc;
        }

        private static bool HasRoomId(JsonNode roomsArr, string id)
        {
            for (int i = 0; i < roomsArr.Count; i++)
            {
                if (roomsArr[i].Str("id", string.Empty) == id) return true;
            }
            return false;
        }

        internal static bool TryFindUnitDef(JsonNode root, out string unitId, out JsonNode def)
        {
            unitId = string.Empty;
            def = null;
            var entries = root["entries"].AsObject();
            if (entries == null) return false;
            foreach (var kv in entries)
            {
                if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "unit" && kv.Value["def"].IsObject)
                {
                    unitId = kv.Key;
                    def = kv.Value["def"];
                    return true;
                }
            }
            return false;
        }
    }
}
