using System.Linq;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The slots of a rig in the foot of the ground, and the keys 1 to 6. What is in them is worked out in <see cref="TacSimRigSlots"/>.</summary>
    internal sealed class TacSimRigSlotsView : ITacSimGroundPart, ITacSimGroundKeys
    {
        private readonly TacSimGround _ground;
        private readonly TacSimSlotBar _bar;

        internal TacSimRigSlotsView(TacSimGround ground, Font font)
        {
            _ground = ground;
            _bar = new TacSimSlotBar(ground.Into(TacSimGroundPlace.Slots), font, ground.Acts);
            SetShown(false);
        }

        internal TacSimSlotBar Bar => _bar;

        public void Draw(Rect at)
        {
            _bar.Show(TacSimRigSlots.Of(_ground));
            TacSimKitWords.Stand(_bar.Root, at.x, at.y, at.width, at.height);
        }

        public void SetShown(bool on) => TacSimKitWords.Switch(_bar.Root, on);
        public void Follow() { }
        public bool Leaves() => false;
        public void Reset() { }

        /// <summary>A key does what its slot shows. When that is another act since the last draw, the player has not seen it yet, so nothing goes and the slot is drawn.</summary>
        public bool Press(int number)
        {
            var now = TacSimRigSlots.Of(_ground);
            if (number < 1 || number > now.Count || number > _bar.Slots.Count) return false;
            var (shown, act) = (_bar.Slots[number - 1].Act, now[number - 1].Act);
            if (shown.Id == act.Id && shown.Command == act.Command && shown.IsOn == act.IsOn) return _bar.Press(number);
            _ground.Touch();
            return false;
        }

        /// <summary>A line each: the key, the name, what stands under it, and whether it is off.</summary>
        public string Words => _bar.Words;
    }
}
