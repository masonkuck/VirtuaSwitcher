using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Timer = System.Threading.Timer;

namespace VirtuaSwitcher.Services;

/// <summary>
/// Local-only health logging. Nothing here leaves the machine.
///
/// Writes to %LOCALAPPDATA%\VirtuaSwitcher\logs:
///   metrics-yyyyMMdd.csv  one row a minute: memory (managed vs native), handles, threads, exceptions
///   events-yyyyMMdd.log   startup, preset applies, sleep/wake, display changes, UI hangs, crashes
///   dumps\                process dumps taken at memory thresholds or on a long UI hang
///
/// It is also the safety net: it warns at <see cref="WarnBytes"/> and shuts the app down cleanly at
/// <see cref="StopBytes"/>, so a leak can't exhaust the whole system's memory again.
/// Every entry point swallows its own errors: diagnostics must never take the app down.
/// </summary>
public static class Diagnostics
{
    private const long OneGiB = 1024L * 1024 * 1024;
    private const long WarnBytes = 4 * OneGiB;
    private const long StopBytes = 16 * OneGiB;
    private static readonly long[] DumpThresholds = [OneGiB, WarnBytes];

    private const int MetricsIntervalMs = 60_000;
    private const int UiPingIntervalMs = 5_000;
    private const int UiHangLogMs = 5_000;
    private const int UiHangDumpMs = 15_000;
    private const int LogRetentionDays = 30;
    private const int DumpsToKeep = 3;
    private const int ForcedExitAfterSamples = 2;

    private const string MetricsHeader =
        "time,uptime_min,private_mb,working_set_mb,gc_heap_mb,gc_committed_mb,native_est_mb," +
        "handles,gdi,user,threads,exceptions,threadpool_items,threadpool_pending,lock_contentions," +
        "gen0,gen1,gen2,timers";

    private static readonly string LogDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VirtuaSwitcher", "logs");
    private static readonly object FileLock = new();
    private static readonly ConcurrentDictionary<string, long> ExceptionCounts = new();
    private static readonly Stopwatch Uptime = Stopwatch.StartNew();

    [ThreadStatic] private static bool _inExceptionHook;

    private static Timer? _metricsTimer;
    private static Timer? _uiPingTimer;
    private static Dispatcher? _dispatcher;
    private static long _totalExceptions;
    private static long _lastExceptions;
    private static long _lastThreadPoolItems;
    private static long _lastContentions;
    private static int _dumpIndex;
    private static bool _warned;
    private static int _stoppingSamples;

    // UI hang watchdog state (only touched from the ping timer, except _pingAnsweredAt)
    private static long _lastPingTickMs;
    private static long _pingSentAtMs;
    private static long _pingAnsweredAtMs;
    private static bool _pingOutstanding;
    private static bool _hangLogged;
    private static bool _hangDumped;

    /// <summary>Raised off the UI thread when memory crosses the warning line.</summary>
    public static event Action<string>? MemoryWarning;

    /// <summary>Raised off the UI thread when memory crosses the hard limit; the app should exit.</summary>
    public static event Action<string>? MemoryLimitReached;

    public static void Start(Dispatcher dispatcher)
    {
        try
        {
            _dispatcher = dispatcher;
            Directory.CreateDirectory(LogDir);
            PruneOldFiles(); // Swallows its own failures: a stuck old file must not disable diagnostics.

            var version = Assembly.GetEntryAssembly()?
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            Event($"=== Start v{version} pid={Environment.ProcessId} " +
                  $"path={Environment.ProcessPath} cwd={Environment.CurrentDirectory} " +
                  $"runtime={Environment.Version} {RuntimeInformation.ProcessArchitecture}");

            AppDomain.CurrentDomain.FirstChanceException += (_, e) => OnFirstChance(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                Event($"CRASH unhandled (terminating={e.IsTerminating}): {e.ExceptionObject}");
            TaskScheduler.UnobservedTaskException += (_, e) =>
                Event($"Unobserved task exception: {e.Exception}");
            dispatcher.UnhandledException += (_, e) =>
                Event($"CRASH UI thread exception: {e.Exception}");

            SystemEvents.PowerModeChanged += (_, e) =>
            {
                Event($"Power: {e.Mode}");
                _pingOutstanding = false; // Time asleep must not read as a UI hang.
            };
            SystemEvents.DisplaySettingsChanged += (_, _) => Event("Display settings changed");
            SystemEvents.SessionSwitch += (_, e) => Event($"Session: {e.Reason}");

            _lastPingTickMs = Uptime.ElapsedMilliseconds;
            _metricsTimer = new Timer(_ => Sample(), null, 0, MetricsIntervalMs);
            _uiPingTimer = new Timer(_ => CheckUiThread(), null, UiPingIntervalMs, UiPingIntervalMs);
        }
        catch
        {
            // Diagnostics must never stop the app from starting.
        }
    }

    public static void Stop()
    {
        if (_dispatcher is null) return; // Never started (e.g. a second instance that is closing).
        Event("=== Clean exit");
        _metricsTimer?.Dispose();
        _uiPingTimer?.Dispose();
    }

    public static void Event(string message)
    {
        try
        {
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}";
            lock (FileLock)
                File.AppendAllText(Path.Combine(LogDir, $"events-{DateTime.Now:yyyyMMdd}.log"), line);
        }
        catch
        {
            // Never let logging fail the caller.
        }
    }

