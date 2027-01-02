using System.Collections.Generic;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// The machine that the player has in a fight, as the page `Rigs` shows it: what it is, the rounds of each gun, and the heat of one that has any. It says
    /// nothing of a target, of a chance or of what to do. It is the one place where the dossier reads the fight.
    /// </summary>
    internal sealed class TacSimDossierUnit
    {
        /// <summary>`RA · Mk2 biped`.</summary>
        internal string Name { get; private set; } = string.Empty;
        /// <summary>Each gun with its load. Empty for a machine without one.</summary>
        internal IReadOnlyList<(string Name, string Load)> Guns { get; private set; } = System.Array.Empty<(string, string)>();
        /// <summary>Null for a machine that has no heat, and while nobody told it.</summary>
        internal (int Now, int Most)? Heat { get; private set; }

        /// <summary>All of it in one line, to see whether the page has to be drawn again.</summary>
        internal string Reads => $"{Name}|{string.Join("|", Guns.Select(gun => $"{gun.Name} {gun.Load}"))}|{Heat}";

        /// <summary>Null while the player is in no fight. A replay and the view of somebody else's match are none.</summary>
        internal static TacSimDossierUnit Of(TacSimHudController hud) => hud.Overlays != null && hud.Overlays.IsArenaLiveCombatActive && hud.Fight?.Frame is { } frame ? Of(frame) : null;

        internal static TacSimDossierUnit Of(TacSimFightFrame frame) =>
            Made(frame.Callsign, frame.UnitType, frame.Guns.Select(gun => (gun.Id, gun.Rounds, gun.RoundsMax)), frame.Heat is { } heat ? (heat.Now, heat.Most) : ((int, int)?)null);

        /// <param name="guns">The id of each, with what is left in it and what it takes. Null for what nobody told.</param>
        internal static TacSimDossierUnit Made(string callsign, string unitType, IEnumerable<(string Id, int? Left, int? Most)> guns, (int Now, int Most)? heat) => new TacSimDossierUnit
        {
            Name = string.Join(" · ", new[] { callsign, MachineOf(unitType) }.Where(words => !string.IsNullOrEmpty(words))),
            Guns = guns.Select(gun => (TacSimFeedWords.Capital((gun.Id ?? string.Empty).Replace('_', ' ')), LoadOf(gun.Id, gun.Left, gun.Most))).ToList(),
            Heat = heat,
        };

        /// <summary>`22 of 24 rounds`. The load of a laser is no rounds.</summary>
        private static string LoadOf(string id, int? left, int? most)
        {
            if (left == null) return TacSimFeedWords.Unknown;
            string figures = most is { } all ? $"{TacSimTradeWords.Count(left.Value)} of {TacSimTradeWords.Count(all)}" : TacSimTradeWords.Count(left.Value);
            return id != null && id.Contains("laser") ? figures : $"{figures} rounds";
        }

        private static string MachineOf(string unitType)
        {
            string id = unitType ?? string.Empty;
            id = id.Substring(id.LastIndexOf('.') + 1);
            return TacSimReference.At("units").ContainsKey(id) ? TacSimReference.Text("units", id, "label") : id.Replace('_', ' ');
        }
    }
}
