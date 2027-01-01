using TacSim.Space;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The wreck that hangs on the ship: one row that says where it is, and the acts for it at the foot of the panel. Every panel of the helm has it
    /// while the cockpit tells of a wreck on the line or in the collar, since a tow goes on from one flight to the next.
    /// </summary>
    internal sealed class TacSimHelmTow
    {
        internal const string LetGoId = "helm:let-go", TowId = "helm:tow", LetGoLine = "+helm/tow release", TowLine = "+helm/tow";
        internal const string AlsoClaims = "If somebody else holds its title, this also files your salvage claim, unless you tow it for a retrieval job.";
        /// <summary>So long the collar holds without a line (`SALVAGE_HOLD_TIMEOUT_WALL_S` of the server).</summary>
        internal const float HoldsFor = 60f;

        private readonly TacSimKitWork _row;

        internal TacSimHelmTow(RectTransform into, Font font) => _row = new TacSimKitWork(into, font);

        private static bool IsOnLine(SpaceFlightController space) => space.ActiveTowTargetId.Length > 0;

        /// <summary>The whole seconds that the collar still holds, or null when nothing counts down.</summary>
        internal static int? SecondsLeft(SpaceFlightController space) =>
            space == null || IsOnLine(space) || !space.HasClamp || !(space.ClampedAt is { } since) ? (int?)null : Mathf.Max(0, Mathf.CeilToInt(since + HoldsFor - Time.unscaledTime));

        /// <summary>Writes the row where the pen stands, and puts the acts into its foot. Nothing without a wreck.</summary>
        internal void Draw(TacSimHelmPen pen, SpaceFlightController space)
        {
            bool isOnLine = space != null && IsOnLine(space), isThere = isOnLine || space != null && space.HasClamp;
            if (!isThere)
            {
                _row.Show(null, null, null, 0f);
                return;
            }
            string name = isOnLine ? space.TowedName : space.ClampedName;
            string words = $"{(isOnLine ? "On the line" : "In the collar")}: {(name.Length > 0 ? name : "a wreck without a name")}";
            pen.Space();
            if (isOnLine)
            {
                // It goes on for as long as the player wants, so no line under it fills.
                _row.Show(null, null, null, 0f);
                pen.Say(words, face: TacSimFace.Strong);
            }
            else
            {
                int? left = SecondsLeft(space);
                string time = left == null ? "about a minute to attach the line" : left > 0 ? $"{left / 60}:{left % 60:00} to attach the line" : null;
                float high = _row.Show(words, time, left == null ? (float?)null : 1f - left.Value / HoldsFor, pen.Room);
                _row.Root.anchoredPosition = new Vector2(TacSimHelmPen.Pad, -pen.Take(high));
                pen.Pen.Says.Add(_row.Says);
                var tow = TacSimAct.From("Tow", space.OrderGate(TowLine), TowLine);
                (tow.Id, tow.GoesOnce) = (TowId, true);
                if (tow.Offered) pen.Why(AlsoClaims, TacSimKitLine.Tone.Quiet);
                pen.Button(tow);
            }
            var letGo = TacSimAct.From("Let go", space.OrderGate(LetGoLine), LetGoLine, TacSimServerAct.Of(LetGoLine)?.Says);
            (letGo.Id, letGo.Kind) = (LetGoId, TacSimKitKind.Destructive);
            pen.Button(letGo);
        }
    }
}
