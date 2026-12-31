using System.Text;
using System.Text.Json.Nodes;
using TacSimShot.Memory;
using TacSimShot.Models;

namespace TacSimShot.Capture;

public sealed record StateTransitionPolicy(
    bool TriggerOnLocationChange = true,
    bool TriggerOnModalChange = true,
    bool TriggerOnTabChange = true,
    int DebounceMs = 650,
    int MinCaptureIntervalMs = 1200,
    bool SkipPreviouslyCapturedStates = false);

public sealed record StateObservation(
    string? RoomId,
    string? Location,
    IReadOnlyList<string> OpenModals,
    IReadOnlyDictionary<string, string> ActiveTabs,
    string? Stage);

public sealed record TransitionDecision(
    bool ShouldCapture,
    string? Reason,
    string Fingerprint);

/// <summary>
/// Pure deterministic state-transition detector with debounce settling and rate-limiting.
/// Decides when a player has entered a new room, opened/closed a modal, or switched a tab
/// so hands-free Playthrough Auto-Capture snaps cleanly after UI transitions settle.
/// </summary>
public sealed class StateTransitionTracker
{
    private readonly StateTransitionPolicy _policy;
    private readonly HashSet<string> _capturedFingerprints = new(StringComparer.Ordinal);

    private StateObservation? _lastCommitted;
    private string? _lastCommittedFp;
    private StateObservation? _pendingObs;
    private string? _pendingFp;
    private DateTime _pendingSinceUtc;
    private DateTime _lastCaptureUtc = DateTime.MinValue;

    public int CapturedCount { get; private set; }

    public StateTransitionTracker(StateTransitionPolicy? policy = null)
    {
        _policy = policy ?? new StateTransitionPolicy();
    }

    public void Reset()
    {
        _lastCommitted = null;
        _lastCommittedFp = null;
        _pendingObs = null;
        _pendingFp = null;
        _capturedFingerprints.Clear();
        CapturedCount = 0;
    }

