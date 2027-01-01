using System;
using System.Threading.Tasks;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Core
{
    /// <summary>
    /// A newer client on the server: the check, the download, and the restart. The files change only while the client is closed, so it
    /// leaves the game first as <see cref="LeaveGame"/> does: a plain close would leave the character standing there for minutes.
    /// </summary>
    public sealed partial class TacSimGameCoordinator
    {
        /// <summary>The sign-in and the greeting of the server come close together, and one question answers both.</summary>
        private const float UpdateCheckEverySeconds = 10f;

        private ClientUpdateCheckResult _latestUpdateCheck;
        private string _latestUpdateServerUrl;
        private bool _updateInstallInFlight;
        private bool _updateFailed;
        private string _updateAskedOf;
        private float _updateAskedAt;
        /// <summary>The update that the log has told of.</summary>
        private string _updateTold;
        /// <summary>Starts what puts the new files in place. It waits for the goodbye of the server.</summary>
        private Action _restartForUpdate;
        /// <summary>The same for an update that is ready and waits for a press of the player, since orders were added that the last press did not name.</summary>
        private Action _readyRestart;

        /// <summary>
        /// How many orders that are not filed the press on Update has named, while the download runs. It follows their count down and never up: who files
        /// those and plans the next trip has orders that no press has named.
        /// </summary>
        private int _ordersNamed;

        /// <summary>Asks the server, and loads the update down. Both are here so that a test needs no network.</summary>
        internal Func<string, Task<ClientUpdateCheckResult>> CheckForUpdate = server => TacSimClientUpdater.CheckForUpdateAsync(server);
        internal Func<ClientReleaseEntry, string, Action<ClientUpdateStep, float, string>, Task<(ClientUpdateEnd end, string words, Action restart)>> LoadUpdate =
            TacSimClientUpdater.DownloadAndApplyUpdateAsync;

        /// <summary>After each greeting of the server: a server that was away can be a new one with a new client.</summary>
        private void AskForUpdateAgain()
        {
            if (Application.isPlaying && !_ws.IsRecorded && _lastAuthSession != null) TriggerClientUpdateCheck(_lastAuthSession.BaseHttpUrl);
        }

        private async void TriggerClientUpdateCheck(string serverUrl)
        {
            if (string.IsNullOrWhiteSpace(serverUrl)) return;
            // One that is ready stays the one.
            if (_readyRestart != null) return;
            string server = MushAuthClient.NormalizeBaseUrl(serverUrl);
            if (server == _updateAskedOf && Time.unscaledTime - _updateAskedAt < UpdateCheckEverySeconds)
            {
                // What was found on the sign-in is news in the log of the game.
                if (!_updateInstallInFlight && _latestUpdateCheck != null && _latestUpdateServerUrl == server) TakeUpdateCheck(_latestUpdateCheck, server);
                return;
            }
            _updateAskedOf = server;
            _updateAskedAt = Time.unscaledTime;
            var result = await CheckForUpdate(server);
            // One that is loaded down now ends first, and one that became ready meanwhile stays the one.
            if (_updateInstallInFlight || _readyRestart != null || result == null || !result.CheckedOk) return;
            TakeUpdateCheck(result, server);
        }

        private void TakeUpdateCheck(ClientUpdateCheckResult result, string server)
        {
            _latestUpdateCheck = result;
            _latestUpdateServerUrl = server;
            if (Hud == null) return;
            if (!result.HasUpdateAvailable)
            {
                Hud.HideClientUpdate();
                return;
            }
            Hud.ShowClientUpdateAvailable(result);
            if (_updateTold == result.RemoteCommit) return;
            string about = result.LatestEntry.About;
            if (NoteUpdate($"A new client is ready{(about.Length > 0 ? $": {about}" : string.Empty)}. Press <b>Update</b> under the panel bar."))
                _updateTold = result.RemoteCommit;
        }

        /// <summary>The log stands in the game alone. Before the sign-in the banner says it.</summary>
        private bool NoteUpdate(string rich)
        {
            if (Hud == null || Hud.IsLoginOverlayVisible) return false;
            Hud.AppendLogLine(TacSimLogLine.Note("Update", rich));
            return true;
        }

        private async void HandleClientUpdateInstallRequested()
        {
            if (_readyRestart is { } ready)
            {
                _readyRestart = null;
                RestartNow(ready, "Restarting the game...");
                return;
            }
            if (_updateInstallInFlight || _latestUpdateCheck?.LatestEntry == null) return;
            _updateInstallInFlight = true;
            // The press has named so many orders that are lost with the restart.
            _ordersNamed = Hud?.OrdersNotFiled.Count ?? 0;
            try
            {
                string server = _latestUpdateServerUrl ?? Hud?.CurrentServerUrlText ?? string.Empty;
                Hud?.ShowUpdateStep(ClientUpdateStep.Downloading, 0f, "Starting client update...");
                if (_updateFailed && !await AsksForUpdateFirst(server)) return;
                string size = _latestUpdateCheck.LatestEntry.SizeWords;
                if (TacSimClientUpdater.CanSwapItself) NoteUpdate($"Downloading {(size.Length > 0 ? size : "the new client")}. The game restarts by itself after it.");
                var (end, words, restart) = await LoadUpdate(_latestUpdateCheck.LatestEntry, server, (step, done, says) => Hud?.ShowUpdateStep(step, done, says));
                if (end == ClientUpdateEnd.Restarts)
                {
                    if (Hud != null && Hud.OrdersNotFiled.Count > _ordersNamed)
                    {
                        _readyRestart = restart;
                        Hud.ShowUpdateReady();
                        NoteUpdate(TacSimUpdateChip.HeldBack);
                    }
                    else RestartNow(restart, words);
                    return;
                }
                EndUpdate(end, words);
            }
            catch (Exception problem)
            {
                EndUpdate(ClientUpdateEnd.Failed, MushAuthClient.RedactSensitiveTokens(problem.Message));
            }
            finally
            {
                _updateInstallInFlight = false;
            }
        }

        /// <summary>In each frame: orders that were filed or dropped, or that went with their character, are not named any more.</summary>
        private void FollowOrdersNamed()
        {
            if (_updateInstallInFlight && Hud != null) _ordersNamed = Math.Min(_ordersNamed, Hud.OrdersNotFiled.Count);
        }

        private void RestartNow(Action restart, string words)
        {
            Hud?.ShowUpdateStep(ClientUpdateStep.Restarting, 1f, words);
            _restartForUpdate = restart;
            LeaveGame(toCharacters: false);
        }

        /// <summary>After a failure the server is asked first: a new one can have come since, and the old file is gone then.</summary>
        private async Task<bool> AsksForUpdateFirst(string server)
        {
            var result = await CheckForUpdate(server);
            if (result == null || !result.CheckedOk)
            {
                EndUpdate(ClientUpdateEnd.Failed, result != null && result.ErrorMessage.Length > 0 ? result.ErrorMessage : "The server did not answer.");
                return false;
            }
            _updateFailed = false;
            TakeUpdateCheck(result, server);
            if (result.HasUpdateAvailable) return true;
            NoteUpdate("The server has no newer client.");
            return false;
        }

        private void EndUpdate(ClientUpdateEnd end, string words)
        {
            _updateFailed = end == ClientUpdateEnd.Failed;
            Hud?.ShowUpdateEnd(end, words);
            NoteUpdate($"{(_updateFailed ? "Failed: " : string.Empty)}{MushProtocol.EscapeUnityRichText(words)}");
        }

        /// <summary>The player has left the game. True when the client closes now to come back as the new one.</summary>
        private bool RestartsForUpdate()
        {
            var restart = _restartForUpdate;
            _restartForUpdate = null;
            if (restart == null) return false;
            try
            {
                restart();
            }
            catch (Exception problem)
            {
                EndUpdate(ClientUpdateEnd.Failed, MushAuthClient.RedactSensitiveTokens(problem.Message));
                return true;
            }
            CloseGame();
            return true;
        }
    }
}
