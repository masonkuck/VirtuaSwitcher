using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using VirtuaSwitcher.Models;

namespace VirtuaSwitcher.Services;

/// <summary>
/// Watches for display-topology changes and, when enabled, re-applies the current preset.
///
/// This counters a common Windows behaviour: when a fullscreen game exits, a TV often drops
/// its HDMI handshake long enough for Windows to treat it as disconnected and fall back to a
/// desktops-only layout. Auto-restore re-applies the last-applied preset to bring the TV back.
/// </summary>
public class DisplayWatchService : IDisposable
{
    // Cap on consecutive re-apply attempts within one episode. Each SetDisplayConfig itself
    // raises another DisplaySettingsChanged, so without a cap a failing restore would loop
    // forever ("getting stuck"). Three attempts is enough for a TV to finish re-handshaking.
    private const int MaxAttempts = 3;

    // Display changes arrive in bursts during a transition. Wait for quiet before acting so we
    // don't fight Windows mid-switch.
    private static readonly TimeSpan DebounceInterval = TimeSpan.FromSeconds(2);

    // If this long passes with no attempt, the next change is treated as a fresh episode and the
    // attempt budget resets. This bounds a tight retry loop while still letting a later game-close
    // get its own full set of attempts.
    private static readonly TimeSpan AttemptResetWindow = TimeSpan.FromSeconds(30);

    private readonly DisplayService _displayService;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _debounceTimer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private int _attempts;
    private TimeSpan _lastAttempt;
    private bool _gaveUpReported;
    private bool _started;
    private bool _restoring;

    /// <summary>Whether auto-restore is active. Set from the view model when the toggle changes.</summary>
    public bool Enabled { get; set; }

    /// <summary>The preset to re-apply — the most recently applied ("current") config.</summary>
    public DisplayPreset? TargetPreset { get; set; }

    /// <summary>
    /// Raised (on the UI thread) with a human-readable status for each restore action, and whether
    /// it is an error. Errors always reach the user; successes only when notifications are on.
    /// </summary>
    public event Action<string, bool>? StatusReported;

    public DisplayWatchService(DisplayService displayService)
    {
        _displayService = displayService;
        _dispatcher = System.Windows.Application.Current.Dispatcher;
        _debounceTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
        {
            Interval = DebounceInterval
        };
        _debounceTimer.Tick += OnDebounceElapsed;
    }

    public void Start()
    {
        if (_started) return;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _started = true;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (!Enabled || TargetPreset is null) return;

        // SystemEvents may raise off the UI thread; marshal the debounce restart onto it.
        _dispatcher.InvokeAsync(() =>
        {
            _debounceTimer.Stop();
            _debounceTimer.Start();
        });
    }

    private async void OnDebounceElapsed(object? sender, EventArgs e)
    {
        _debounceTimer.Stop();

        // A restore already in flight will settle this change via its own display-change event.
        if (_restoring) return;

        // A manual apply is in progress: its target isn't current yet, so check again once it's done.
        if (!_displayService.ApplyGate.Wait(0))
        {
            _debounceTimer.Start();
            return;
        }

        try
        {
            await RestoreIfNeededAsync();
        }
        finally
        {
            _displayService.ApplyGate.Release();
        }
    }

    private async Task RestoreIfNeededAsync()
    {
        var target = TargetPreset;
        if (!Enabled || target is null || !target.HasTopology)
        {
            ResetEpisode();
            return;
        }

        // Already in the desired layout (including right after a successful restore) — settle.
        if (CurrentMatchesTarget(target))
        {
            ResetEpisode();
            return;
        }

        // A long quiet gap means this is a new episode, not a tight loop — refresh the budget.
        if (_attempts > 0 && _clock.Elapsed - _lastAttempt > AttemptResetWindow)
            ResetEpisode();

        if (_attempts >= MaxAttempts)
        {
            if (!_gaveUpReported)
            {
                _gaveUpReported = true;
                StatusReported?.Invoke(
                    $"Auto-restore gave up after {MaxAttempts} attempts — \"{target.Name}\" could not be restored.",
                    true);
            }
            return;
        }

        _attempts++;
        _lastAttempt = _clock.Elapsed;

        // Off the UI thread: SetDisplayConfig can block for seconds during a mode change.
        string? error;
        _restoring = true;
        try
        {
            error = await Task.Run(() => _displayService.ApplyPreset(target));
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        finally
        {
            _restoring = false;
        }

        Diagnostics.Event($"Auto-restore \"{target.Name}\" attempt {_attempts}: {error ?? "ok"}");
        StatusReported?.Invoke(error is null
            ? $"Auto-restore: re-applied \"{target.Name}\" (attempt {_attempts}/{MaxAttempts})."
            : $"Auto-restore attempt {_attempts}/{MaxAttempts} failed: {error}",
            error is not null);

        // A successful ApplyPreset fires another DisplaySettingsChanged → debounce → the match
        // check above settles the episode. A failed one counts toward the attempt cap.
    }

    /// <summary>True when the currently active monitors match the preset's captured monitors.</summary>
    private bool CurrentMatchesTarget(DisplayPreset target)
    {
        if (target.DisplaySummaries.Count == 0) return false;

        var current = _displayService.GetDisplaySummaries();
        if (current.Count != target.DisplaySummaries.Count) return false;

        // Compare the set of monitor names (the part before " — "), ignoring resolution/refresh.
        // The complaint is monitors going inactive, not mode differences, so name-set is the right
        // signal and avoids needless re-applies over trivial mode mismatches.
        var currentNames = current.Select(MonitorName).ToHashSet();
        var targetNames = target.DisplaySummaries.Select(MonitorName).ToHashSet();
        return currentNames.SetEquals(targetNames);
    }

    private static string MonitorName(string summary)
    {
        int sep = summary.IndexOf(" — ", StringComparison.Ordinal);
        return sep >= 0 ? summary[..sep] : summary;
    }

    private void ResetEpisode()
    {
        _attempts = 0;
        _gaveUpReported = false;
    }

    public void Dispose()
    {
        if (_started)
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _debounceTimer.Stop();
        _debounceTimer.Tick -= OnDebounceElapsed;
    }
}
