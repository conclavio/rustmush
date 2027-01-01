#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// A page for boards whose own one is not there yet, so that the frame around the helm can be tested and looked at. All of it is a sample, and no
    /// player ever sees it.
    /// </summary>
    internal sealed class HelmStandIn : ITacSimHelmPage
    {
        internal static readonly TacSimHelmBoard[] Quiet = Enum.GetValues(typeof(TacSimHelmBoard)).Cast<TacSimHelmBoard>().Where(board => board != TacSimHelmBoard.None && board != TacSimHelmBoard.Old).ToArray();

        private readonly RectTransform _root;
        internal readonly TacSimHelmPen Pen;
        internal string Kicker = "A sample", Title = "Docked at Ceres Freeport";
        internal (string Label, string Value, string Under, bool IsFigure)? Right;
        internal readonly List<string> Says = new List<string>();
        internal Func<IEnumerable<(TacSimAct Act, string Then)>> Acts = () => Enumerable.Empty<(TacSimAct, string)>();
        internal (string Words, Action Open)? Link;
        internal bool IsOpen;
        internal int Draws;

        internal HelmStandIn(TacSimHudController hud)
        {
            _root = TacSimBarParts.Box(hud.Helm.Into, "HelmStandIn");
            _root.anchorMin = _root.anchorMax = _root.pivot = Vector2.up;
            Pen = new TacSimHelmPen(_root, TacSimFonts.Base, hud.Helm.Acts);
        }

        /// <summary>One page for all of these boards, or for every board of the quiet helm.</summary>
        internal static HelmStandIn On(TacSimHudController hud, params TacSimHelmBoard[] boards)
        {
            var page = new HelmStandIn(hud);
            foreach (var board in boards.Length == 0 ? Quiet : boards) hud.Helm.Put(board, page);
            hud.FollowHelmState();
            return page;
        }

        public float Draw(float width)
        {
            Draws++;
            Pen.Begin(width);
            if (Right is { } right) Pen.Head(Kicker, Title, right.Label, right.Value, right.Under, right.IsFigure);
            else Pen.Head(Kicker, Title);
            foreach (string line in Says) Pen.Say(line);
            foreach (var (act, then) in Acts()) Pen.Button(act, then);
            if (Link is { } link) Pen.Link(link.Words, link.Open);
            return Pen.End();
        }

        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public void Follow() { }
        public bool Leaves()
        {
            bool was = IsOpen;
            IsOpen = false;
            return was;
        }

        public string Words => Pen.Words;
    }
}
#endif
