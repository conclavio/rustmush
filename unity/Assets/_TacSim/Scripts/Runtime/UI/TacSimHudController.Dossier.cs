using System;

namespace TacSim.UI
{
    /// <summary>The player's own character: the look, and the window about it with every way in.</summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>The look of the player, which the login, the server and the window share.</summary>
        internal TacSimLookDraft Look { get; } = new TacSimLookDraft();

        internal TacSimDossier Dossier { get; private set; }

        /// <summary>The five pages, from files of their own.</summary>
        partial void PutDossierPilot();
        partial void PutDossierShip();
        partial void PutDossierRest();

        private void BuildDossier()
        {
            Dossier = new TacSimDossier(this, _hudRoot.transform, _uiFont);
            PutDossierPilot();
            PutDossierShip();
            PutDossierRest();
            var fill = TacSimDossier.StandIn;
            TacSimDossier.StandIn = null;
            fill?.Invoke(this);
            if (Dossier.Stands) return;
            // Until all its pages are in, the older sheet is the window of the player, and has the name by which everything finds it.
            Dossier.Frame.Root.name = "DossierInTheMaking";
            CharacterSheet = gameObject.GetComponent<TacSimCharacterSheet>() ?? gameObject.AddComponent<TacSimCharacterSheet>();
            CharacterSheet.BindLook(Look);
            CharacterSheet.BuildModal(_hudRoot.transform, _uiFont);
        }

        internal bool IsDossierOpen => Dossier is { Stands: true } ? Dossier.IsOpen : CharacterSheet != null && CharacterSheet.IsOpen;

        /// <summary>Opens the window, from everywhere. Nothing is sent by this.</summary>
        /// <param name="page">Null leaves the page that was open last.</param>
        internal void OpenDossier(TacSimDossierPage? page = null)
        {
            if (Dossier is { Stands: true })
            {
                Dossier.Open(page);
                return;
            }
            CharacterSheet.SetOpen(true);
            if (page is { } at) CharacterSheet.SelectTab((CharacterSheetTab)(int)at);
        }

        internal void CloseDossier()
        {
            if (!(Dossier is { Stands: true })) CharacterSheet.SetOpen(false);
            else if (!Dossier.Leaves()) Dossier.SetOpen(false);
        }

        /// <summary>Key C, and the word `Sheet` on the panel bar.</summary>
        internal void ToggleDossier()
        {
            if (Dossier is { Stands: true }) Dossier.ToggleOpen();
            else CharacterSheet.ToggleOpen();
        }

        // ---- What it asks for ------------------------------------------------------------------------------------------

        /// <summary>The name of the character that plays, or null.</summary>
        internal string OwnName => _boundWs?.ActiveCharacter?.Name;

        /// <summary>The room as the server told it last, or null.</summary>
        internal Net.MushRoomView RoomHere => _roomHere;

        internal void AskForHulls() => _hullsFeed.Refresh();
        internal void AskForOwnListings() => _ownListings.Refresh();

        /// <summary>The sheet is no section of a feed, and has a question of its own.</summary>
        internal event Action OnSheetWanted;
        internal void AskForSheet() => OnSheetWanted?.Invoke();
    }
}
