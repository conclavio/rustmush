using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Character;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The slots of a fight: the guns on 1 to 3 in the order of the first frame, then the acts that have a letter, and the way out. Plain data, out of
    /// <see cref="TacSimFight"/>.
    /// </summary>
    internal static class TacSimFightSlots
    {
        /// <summary>The widths of eight slots on 720, measured with the real letters by the longest words of each. They fill it to the pixel.</summary>
        internal static readonly float[] Shares = { 92f, 92f, 112f, 71f, 91f, 88f, 77f, 62f };
        private const float Short = 92f, Long = 112f;
        private const int LongName = 8, FirstLetter = 3, Most = 3;

        internal static IReadOnlyList<TacSimSlot> Of(TacSimFight fight, string camera, string optics)
        {
            var slots = new List<TacSimSlot>();
            for (int n = 1; n <= Most && fight.Gun(n) is { } gun; n++) slots.Add(new TacSimSlot { Act = fight.Shoot(n), Second = UnderGun(gun, fight.State.Power == TacSimFightPower.Online), Share = IsLong(gun) ? Long : Short });
            var exit = fight.Exit;
            // It has no key, and the bar would give it the number of its slot.
            exit.Cap = string.Empty;
            var rest = new[] { (fight.Scan, TacSimFightWords.LogSays), (fight.Gate, UnderGate(fight.Frame, fight.State.Guns.Count > 0)), (fight.Camera, camera), (fight.Optics, optics), (exit, fight.State.Where == TacSimFightWhere.Field ? "no pod" : fight.ExitMeans) };
            for (int i = 0; i < rest.Length; i++) slots.Add(new TacSimSlot { Act = rest[i].Item1, Second = rest[i].Item2, Share = Shares[FirstLetter + i] });
            return slots;
        }

        private static bool IsLong(TacSimGunNow gun) => gun.Id.Length > LongName;

        /// <summary>
        /// The rounds and the one word that holds the gun back. The main gun has `Space` there: in the place of `ready`, and behind a word. There is no room for all three,
        /// so the rounds give way, which stand under the pointer, and `Space` gives way to the seconds and to the longest word.
        /// </summary>
        internal static string UnderGun(TacSimGunNow gun, bool hasPower)
        {
            string word = TacSimFightWords.Word(gun), rounds = gun.Gun?.RoundsMax > 0 ? $"{gun.Gun.Rounds}" : null;
            string Joined(string first, string then) => first == null ? then : $"{first} · {then}";
            switch (gun.Word)
            {
                case TacSimGunWord.Lost: return word;
                case TacSimGunWord.Loads: return Joined(rounds, word);
                case TacSimGunWord.OutOfReach: return IsLong(gun) ? Joined(rounds, word) : word;
                case TacSimGunWord.Empty:
                case TacSimGunWord.TooHot: return gun.IsMain ? $"{word} · Space" : word;
                // Without power it is loaded and not ready.
                default: return !hasPower ? rounds == null ? "loaded" : $"{rounds} of {gun.Gun.RoundsMax}" : Joined(rounds, gun.IsMain ? "Space" : word);
            }
        }

        /// <summary>What the switch does now to the player's own rules. A shot of the hand goes out either way.</summary>
        /// <param name="hadGuns">The machine has slots for guns, also when all of them are shot off.</param>
        internal static string UnderGate(TacSimFightFrame frame, bool hadGuns = false) => frame?.FireIsFree == null ? string.Empty
            : frame.Guns.Count == 0 ? hadGuns ? "all lost" : "no guns" : UnderGate(frame.FireIsFree == true, frame.Rules.Count(rule => rule.Fires));

        internal static string UnderGate(bool isFree, int rules)
        {
            if (rules == 0) return isFree ? "fire is free" : "fire is held";
            return $"{TacSimFightWords.Count(rules, "rule")} {(isFree ? "fire" : "wait")}{(rules == 1 ? "s" : string.Empty)}";
        }

        /// <summary>What stands under the pointer on a slot: the full load of a gun, and why an act is off. Null for nothing.</summary>
        internal static string Hint(TacSimFight fight, string id)
        {
            for (int n = 1; n <= Most && fight.Gun(n) is { } gun; n++)
            {
                if (fight.Shoot(n) is not { } shot || shot.Id != id) continue;
                string load = gun.Gun?.RoundsMax > 0 ? $"{TacSimFightWords.Gun(gun.Id)}: {gun.Gun.Rounds} of {gun.Gun.RoundsMax} rounds." : null;
                return string.Join(" ", new[] { load, shot.Reason?.TrimEnd('.') is { } why ? $"{why}." : null, gun.IsMain ? "Space fires it too." : null }.Where(words => words != null));
            }
            return new[] { fight.Scan, fight.Gate, fight.Exit }.FirstOrDefault(act => act.Id == id)?.Reason;
        }

        internal static string WordOf(CameraRigMode mode) => mode switch { CameraRigMode.GroundVehicleCupola => "cupola", CameraRigMode.GroundVehicleOverhead => "overhead", _ => "chase" };
        internal static string Zoom(float times) => string.Format(CultureInfo.InvariantCulture, "{0:0.#}x", times);
    }

    /// <summary>The slots on the screen, in the foot of a fight.</summary>
    internal sealed class TacSimFightSlotsView : ITacSimGroundPart
    {
        private readonly TacSimHudController _hud;
        private readonly TacSimFight _fight;
        private string _pointed;
        private (string Camera, string Optics) _drawn;

        internal TacSimFightSlotsView(TacSimHudController hud, TacSimFight fight, Font font)
        {
            (_hud, _fight) = (hud, fight);
            Bar = new TacSimSlotBar(fight.Into(TacSimFightPlace.Slots), font, fight.Acts, isTight: true);
            Bar.OnPointed += Point;
            fight.OnFired += gun => Bar.Flash(TacSimFight.GunId + gun);
            SetShown(false);
        }

        internal TacSimSlotBar Bar { get; }

        private (string, string) SeenBy => _hud.DisplayOptions?.CameraRig is { } rig && rig != null ? (TacSimFightSlots.WordOf(rig.Mode), TacSimFightSlots.Zoom(rig.ArenaOpticsMagnification)) : (string.Empty, string.Empty);

        private void Point(string id)
        {
            _pointed = id;
            _fight.Hint = id == null ? null : () => TacSimFightSlots.Hint(_fight, _pointed);
        }

        public void Draw(Rect at)
        {
            _drawn = SeenBy;
            Bar.Show(TacSimFightSlots.Of(_fight, _drawn.Camera, _drawn.Optics));
            TacSimKitWords.Stand(Bar.Root, at.x, at.y, at.width, at.height);
        }

        public void SetShown(bool on) => TacSimKitWords.Switch(Bar.Root, on);

        /// <summary>The camera goes its own way: a key, the wheel and a replay change it.</summary>
        public void Follow()
        {
            if (_drawn != SeenBy) _fight.Touch();
        }

        public bool Leaves() => false;
        public void Reset() => _pointed = null;
        public string Words => Bar.Words;
    }
}
