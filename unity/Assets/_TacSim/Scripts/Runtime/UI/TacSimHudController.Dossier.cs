using System;
using TacSim.Net;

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
        }

        internal bool IsDossierOpen => Dossier is { IsOpen: true };

        /// <summary>Opens the window, from everywhere. Nothing is sent by this.</summary>
        /// <param name="page">Null leaves the page that was open last.</param>
        internal void OpenDossier(TacSimDossierPage? page = null) => Dossier.Open(page);

        /// <summary>A list that is open on the page closes first.</summary>
        internal void CloseDossier()
        {
            if (!Dossier.Leaves()) Dossier.SetOpen(false);
        }

        /// <summary>Key C, and the word `Sheet` on the panel bar.</summary>
        internal void ToggleDossier() => Dossier.ToggleOpen();

        // ---- What it asks for ------------------------------------------------------------------------------------------

        /// <summary>The name of the character that plays, or null.</summary>
        internal string OwnName => _boundWs?.ActiveCharacter?.Name;

        /// <summary>The room as the server told it last, or null.</summary>
        internal Net.MushRoomView RoomHere => _roomHere;

        internal void AskForHulls() => _hullsFeed.Refresh();
        /// <summary>The list of the ships as the store has it at this moment: that it is being asked for again stands in it at once, and in <see cref="HullsView"/> only with the next answer. An act that waits for the list needs this one.</summary>
        internal PortSectionView HullsNow => _hullsFeed.View("hulls");
        internal void AskForOwnListings() => _ownListings.Refresh();

        /// <summary>The sheet is no section of a feed, and has a question of its own.</summary>
        internal event Action OnSheetWanted;
        internal void AskForSheet() => OnSheetWanted?.Invoke();
    }
}
