using System;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Core
{
    /// <summary>To quit and to change the character: both let the server end the session first (`MushWsClient.Leave`).</summary>
    public sealed partial class TacSimGameCoordinator
    {
        /// <summary>Closes the game. The editor does not close on it, and shows the sign-in then.</summary>
        internal Action CloseGame = Application.Quit;

        /// <summary>Where the player goes when the session has ended: to the characters (true), or out of the game. Null while nobody leaves.</summary>
        private bool? _leavesToCharacters;

        private void LeaveGame(bool toCharacters)
        {
            if (_leavesToCharacters != null) return;
            _leavesToCharacters = toCharacters;
            // What still waits to go out would come after the QUIT.
            StopBatchQueues(null);
            if (_ws != null) _ws.Leave();
            else EndOfLeaving();
        }

        /// <summary>True when the session ended because the player wanted it to.</summary>
        private bool EndOfLeaving()
        {
            if (!(_leavesToCharacters is bool toCharacters)) return false;
            _leavesToCharacters = null;
            var session = _lastAuthSession;
            ResetSessionState();
            Hud?.ShowLoginOverlay(true, "You have left the game.");
            // Also when the player left for another reason while the update got ready: it is on the disk now, and was asked for.
            if (RestartsForUpdate()) return true;
            // The login holds for days, so the same one can enter with another character. The server checks it again then.
            if (toCharacters && session != null && !string.IsNullOrEmpty(session.Token) && session.Characters.Count > 0)
                Hud?.ShowCharacterPicker(session);
            if (!toCharacters) CloseGame();
            return true;
        }
    }
}
