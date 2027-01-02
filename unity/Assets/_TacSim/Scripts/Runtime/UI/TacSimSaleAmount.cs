using System;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The amount before the act of a row: one less, the number, one more. It has one size, and stands at one place in all rows, so that a
    /// press on + never moves what lies under the mouse. A press on the number is for the owner, which puts a field there.
    /// </summary>
    internal sealed class TacSimSaleAmount : ITacSimKitPart
    {
        internal const float High = TacSimKitStepper.High;
        /// <summary>The names in the scene of its three buttons.</summary>
        internal const string LessName = "AmountLess", NumberName = "AmountNumber", MoreName = "AmountMore";

        private readonly TacSimKitStepper _box;
        private TacSimSaleAmountOf? _shows;

        /// <param name="set">The player picks this amount for the row with this key.</param>
        /// <param name="type">The player wants to type one.</param>
        internal TacSimSaleAmount(Transform into, Font font, Action<string, int> set, Action<string> type) => _box = new TacSimKitStepper(into, "SaleAmount", font, step =>
        {
            if (!(_shows is { } shown)) return;
            if (step == 0) type(shown.Key);
            else set(shown.Key, Within(shown, shown.Value + step));
        });

        /// <summary>From a lot that is more than has room, one press leads to the most that does.</summary>
        private static int Within(TacSimSaleAmountOf shown, int amount) => Mathf.Clamp(amount, 1, shown.Most);

        public RectTransform Root => _box.Root;
        public float Width => TacSimKitStepper.Wide;
        internal bool IsShown => _shows != null;
        /// <summary>The number as it stands there.</summary>
        internal string Says => _box.Says;

        public void Show(object what)
        {
            _shows = what as TacSimSaleAmountOf?;
            TacSimKitWords.Switch(Root, _shows != null);
            if (_shows is { } shown) _box.Show(shown.Value, shown.Most);
        }
    }
}
