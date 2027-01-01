using System;
using System.Linq;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The panel of the helm of a ship that stopped on its way, a wreck or not: why, in the words of the server, and how far it came.</summary>
    internal sealed class TacSimHelmStopped : ITacSimHelmPage
    {
        internal const string Title = "The passage stopped", NoReason = "The server did not say why.", Asked = "The server was asked why.", NoAnswer = "The server did not answer.", NoAct = "No act here moves the ship.";

        private readonly TacSimHudController _hud;
        private readonly Func<SpaceFlightController> _space;
        private readonly RectTransform _root;
        private readonly TacSimHelmPen _pen;
        private readonly TacSimKitFlightBar _bar;
        private readonly TacSimHelmTow _tow;
        private int? _drawn;

        internal TacSimHelmStopped(TacSimHudController hud, Func<SpaceFlightController> space, Font font)
        {
            (_hud, _space) = (hud, space);
            _root = TacSimKitChoices.Root(hud.Helm.Into, "HelmStopped");
            _pen = new TacSimHelmPen(_root, font, hud.Helm.Acts);
            _bar = new TacSimKitFlightBar(_root, font);
            _tow = new TacSimHelmTow(_root, font);
        }

        internal TacSimKitFlightBar Bar => _bar;
        public string Words => _pen.Words;
        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public bool Leaves() => false;

        public void Follow()
        {
            if (TacSimHelmTow.SecondsLeft(_space()) != _drawn) _hud.Helm.Draw();
        }

        public float Draw(float width)
        {
            _pen.Begin(width);
            bool isWreck = _hud.HelmState.IsWreck;
            _pen.Head(isWreck ? "Wreck" : "Stopped", Title, kickerInk: isWreck ? TacSimPalette.Red : (Color?)null);
            var passage = TacSimHelmVoyage.NowOf(_hud);
            bool isTold = passage?.IsStopped == true;
            _pen.Space(4f);
            if (isTold)
            {
                _pen.Line(passage.StoppedWords[0], TacSimKitLine.Tone.Refused);
                _pen.Space();
                _pen.Say(passage.StoppedWords[1]);
            }
            else _pen.Say(WhyNotTold());

            bool hasLegs = isTold && passage.Legs.Count > 0;
            TacSimKitWords.Switch(_bar.Root, hasLegs);
            if (hasLegs)
            {
                _pen.Space(12f);
                _pen.Say(string.Join(" · ", passage.Legs.Select((_, i) => $"{passage.LegName(i)}: {passage.LegSays(i)}")), TacSimPalette.TextSecondary);
                _pen.Space(6f);
                var shares = TacSimFlightPage.SharesOf(TacSimHelmVoyage.RowOf(_hud)["voyage"]["legs"]);
                float high = _bar.Show(null, shares, null, _pen.Room, TacSimFlightPage.PassedOf(passage, shares));
                _bar.Root.anchoredPosition = new Vector2(TacSimHelmPen.Pad, -_pen.Take(high));
            }
            _pen.Space(10f);
            _pen.Say(NoAct, TacSimPalette.TextMuted, size: 12);
            _tow.Draw(_pen, _space());
            _drawn = TacSimHelmTow.SecondsLeft(_space());
            return _pen.End();
        }

        private string WhyNotTold()
        {
            var view = _hud.HullsView;
            return view.State switch
            {
                PortSectionState.Loading => Asked, PortSectionState.NoAnswer => NoAnswer,
                PortSectionState.Refused when !string.IsNullOrEmpty(view.Trouble) => view.Trouble, _ => NoReason,
            };
        }
    }
}
