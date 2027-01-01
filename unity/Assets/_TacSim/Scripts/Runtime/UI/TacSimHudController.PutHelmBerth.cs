using TacSim.World;

namespace TacSim.UI
{
    /// <summary>The boards of the helm while the ship lies on a pad or at a berth.</summary>
    public sealed partial class TacSimHudController
    {
        partial void PutHelmBerth()
        {
            Helm.Put(TacSimHelmBoard.Pad, new TacSimHelmPad(this, _uiFont));
            var berth = new TacSimHelmBerth(this, _uiFont);
            Helm.Put(TacSimHelmBoard.Berth, berth);
            Helm.Put(TacSimHelmBoard.Arrived, berth);
            HelmAshore = () => QuestAshore != null;
        }

        /// <summary>What the quest wants ashore at this berth, or null. Then `Step ashore` in the bar has the diamond.</summary>
        internal TacSimHelmAshore QuestAshore => HelmState.Board is TacSimHelmBoard.Berth or TacSimHelmBoard.Arrived ? TacSimHelmAshore.Of(this) : null;
    }
}
