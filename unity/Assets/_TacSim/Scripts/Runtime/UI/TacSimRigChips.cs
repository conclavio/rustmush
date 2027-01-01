using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The rigs of the ship, from two on: two in a row. Each says by itself what it does and whether it needs the player, and none is pointed out as the next one
    /// to look at. A press looks at that rig and sends no order.
    /// </summary>
    internal sealed class TacSimRigChips : ITacSimGroundCard
    {
        internal const string Name = "GroundRigs", ChipName = "GroundRig_";
        private const float Between = 6f;
        private const int InRow = 2;

        private readonly TacSimHudController _hud;
        private readonly TacSimGround _ground;
        private readonly Font _font;
        private readonly RectTransform _root;
        private readonly CanvasGroup _fade;
        private readonly SortedDictionary<int, TacSimRigChip> _chips = new SortedDictionary<int, TacSimRigChip>();

        internal TacSimRigChips(TacSimHudController hud, TacSimGround ground, Font font)
        {
            (_hud, _ground, _font) = (hud, ground, font);
            _root = TacSimKitChoices.Root(ground.Into(TacSimGroundPlace.Chips), Name);
            _fade = _root.gameObject.AddComponent<CanvasGroup>();
            TacSimKitWords.Switch(_root, false);
        }

        /// <summary>The rigs of the map, and before the first one those that the room has told of.</summary>
        private int[] Slots() => (_ground.Site != null ? _ground.Site.Rigs.Select(rig => rig.Slot) : _hud.Trade?.Rigs.Rigs.Select(rig => rig.Slot) ?? Enumerable.Empty<int>()).Distinct().OrderBy(slot => slot).ToArray();

        public bool Grows => false;
        public float Least(float width) => High(width);

        public float High(float width)
        {
            int rows = Slots() is { Length: > 1 } slots ? (slots.Length + InRow - 1) / InRow : 0;
            return rows == 0 ? 0f : rows * (TacSimRigChip.Height + Between) - Between;
        }

        public void Draw(Rect at)
        {
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            // The newest answer had no map, so what stands here is of an older one.
            _fade.alpha = _ground.Refused != null && _ground.Site != null ? TacSimKitRows.OldAlpha : 1f;
            var slots = Slots();
            foreach (var chip in _chips.Where(one => !slots.Contains(one.Key))) TacSimKitWords.Switch(chip.Value.Root, false);
            for (int i = 0; i < slots.Length; i++)
            {
                int slot = slots[i];
                if (!_chips.TryGetValue(slot, out var chip)) _chips[slot] = chip = new TacSimRigChip(_root, ChipName + slot, _font, () => _ground.Acts.Press(_ground.Pick(slot)));
                TacSimKitWords.Switch(chip.Root, true);
                var rig = _ground.RigNow(slot);
                chip.Show($"Rig {slot}", TacSimGroundWords.Chip(rig), rig.Row?.ChargePct, slot == _ground.Slot, _ground.Pick(slot).Reason != null, TacSimRigChip.Width);
                chip.Root.anchoredPosition = new Vector2(i % InRow * (TacSimRigChip.Width + Between), -(i / InRow) * (TacSimRigChip.Height + Between));
            }
        }

        internal TacSimRigChip ChipOf(int slot) => _chips.TryGetValue(slot, out var chip) ? chip : null;

        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public void Follow() { }
        public bool Leaves() => false;
        public void Reset() { }
        public string Words => string.Join("\n", _chips.Values.Where(chip => chip.Root.gameObject.activeSelf).Select(chip => chip.Says));
    }
}