    private static void OnFirstChance(Exception ex)
    {
        // Logging can itself throw inside this hook, so guard against recursion.
        if (_inExceptionHook) return;
        _inExceptionHook = true;
        try
        {
            Interlocked.Increment(ref _totalExceptions);
            var type = ex.GetType().FullName ?? "?";
            // The stack is only worth its cost the first time each type is seen.
            if (ExceptionCounts.AddOrUpdate(type, 1, (_, n) => n + 1) == 1)
                Event($"First {type}: {ex.Message}{Environment.NewLine}{Environment.StackTrace}");
        }
        catch
        {
            // Never let logging fail the caller.
        }
        finally
        {
            _inExceptionHook = false;
        }
    }

    private static void Sample()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            long privateBytes = process.PrivateMemorySize64;
            long committed = GC.GetGCMemoryInfo().TotalCommittedBytes;

            long exceptions = Interlocked.Read(ref _totalExceptions);
            long items = ThreadPool.CompletedWorkItemCount;
            long contentions = Monitor.LockContentionCount;

            string row = string.Join(',',
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                (long)Uptime.Elapsed.TotalMinutes,
                ToMb(privateBytes),
                ToMb(process.WorkingSet64),
                ToMb(GC.GetTotalMemory(false)),
                ToMb(committed),
                ToMb(privateBytes - committed),
                process.HandleCount,
                GetGuiResources(process.Handle, 0),
                GetGuiResources(process.Handle, 1),
                process.Threads.Count,
                exceptions - _lastExceptions,
                items - _lastThreadPoolItems,
                ThreadPool.PendingWorkItemCount,
                contentions - _lastContentions,
                GC.CollectionCount(0),
                GC.CollectionCount(1),
                GC.CollectionCount(2),
                Timer.ActiveCount);

            _lastExceptions = exceptions;
            _lastThreadPoolItems = items;
            _lastContentions = contentions;

            var path = Path.Combine(LogDir, $"metrics-{DateTime.Now:yyyyMMdd}.csv");
            lock (FileLock)
            {
                if (!File.Exists(path))
                    File.AppendAllText(path, MetricsHeader + Environment.NewLine);
                File.AppendAllText(path, row + Environment.NewLine);
            }

