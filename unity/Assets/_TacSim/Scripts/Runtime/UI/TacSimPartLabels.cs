using System;
using System.Collections.Generic;

namespace TacSim.UI
{
    /// <summary>
    /// Plain names of the sections, parts and mounts of a hull, whose ids are all that the server sends. One that is not here reads as its id without
    /// its underscores and dots, so that a new part of the content still has a name.
    /// </summary>
    internal static class TacSimPartLabels
    {
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["power"] = "power plant", ["power_plant"] = "power plant", ["core_unit"] = "core", ["visual_sensor"] = "visual sight", ["thermal_sensor"] = "thermal sight", ["main_sensor"] = "main sensor",
            ["ecm_pod"] = "ECM pod", ["eccm_pod"] = "ECCM pod", ["primary_weapon"] = "main mount", ["missiles"] = "missile rack",
            ["pdc_dorsal"] = "upper point-defense guns", ["pdc_ventral"] = "lower point-defense guns", ["pdc_port"] = "port point-defense guns", ["pdc_stbd"] = "starboard point-defense guns",
            ["laser_dorsal"] = "upper laser", ["laser_ventral"] = "lower laser", ["torp_bow"] = "bow torpedo tubes", ["rail_spinal"] = "spinal gun", ["decoys"] = "decoys",
            ["PdcOffline"] = "point defense", ["SensorDegraded"] = "sensors",
        };

        /// <summary>`left track`, for a place within a sentence.</summary>
        internal static string Of(string id)
        {
            if (string.IsNullOrEmpty(id)) return TacSimFeedWords.Unknown;
            return Names.TryGetValue(id, out string name) ? name : id.Replace('_', ' ').Replace('.', ' ');
        }

        /// <summary>`Left track`.</summary>
        internal static string Name(string id) => TacSimFeedWords.Capital(Of(id));
    }
}
