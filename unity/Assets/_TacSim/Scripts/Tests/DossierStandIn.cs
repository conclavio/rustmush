using System;
using System.Collections.Generic;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// A page of the dossier that says its name, in place of a built one, so that the window can be tried by itself.
    /// </summary>
    internal sealed class DossierStandIn : ITacSimDeskPage
    {
        private readonly RectTransform _root;
        private readonly TacSimPagePen _pen;
        internal int Draws, Asks, Follows, Resets;
        internal bool IsShown, HasList;
        internal Vector2 Size;
        internal Action<TacSimPagePen, Vector2> More;

        private DossierStandIn(TacSimHudController hud, TacSimDossierPage page)
        {
            Title = TacSimDossier.NameOf(page);
            _root = TacSimKitChoices.Root(hud.Dossier.Into, $"DossierStandIn_{page}");
            _pen = new TacSimPagePen(_root, TacSimFonts.Base);
        }

        /// <summary>In place of each of the five pages.</summary>
        internal static void Fill(TacSimHudController hud)
        {
            foreach (var page in TacSimDossier.Pages) hud.Dossier.Put(page, new DossierStandIn(hud, page));
        }

        internal static DossierStandIn On(TacSimHudController hud, TacSimDossierPage page) => (DossierStandIn)hud.Dossier.PageOf(page);

        public string Title { get; }
        public string Line => null;
        public string Words => string.Join("\n", _pen.Says);

        public void Draw(Vector2 size)
        {
            Draws++;
            Size = size;
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            _pen.Begin();
            _pen.Text($"The page {Title}.", 0f, 0f, size.x);
            More?.Invoke(_pen, size);
            _pen.End();
        }

        public void SetShown(bool on)
        {
            IsShown = on;
            TacSimKitWords.Switch(_root, on);
        }

        public void Follow() => Follows++;
        public bool Leaves() => HasList && !(HasList = false);
        public void Ask() => Asks++;
        public void Reset() => Resets++;
    }
}
