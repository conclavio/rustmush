using System;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>What stands in the box of a row: how much of which good, and the most that can move.</summary>
    internal readonly struct TacSimMoveAmountOf : IEquatable<TacSimMoveAmountOf>
    {
        internal readonly string Id;
        internal readonly int Value, Most;

        internal TacSimMoveAmountOf(string id, int value, int most) => (Id, Value, Most) = (id, value, most);

        public bool Equals(TacSimMoveAmountOf other) => Id == other.Id && Value == other.Value && Most == other.Most;
        public override bool Equals(object other) => other is TacSimMoveAmountOf one && Equals(one);
        public override int GetHashCode() => (Id, Value, Most).GetHashCode();
    }

    /// <summary>The box for an amount (<see cref="TacSimKitAmount"/>) as the part of a table. With each key the button beside it reads the amount that stands there.</summary>
    internal sealed class TacSimMoveAmount : ITacSimKitPart
    {
        internal const string Name = "CargoAmount";

        /// <param name="set">The player picks this amount for the row with this id.</param>
        internal TacSimMoveAmount(Transform into, Font font, Action<string, int> set)
        {
            Box = new TacSimKitAmount(into, Name, font, set);
            Box.OnTyped += set;
        }

        internal TacSimKitAmount Box { get; }
        public RectTransform Root => Box.Root;
        public float Width => TacSimKitAmount.Wide;

        public void Show(object what)
        {
            var shown = what as TacSimMoveAmountOf?;
            TacSimKitWords.Switch(Root, shown != null);
            if (shown is { } now) Box.Show(now.Id, now.Value, now.Most);
            else Box.Drop();
        }
    }
}
