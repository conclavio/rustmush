using System;
using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed partial class TacSimPortFeedTests
    {
        // Ctrl+K and F1 work while another window is open, so what they open must lie over it.
        [Test]
        public void TheCommandPaletteAndTheKeyHelp_OpenOverAWindowThatIsOpen()
        {
            OpenClient();
            var hud = _coord.Hud;
            AssertOpensOver("SocialMailCommsModal", () => hud.SocialModal.SetOpen(true), "CommandPaletteModal", () => hud.CommandPalette.SetOpen(true));
            AssertOpensOver("SocialMailCommsModal", () => hud.SocialModal.SetOpen(true), "KeybindsAndMacrosModal", () => hud.KeybindHelp.SetOpen(true));
            AssertOpensOver("SceneAndSignalIntelModal", () => hud.SceneIntelModal.SetOpen(true), "CommandPaletteModal", () => hud.CommandPalette.SetOpen(true));
            AssertOpensOver("SceneAndSignalIntelModal", () => hud.SceneIntelModal.SetOpen(true), "KeybindsAndMacrosModal", () => hud.KeybindHelp.SetOpen(true));
        }

        private void AssertOpensOver(string below, Action openBelow, string above, Action openAbove)
        {
            var all = _coord.Hud.GetComponentsInChildren<Transform>(true);
            var first = all.Single(part => part.name == below);
            var second = all.Single(part => part.name == above);
            Assert.AreSame(first.parent, second.parent);
            openBelow();
            openAbove();
            Assert.Greater(second.GetSiblingIndex(), first.GetSiblingIndex(), above + " over " + below);
        }
    }
}
