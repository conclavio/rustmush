using System;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The block about the player's condition, which stands over the license while there is more to say than that the player is fit (<see cref="TacSimConditionRows"/>).</summary>
    internal sealed class TacSimConditionCard
    {
        private const float UnderLine = 6f, SignGap = 9f;

        private readonly TacSimKitBlock _block;
        private readonly RectTransform _sign;
        private readonly CanvasGroup _fade;
        private readonly Func<PortSectionView> _view;
        private readonly Func<string, string> _refusalOf;
        private readonly Action _ask, _openDebts;

        /// <param name="ask">Asks the server again for the condition.</param>
        internal TacSimConditionCard(RectTransform into, Font font, TacSimDossier window, Action ask, Action openDebts)
        {
            (_view, _refusalOf, _ask, _openDebts) = (() => window.State.Crew, window.Refusals.Of, ask, openDebts);
            _block = new TacSimKitBlock(into, "ConditionCard", font, window.Acts);
            _block.Foot.SaysWhyNot = false;
            _sign = TacSimKitAlert.Put(_block.Root, font);
            _fade = _block.Root.gameObject.AddComponent<CanvasGroup>();
        }

        internal TacSimKitBlock Block => _block;
        /// <summary>It has the red line of somebody in trouble.</summary>
        internal bool IsTrouble { get; private set; }

        /// <returns>Its height.</returns>
        internal float Draw(TacSimConditionRows rows, float y, float width)
        {
            var view = _view();
            IsTrouble = rows.IsTrouble;
            _block.Root.GetComponent<TacSimChrome>().Wear(new TacSimSkin(TacSimPalette.Raised(0.07f), IsTrouble ? TacSimPalette.Red : TacSimPalette.Hairline));
            _fade.alpha = view.Trouble != null ? TacSimKitRows.OldAlpha : 1f;
            _block.Begin(width);
            TacSimKitWords.Switch(_sign, IsTrouble);
            if (IsTrouble) TacSimPanelColumn.Stand(_sign, TacSimKitBlock.Pad, TacSimKitBlock.Pad - 1f, TacSimKitAlert.Size, TacSimKitAlert.Size);
            _block.Pen.Label("Condition", TacSimKitBlock.Pad + (IsTrouble ? TacSimKitAlert.Size + SignGap : 0f), _block.Y);
            _block.Y += 22f;
            if (view.Notice is { } notice) _block.Y += _block.Pen.Line(notice, TacSimKitLine.Tone.Reason, TacSimKitBlock.Pad, _block.Y, _block.Room) + UnderLine;
            for (int i = 0; i < rows.Lines.Count; i++)
            {
                var line = rows.Lines[i];
                float high = _block.Pen.Text(line.Words, TacSimKitBlock.Pad, _block.Y, _block.Room, face: i == 0 ? TacSimFace.Strong : TacSimFace.Body);
                if (line.IsOfDebt) _block.Pen.Link("Debts", TacSimKitBlock.Pad + _block.Room, _block.Y, _openDebts);
                _block.Y += high + (i == rows.Lines.Count - 1 ? 0f : UnderLine);
            }
            if (rows.Act is { } act)
            {
                act.WaitForNews(view);
                (act.Reads, act.After) = (_view, _ask);
                if (act.Reason != null) act.Reason = World.TacSimOwnTime.Said(act.Reason, view.Frame?.Long("now_utc", World.TacSimOwnTime.Now) ?? World.TacSimOwnTime.Now);
                _block.Foot.Button(act, height: TacSimKitButton.InCard);
                _block.Foot.Why(_refusalOf(act.Id), TacSimKitLine.Tone.Refused);
            }
            float all = _block.High();
            if (_block.Foot.ButtonOf(TacSimConditionRows.ExtractId) is { } button) button.OnRaised = true;
            _block.Place(0f, y, all);
            return all;
        }
    }
}