    public string ComputeFingerprint(StateObservation obs)
    {
        var sb = new StringBuilder();
        if (_policy.TriggerOnLocationChange)
        {
            sb.Append("loc=").Append(obs.RoomId ?? obs.Location ?? string.Empty).Append('|');
            if (!string.IsNullOrWhiteSpace(obs.Stage))
                sb.Append("stage=").Append(obs.Stage).Append('|');
        }
        if (_policy.TriggerOnModalChange)
        {
            var modals = obs.OpenModals.OrderBy(m => m, StringComparer.OrdinalIgnoreCase);
            sb.Append("modals=").Append(string.Join(",", modals)).Append('|');
        }
        if (_policy.TriggerOnTabChange)
        {
            var tabs = obs.ActiveTabs
                .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kv => $"{kv.Key}={kv.Value}");
            sb.Append("tabs=").Append(string.Join(",", tabs));
        }
        return sb.ToString();
    }

    public TransitionDecision Evaluate(StateObservation obs, DateTime utcNow)
    {
        string fp = ComputeFingerprint(obs);

        // First observation establishes baseline without triggering an immediate spurious capture
        if (_lastCommittedFp == null)
        {
            _lastCommitted = obs;
            _lastCommittedFp = fp;
            _capturedFingerprints.Add(fp);
            return new TransitionDecision(false, null, fp);
        }

        // Returned to already-committed state -> cancel any transient pending state
        if (string.Equals(fp, _lastCommittedFp, StringComparison.Ordinal))
        {
            _pendingObs = null;
            _pendingFp = null;
            return new TransitionDecision(false, null, fp);
        }

        // New candidate state -> start or reset debounce timer
        if (!string.Equals(fp, _pendingFp, StringComparison.Ordinal))
        {
            _pendingObs = obs;
            _pendingFp = fp;
            _pendingSinceUtc = utcNow;
            return new TransitionDecision(false, null, fp);
        }

        // Candidate has held steady: check debounce & minimum spacing
        double settledMs = (utcNow - _pendingSinceUtc).TotalMilliseconds;
        double sinceLastCaptureMs = (utcNow - _lastCaptureUtc).TotalMilliseconds;
        if (settledMs < _policy.DebounceMs || sinceLastCaptureMs < _policy.MinCaptureIntervalMs)
            return new TransitionDecision(false, null, fp);

        string reason = DescribeTransition(_lastCommitted!, obs);
        _lastCommitted = obs;
        _lastCommittedFp = fp;
        _pendingObs = null;
        _pendingFp = null;

        if (_policy.SkipPreviouslyCapturedStates && !_capturedFingerprints.Add(fp))
            return new TransitionDecision(false, null, fp);

        _capturedFingerprints.Add(fp);
        _lastCaptureUtc = utcNow;
        CapturedCount++;
        return new TransitionDecision(true, reason, fp);
    }

    private static string DescribeTransition(StateObservation prev, StateObservation next)
    {
        var addedModals = next.OpenModals.Except(prev.OpenModals, StringComparer.OrdinalIgnoreCase).ToList();
        if (addedModals.Count > 0) return $"Opened modal '{string.Join(", ", addedModals)}'";

        var removedModals = prev.OpenModals.Except(next.OpenModals, StringComparer.OrdinalIgnoreCase).ToList();
        if (removedModals.Count > 0) return $"Closed modal '{string.Join(", ", removedModals)}'";

        foreach (var kv in next.ActiveTabs)
        {
            if (!prev.ActiveTabs.TryGetValue(kv.Key, out string? oldTab) || !string.Equals(oldTab, kv.Value, StringComparison.OrdinalIgnoreCase))
                return $"Switched tab {kv.Key} -> '{kv.Value}'";
        }

        if (!string.Equals(prev.RoomId, next.RoomId, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(next.RoomId))
            return $"Entered {next.Location ?? next.RoomId}";
        if (!string.Equals(prev.Location, next.Location, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(next.Location))
            return $"Moved to {next.Location}";
        if (!string.Equals(prev.Stage, next.Stage, StringComparison.OrdinalIgnoreCase))
            return $"Stage changed to {next.Stage ?? "gameplay"}";

        return "UI state changed";
    }
}

public readonly record struct W11TermPaneKey(int Pid, int PaneId, long ConnectionGeneration);

public sealed record W11TermGatePolicy(
    int TextSettleMs = 300,
    int MinProbeIntervalMs = 1200,
    int MaxDirtyDeferMs = 2000,
    int NullProbeBackoffMs = 5000);

public sealed record W11TermGateDecision(
    bool ShouldProbe,
    StateObservation? CachedObservation);

/// <summary>
/// Gates <c>w11term</c> <c>rustmush-tui-snapshot</c> SSH side-channel calls on local
/// <c>get-text</c> buffer changes so Auto-Snap spends zero SSH auxiliary channels while idle
/// and coalesces rapid multi-frame redraws instead of exhausting RustMUSH's per-connection
/// auxiliary channel budget (256 opens).
/// </summary>
public sealed class W11TermSnapshotGate
{
    private const int MaxTrackedPanes = 64;

    private sealed class PaneState
    {
        public long ConnectionGeneration;
        public long LastTextGeneration;
        public string LastText = string.Empty;
        public bool LastAlternateScreen;
        public bool HasProbed;
        public StateObservation? CachedObservation;
        public bool Dirty;
        public DateTime FirstDirtyUtc;
        public DateTime LastTextChangeUtc;
        public DateTime LastProbeUtc = DateTime.MinValue;
        public int ConsecutiveNullProbes;
    }

    private readonly W11TermGatePolicy _policy;
    private readonly Dictionary<(int Pid, int PaneId), PaneState> _panes = new();

    public int ProbeCount { get; private set; }

    public W11TermSnapshotGate(W11TermGatePolicy? policy = null)
    {
        _policy = policy ?? new W11TermGatePolicy();
    }

    public void Reset()
    {
        _panes.Clear();
        ProbeCount = 0;
    }

    public W11TermGateDecision Decide(
        W11TermPaneKey pane,
        long textGeneration,
        string text,
        bool alternateScreen,
        DateTime utcNow)
    {
        var key = (pane.Pid, pane.PaneId);
        if (!_panes.TryGetValue(key, out var state) || state.ConnectionGeneration != pane.ConnectionGeneration)
        {
            if (_panes.Count >= MaxTrackedPanes && !_panes.ContainsKey(key))
                _panes.Clear();

            state = new PaneState
            {
                ConnectionGeneration = pane.ConnectionGeneration,
                LastTextGeneration = textGeneration,
                LastText = text ?? string.Empty,
                LastAlternateScreen = alternateScreen
            };
            _panes[key] = state;
            return new W11TermGateDecision(ShouldProbe: true, CachedObservation: null);
        }

        string safeText = text ?? string.Empty;
        bool genChanged = state.LastTextGeneration != textGeneration;
        bool altChanged = state.LastAlternateScreen != alternateScreen;
        bool altEntered = !state.LastAlternateScreen && alternateScreen;
        bool textChanged = altChanged || (genChanged && !string.Equals(state.LastText, safeText, StringComparison.Ordinal));

        state.LastTextGeneration = textGeneration;
        if (textChanged)
        {
            state.LastText = safeText;
            state.LastAlternateScreen = alternateScreen;
            if (!state.Dirty)
            {
                state.Dirty = true;
                state.FirstDirtyUtc = utcNow;
            }
            state.LastTextChangeUtc = utcNow;
            if (altEntered)
                state.ConsecutiveNullProbes = 0;
        }

        if (!state.HasProbed)
            return new W11TermGateDecision(ShouldProbe: true, CachedObservation: state.CachedObservation);

        if (!state.Dirty)
            return new W11TermGateDecision(ShouldProbe: false, CachedObservation: state.CachedObservation);

        double sinceLastProbeMs = (utcNow - state.LastProbeUtc).TotalMilliseconds;
        int requiredIntervalMs = state.ConsecutiveNullProbes > 0
            ? _policy.NullProbeBackoffMs
            : _policy.MinProbeIntervalMs;
        if (sinceLastProbeMs < requiredIntervalMs)
            return new W11TermGateDecision(ShouldProbe: false, CachedObservation: state.CachedObservation);

        double textStableMs = (utcNow - state.LastTextChangeUtc).TotalMilliseconds;
        double dirtyAgeMs = (utcNow - state.FirstDirtyUtc).TotalMilliseconds;
        if (textStableMs >= _policy.TextSettleMs || dirtyAgeMs >= _policy.MaxDirtyDeferMs)
            return new W11TermGateDecision(ShouldProbe: true, CachedObservation: state.CachedObservation);

        return new W11TermGateDecision(ShouldProbe: false, CachedObservation: state.CachedObservation);
    }

    public void RecordProbeResult(W11TermPaneKey pane, StateObservation? observation, DateTime utcNow)
    {
        var key = (pane.Pid, pane.PaneId);
        if (!_panes.TryGetValue(key, out var state) || state.ConnectionGeneration != pane.ConnectionGeneration)
            return;

        ProbeCount++;
        state.HasProbed = true;
        state.LastProbeUtc = utcNow;
        state.Dirty = false;
        state.CachedObservation = observation;
        state.ConsecutiveNullProbes = observation != null ? 0 : state.ConsecutiveNullProbes + 1;
    }
}

/// <summary>
/// Background read-only state poller for Unity TacSim 3D and w11term RustMUSH TUI sessions.
/// Fires <see cref="TransitionDetected"/> whenever the player transitions to a settled new screen/modal/tab.
/// </summary>
public sealed class StateTransitionWatcher : IDisposable
{
    private readonly Func<ManualCaptureSource> _getSource;
    private readonly string _processName;
    private readonly string _windowTitleFilter;
    private readonly StateTransitionTracker _tracker;
    private readonly W11TermSnapshotGate _w11TermGate;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loopTask;
    private volatile bool _disposed;

    public event Action<string>? TransitionDetected;
    public int AutoCapturedCount => _tracker.CapturedCount;

    public StateTransitionWatcher(
        Func<ManualCaptureSource> getSource,
        string processName,
        string windowTitleFilter,
        StateTransitionPolicy? policy = null,
        W11TermGatePolicy? w11TermGatePolicy = null)
    {
        _getSource = getSource;
        _processName = processName;
        _windowTitleFilter = windowTitleFilter;
        _tracker = new StateTransitionTracker(policy);
        _w11TermGate = new W11TermSnapshotGate(w11TermGatePolicy);
        var ct = _cts.Token;
        _loopTask = Task.Run(() => PollLoopAsync(ct));
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var obs = await PollCurrentStateAsync(_getSource(), ct).ConfigureAwait(false);
                if (obs != null && !ct.IsCancellationRequested)
                {
                    var decision = _tracker.Evaluate(obs, DateTime.UtcNow);
                    if (!ct.IsCancellationRequested && decision.ShouldCapture && decision.Reason != null)
                        TransitionDetected?.Invoke(decision.Reason);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch { }

            try { await Task.Delay(350, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task<StateObservation?> PollCurrentStateAsync(ManualCaptureSource source, CancellationToken ct)
    {
        if (source == ManualCaptureSource.Edge)
            return null;

        if (source == ManualCaptureSource.W11Term)
            return await PollW11TermStateAsync(ct).ConfigureAwait(false);

        if (source == ManualCaptureSource.Auto)
        {
            var fg = WindowCapture.DetectForegroundSource(_processName, _windowTitleFilter);
            if (fg == ManualCaptureSource.Edge) return null;
            if (fg == ManualCaptureSource.W11Term)
                return await PollW11TermStateAsync(ct).ConfigureAwait(false);
            if (fg == ManualCaptureSource.Unity)
                return PollUnityState();

            return PollUnityState() ?? await PollW11TermStateAsync(ct).ConfigureAwait(false);
        }

        return PollUnityState();
    }

    private async Task<StateObservation?> PollW11TermStateAsync(CancellationToken ct)
    {
        var instances = W11TermClient.DiscoverInstances();
        if (instances.Count == 0) return null;
        using var pollCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        pollCts.CancelAfter(TimeSpan.FromMilliseconds(1500));

        foreach (var inst in instances)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var obs = await PollW11TermInstanceAsync(inst, _w11TermGate, DateTime.UtcNow, pollCts.Token).ConfigureAwait(false);
                if (obs != null) return obs;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Skip unresponsive or restarting instance and try remaining instances
            }
        }
        return null;
    }

    internal static async Task<StateObservation?> PollW11TermInstanceAsync(
        W11TermInstance inst,
        W11TermSnapshotGate gate,
        DateTime utcNow,
        CancellationToken ct)
    {
        var sessions = await W11TermClient.ListSessionsAsync(inst, ct).ConfigureAwait(false);
        var target = sessions.FirstOrDefault(s => s.Active) ?? sessions.FirstOrDefault(s => s.Visible) ?? sessions.FirstOrDefault();
        if (target == null) return null;

        // Read local terminal text first (0 SSH channels) and only open a side-channel
        // rustmush-tui-snapshot when the pane is new, reconnected, or its screen buffer changed.
        var textSnap = await W11TermClient.GetTextAsync(inst, target.Id, ct).ConfigureAwait(false);
        long connGen = target.ConnectionGeneration > 0 ? target.ConnectionGeneration : textSnap.ConnectionGeneration;
        var paneKey = new W11TermPaneKey(inst.Pid, target.Id, connGen);

        var decision = gate.Decide(paneKey, textSnap.Generation, textSnap.Text, textSnap.AlternateScreen, utcNow);
        if (!decision.ShouldProbe)
            return decision.CachedObservation;

        using var doc = await W11TermClient.TryGetRustmushTuiSnapshotAsync(
            inst,
            target.Id,
            connGen > 0 ? connGen : null,
            ct).ConfigureAwait(false);

        StateObservation? obs = doc != null ? ParseW11TermTuiSnapshot(doc.RootElement) : null;
        gate.RecordProbeResult(paneKey, obs, utcNow);
        return obs;
    }

    internal static StateObservation ParseW11TermTuiSnapshot(System.Text.Json.JsonElement root)
    {
        var modals = new List<string>();
        var tabs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? roomId = null, location = null;
        if (root.TryGetProperty("hud", out var hudEl) && hudEl.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            if (hudEl.TryGetProperty("roomId", out var rEl) && rEl.ValueKind == System.Text.Json.JsonValueKind.String)
                roomId = rEl.GetString();
            if (hudEl.TryGetProperty("locationText", out var lEl) && lEl.ValueKind == System.Text.Json.JsonValueKind.String)
                location = lEl.GetString();
            if (hudEl.TryGetProperty("modals", out var mArr) && mArr.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var m in mArr.EnumerateArray())
                {
                    if (m.TryGetProperty("isOpen", out var openEl) && openEl.ValueKind == System.Text.Json.JsonValueKind.True)
                    {
                        string id = m.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "modal" : "modal";
                        modals.Add(id);
                        if (m.TryGetProperty("activeTab", out var tabEl) && tabEl.ValueKind == System.Text.Json.JsonValueKind.String)
                        {
                            string? t = tabEl.GetString();
                            if (!string.IsNullOrWhiteSpace(t)) tabs[id] = t;
                        }
                    }
                }
            }
        }
        string? activeScreen = root.TryGetProperty("activeScreen", out var scrEl) && scrEl.ValueKind == System.Text.Json.JsonValueKind.String
            ? scrEl.GetString()
            : null;
        return new StateObservation(roomId, location, modals, tabs, activeScreen);
    }

    private StateObservation? PollUnityState()
    {
        var win = WindowCapture.FindTargetWindow(ManualCaptureSource.Unity, _processName, _windowTitleFilter);
        if (win == null) return null;
        var mem = TacSimStateExtractor.Extract(win.ProcessId, win.ExecutablePath);
        if (!mem.Attached || mem.Hud == null) return null;

        var openModals = new List<string>();
        var activeTabs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mem.Hud.Modals)
        {
            if (!m.IsOpen) continue;
            openModals.Add(m.Id);
            if (!string.IsNullOrWhiteSpace(m.ActiveTab))
                activeTabs[m.Id] = m.ActiveTab;
        }
        return new StateObservation(
            RoomId: mem.Hud.RoomId,
            Location: mem.Hud.LocationText,
            OpenModals: openModals,
            ActiveTabs: activeTabs,
            Stage: mem.Hud.StageLabel);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _cts.Cancel(); } catch { }
        bool finished = false;
        try { finished = _loopTask.Wait(TimeSpan.FromSeconds(2)); } catch { finished = true; }
        if (finished) _cts.Dispose();
    }
}