            CheckMemory(privateBytes, committed);
        }
        catch (Exception ex)
        {
            Event($"Metrics sample failed: {ex.Message}");
        }
    }

    private static void CheckMemory(long privateBytes, long committed)
    {
        while (_dumpIndex < DumpThresholds.Length && privateBytes >= DumpThresholds[_dumpIndex])
        {
            Event($"MEMORY crossed {ToMb(DumpThresholds[_dumpIndex])} MB: private={ToMb(privateBytes)} MB " +
                  $"gc_committed={ToMb(committed)} MB");
            WriteDump($"memory-{ToMb(DumpThresholds[_dumpIndex])}mb");
            _dumpIndex++;
        }

        if (privateBytes >= WarnBytes && !_warned)
        {
            _warned = true;
            MemoryWarning?.Invoke($"VirtuaSwitcher is using {privateBytes / OneGiB} GB of memory. " +
                                  "Details are in its logs folder.");
        }

        if (privateBytes < StopBytes) return;

        if (_stoppingSamples++ == 0)
        {
            Event($"MEMORY limit reached at {ToMb(privateBytes)} MB, shutting down to protect the system");
            MemoryLimitReached?.Invoke($"VirtuaSwitcher reached {privateBytes / OneGiB} GB of memory and is closing " +
                                       "to protect your PC. Details are in its logs folder.");
        }
        else if (_stoppingSamples > ForcedExitAfterSamples)
        {
            // The clean shutdown needs the UI thread; if that's hung, the system still comes first.
            Event("MEMORY limit: clean shutdown did not complete, forcing exit");
            // Not Environment.Exit: its shutdown handlers can block on the hung UI thread.
            Environment.FailFast("VirtuaSwitcher memory limit reached and clean shutdown did not complete.");
        }
    }

    private static void CheckUiThread()
    {
        try
        {
            long now = Uptime.ElapsedMilliseconds;
            long sinceLastTick = now - _lastPingTickMs;
            _lastPingTickMs = now;

            // A big gap between ticks means the whole machine paused (sleep), not the UI thread.
            if (sinceLastTick > UiPingIntervalMs * 3)
                _pingOutstanding = false;

            if (_pingOutstanding)
            {
                long waited = now - _pingSentAtMs;
                if (waited >= UiHangLogMs && !_hangLogged)
                {
                    _hangLogged = true;
                    Event($"UI HANG: UI thread unresponsive for {waited} ms");
                }
                if (waited >= UiHangDumpMs && !_hangDumped)
                {
                    _hangDumped = true;
                    Event($"UI HANG: still unresponsive after {waited} ms, writing dump");
                    WriteDump("ui-hang");
                }
                return;
            }

            if (_hangLogged)
            {
                Event($"UI HANG ended after about {Volatile.Read(ref _pingAnsweredAtMs) - _pingSentAtMs} ms");
                _hangLogged = false;
            }

            _pingSentAtMs = now;
            _pingOutstanding = true;
            _dispatcher?.InvokeAsync(() =>
            {
                Volatile.Write(ref _pingAnsweredAtMs, Uptime.ElapsedMilliseconds);
                _pingOutstanding = false;
            }, DispatcherPriority.Normal);
        }
        catch
        {
            // Never let logging fail the caller.
        }
    }

    private static int _dumping;

    private static void WriteDump(string reason)
    {
        // The metrics and UI-watchdog timers can both ask for a dump; a full dump takes longer than
        // either timer's period, so let only one run at a time.
        if (Interlocked.Exchange(ref _dumping, 1) == 1)
        {
            Event($"Dump skipped ({reason}): another dump is in progress");
            return;
        }

        try
        {
            var dir = Path.Combine(LogDir, "dumps");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss}-{reason}.dmp");

            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var process = Process.GetCurrentProcess())
            {
                bool ok = MiniDumpWriteDump(process.Handle, (uint)process.Id, file.SafeFileHandle,
                    MiniDumpFullWithThreadsAndHandles, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                Event(ok ? $"Dump written: {path}" : $"Dump failed (win32 {Marshal.GetLastWin32Error()})");
            }

            foreach (var old in new DirectoryInfo(dir).GetFiles("*.dmp")
                         .OrderByDescending(f => f.LastWriteTimeUtc).Skip(DumpsToKeep))
                old.Delete();
        }
        catch (Exception ex)
        {
            Event($"Dump failed: {ex.Message}");
        }
        finally
        {
            Volatile.Write(ref _dumping, 0);
        }
    }

    private static void PruneOldFiles()
    {
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-LogRetentionDays);
            foreach (var file in new DirectoryInfo(LogDir).GetFiles())
            {
                if (file.LastWriteTimeUtc >= cutoff) continue;
                try { file.Delete(); }
                catch { /* Locked or read-only: try again next start. */ }
            }
        }
        catch
        {
            // Never let housekeeping stop diagnostics.
        }
    }

    private static long ToMb(long bytes) => bytes / (1024 * 1024);

    // MiniDumpWithFullMemory | WithHandleData | WithUnloadedModules | WithThreadInfo
    private const uint MiniDumpFullWithThreadsAndHandles = 0x2 | 0x4 | 0x20 | 0x1000;

    [DllImport("dbghelp.dll", SetLastError = true)]
    private static extern bool MiniDumpWriteDump(IntPtr process, uint processId, SafeFileHandle file, uint type,
        IntPtr exceptionParam, IntPtr userStreamParam, IntPtr callbackParam);

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(IntPtr process, uint flags);
}
