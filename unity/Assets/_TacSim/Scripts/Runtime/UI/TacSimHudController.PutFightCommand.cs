namespace TacSim.UI
{
    /// <summary>The order to the player, the squad, the drawer with the rules and the mind, and the fight in the windows that are no part of its screen.</summary>
    public sealed partial class TacSimHudController
    {
        partial void PutFightCommand()
        {
            Fight.Put(TacSimFightPlace.Order, new TacSimOrderToMe(Fight, _uiFont));
            Fight.Put(TacSimFightPlace.Squad, new TacSimSquadCard(Fight, _uiFont, () => HudSize));
            Fight.Put(TacSimFightPlace.Drawer, new TacSimRulesDrawer(Fight, _uiFont, () => HudSize));
        }

        /// <summary>The windows are built after the screen of a fight. Their acts are those of its desk.</summary>
        private void BindFightToWindows()
        {
            CommandPalette.BindFight(Fight);
            OpsDirectory.BindFight(Fight);
            SceneIntelModal.BindFight(Fight);
        }
    }
}
