using System.Collections.Generic;
using System.Linq;
using TacSim.Core;

namespace TacSim.World
{
    /// <summary>
    /// What this client knows of the rigs of the ship where the player is aboard. A room frame says where each one is, to
    /// whoever commands her, and replaces what was known. A later `tv.status` says it of one of them. Only the map of a site
    /// says that a scan, a sounding or an unloading has begun.
    /// </summary>
    public sealed class TacSimRigBoard
    {
        public sealed class Rig
        {
            public int Slot;
            /// <summary>`bay`, `out`, `held` or `parked`.</summary>
            public string State = string.Empty;
            /// <summary>What it does now, in the server's word, or nothing.</summary>
            public string Act = string.Empty;
            /// <summary>When that ends, by the clock of the game.</summary>
            public long? DueIc;
            /// <summary>What it did last, once that has ended.</summary>
            public string LastAct = string.Empty;

            public bool InBay => State == "bay";
        }

        private readonly SortedDictionary<int, Rig> _rigs = new SortedDictionary<int, Rig>();

        /// <summary>Whether anybody has said. While nobody has, a client says nothing about rigs.</summary>
        public bool IsKnown { get; private set; }
        /// <summary>By slot.</summary>
        public IEnumerable<Rig> Rigs => _rigs.Values;
        public bool NoneAboard => IsKnown && _rigs.Count == 0;
        /// <summary>The one to bring home: the lowest that can drive, else the lowest that is held or parked. Null while each is in the bay.</summary>
        public Rig ToRecover => Rigs.FirstOrDefault(rig => rig.State == "out") ?? Rigs.FirstOrDefault(rig => !rig.InBay);

        /// <summary>The rigs of a room frame, or null when the frame does not say.</summary>
        public void ReadRoom(IReadOnlyList<(int Slot, string State)> rigs)
        {
            IsKnown = rigs != null;
            foreach (int slot in _rigs.Keys.Where(slot => rigs == null || rigs.All(rig => rig.Slot != slot)).ToList()) _rigs.Remove(slot);
            if (rigs == null) return;
            // The room does not say what a rig does, so what is known of that stays.
            foreach (var (slot, state) in rigs) Of(slot).State = state;
        }

        /// <summary>The `rig` of a `tv.status` frame.</summary>
        public void ReadStatus(JsonNode rig)
        {
            string state = rig.Str("state", string.Empty);
            if (state.Length == 0) return;
            IsKnown = true;
            var of = Of(rig.Int("slot", 0));
            of.State = state;
            ReadAct(of, rig);
        }

        /// <summary>The `site.rigs` of a `site.map` frame: what each rig does now. It does not say where a rig is that is not known.</summary>
        public void ReadMap(IEnumerable<JsonNode> rows)
        {
            foreach (var row in rows)
                if (_rigs.TryGetValue(row.Int("slot", 0), out var rig)) ReadAct(rig, row);
        }

        private static void ReadAct(Rig of, JsonNode rig)
        {
            var act = rig["act"].IsObject ? rig["act"] : rig["run"];
            // A rig with ore that came into the bay unloads next, and she does not lift before that.
            string kind = rig["act"].IsObject ? act.Str("kind", string.Empty) : act.IsObject ? "mine" : rig.Str("queued", string.Empty).Length > 0 ? "unload" : string.Empty;
            if (of.Act.Length > 0 && kind != of.Act) of.LastAct = of.Act;
            of.Act = kind;
            of.DueIc = act.IsObject && act["due_ic"].IsNumber ? act.Long("due_ic") : (long?)null;
        }

        private Rig Of(int slot)
        {
            if (!_rigs.TryGetValue(slot, out var rig)) _rigs[slot] = rig = new Rig { Slot = slot };
            return rig;
        }
    }

    /// <summary>What was read of one ore at the site: the nearest place for a drive, seen from the rig.</summary>
    public readonly struct TacSimSiteReading
    {
        public readonly string Target;
        public readonly int Metres;

        public TacSimSiteReading(string target, int metres)
        {
            Target = target;
            Metres = metres;
        }

        /// <summary>A pocket is named with a number, as `C117`. A scan alone reads fields.</summary>
        public static bool IsPocket(string target) => target.Length > 0 && char.IsDigit(target[target.Length - 1]);

        /// <summary>How near the middle of a field or of a pocket a rig stands on it.</summary>
        private const int FieldMetres = 40;
        public const int PocketMetres = 10;
        public bool IsHere => Metres <= (IsPocket(Target) ? PocketMetres : FieldMetres);
    }

    /// <summary>What the map of a site says of one ore, seen from the rig of a slot.</summary>
    public sealed class TacSimSiteReadings
    {
        public readonly int Slot;
        /// <summary>The best grade, and the nearest of those.</summary>
        public readonly TacSimSiteReading? Best;
        public readonly TacSimSiteReading? NearestPocket;

        public TacSimSiteReadings(int slot, TacSimSiteReading? best, TacSimSiteReading? nearestPocket)
        {
            Slot = slot;
            Best = best;
            NearestPocket = nearestPocket;
        }
    }
}
