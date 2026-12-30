using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The panels at the right edge: a talk, a question, a desk, a quest, the Journal.</summary>
    public sealed partial class TacSimHudController
    {
        internal const string QuestionPanelName = "QuestionPanel", CoopPanelName = "CoopDeskPanel";

        internal TacSimSidePanels Panels { get; private set; } = new TacSimSidePanels();

        /// <summary>A question of the game.</summary>
        internal TacSimSidePanel QuestionPanel { get; private set; }

        /// <summary>The desk of the Co-op.</summary>
        internal TacSimSidePanel CoopPanel { get; private set; }

        private void BuildPanels(Transform hud)
        {
            Panels = new TacSimSidePanels();
            QuestionPanel = MakePanel(hud, QuestionPanelName);
            CoopPanel = MakePanel(hud, CoopPanelName);
        }

        /// <summary>A panel whose acts send their command as any button of the HUD does.</summary>
        internal TacSimSidePanel MakePanel(Transform hud, string name)
        {
            TacSimSidePanel panel = null;
            var desk = new TacSimKitDesk(SendCommand, () => WhyNothingGoes, () => panel != null && panel.IsOpen);
            panel = new TacSimSidePanel(hud, name, _uiFont, Panels, desk);
            return panel;
        }
    }
}
