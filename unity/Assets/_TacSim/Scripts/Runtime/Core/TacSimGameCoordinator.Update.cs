using TacSim.Net;
using TacSim.UI;

namespace TacSim.Core
{
    /// <summary>A newer client on the server: the check, and the download.</summary>
    public sealed partial class TacSimGameCoordinator
    {
        private ClientUpdateCheckResult _latestUpdateCheck;
        private string _latestUpdateServerUrl;
        private bool _updateInstallInFlight;

        private async void TriggerClientUpdateCheck(string serverUrl)
        {
            if (string.IsNullOrWhiteSpace(serverUrl)) return;
            string normalized = MushAuthClient.NormalizeBaseUrl(serverUrl);
            var result = await TacSimClientUpdater.CheckForUpdateAsync(normalized);
            if (result == null || !result.CheckedOk)
                return;
            _latestUpdateCheck = result;
            _latestUpdateServerUrl = normalized;
            if (result.HasUpdateAvailable && Hud != null)
            {
                Hud.ShowClientUpdateAvailable(result);
                if (!Hud.IsLoginOverlayVisible)
                {
                    Hud.AppendLogLine(TacSimLogLine.Note("Update", $"{MushProtocol.EscapeUnityRichText(result.FormatSummary())}. Click <b>UPDATE!</b> in the top bar."));
                }
            }
        }

        private async void HandleClientUpdateInstallRequested()
        {
            if (_updateInstallInFlight || _latestUpdateCheck?.LatestEntry == null)
                return;
            _updateInstallInFlight = true;
            try
            {
                Hud?.SetClientUpdateProgress(0.02f, "Starting client update...", inProgress: true);
                var (startedSwap, msg) = await TacSimClientUpdater.DownloadAndApplyUpdateAsync(
                    _latestUpdateCheck.LatestEntry,
                    _latestUpdateServerUrl ?? Hud?.CurrentServerUrlText ?? string.Empty,
                    (p, status) => Hud?.SetClientUpdateProgress(p, status, inProgress: true));
                Hud?.SetClientUpdateProgress(startedSwap ? 1f : 0f, msg, inProgress: startedSwap);
                if (!startedSwap && Hud != null && !Hud.IsLoginOverlayVisible)
                    Hud.AppendLogLine(TacSimLogLine.Note("Update", MushProtocol.EscapeUnityRichText(msg)));
            }
            finally
            {
                _updateInstallInFlight = false;
            }
        }
    }
}
