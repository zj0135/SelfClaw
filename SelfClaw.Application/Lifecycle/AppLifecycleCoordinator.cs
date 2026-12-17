using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Application.Approvals;
using SelfClaw.Application.Questions;
using SelfClaw.Application.Runtime;
using SelfClaw.Application.Terminal;

namespace SelfClaw.Application.Lifecycle;

/// <summary>
/// Orchestrates application shutdown strictly in the 5-step invariant order:
/// 1) stop admissions -> 2) cancel and wait active work -> 3) release UI callbacks ->
/// 4) dispose host services -> 5) stop shell. Also provides a synchronous emergency fallback
/// for abnormal shell exits.
/// </summary>
public sealed class AppLifecycleCoordinator
{
    public static readonly TimeSpan DefaultShutdownTimeout = TimeSpan.FromSeconds(20);

    private readonly ConversationRunCoordinator _runs;
    private readonly ToolApprovalCoordinator _approvals;
    private readonly UserQuestionCoordinator _questions;
    private readonly TerminalSessionController _terminal;
    private readonly IReadOnlyList<IShellShutdownHook> _shellHooks;
    private readonly TimeSpan _shutdownTimeout;
    private readonly ILogger<AppLifecycleCoordinator> _logger;
    private readonly object _gate = new();

    private Task? _shutdownTask;
    private int _shutdownCompleted;

    public AppLifecycleCoordinator(
        ConversationRunCoordinator runs,
        ToolApprovalCoordinator approvals,
        UserQuestionCoordinator questions,
        TerminalSessionController terminal,
        IEnumerable<IShellShutdownHook> shellHooks,
        ILogger<AppLifecycleCoordinator>? logger = null)
        : this(runs, approvals, questions, terminal, shellHooks, DefaultShutdownTimeout, logger)
    {
    }

    internal AppLifecycleCoordinator(
        ConversationRunCoordinator runs,
        ToolApprovalCoordinator approvals,
        UserQuestionCoordinator questions,
        TerminalSessionController terminal,
        IEnumerable<IShellShutdownHook> shellHooks,
        TimeSpan shutdownTimeout,
        ILogger<AppLifecycleCoordinator>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(questions);
        ArgumentNullException.ThrowIfNull(terminal);
        ArgumentNullException.ThrowIfNull(shellHooks);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(shutdownTimeout, TimeSpan.Zero);

        _runs = runs;
        _approvals = approvals;
        _questions = questions;
        _terminal = terminal;
        _shellHooks = shellHooks.ToArray();
        _shutdownTimeout = shutdownTimeout;
        _logger = logger ?? NullLogger<AppLifecycleCoordinator>.Instance;
    }

    public bool IsShuttingDown
    {
        get
        {
            lock (_gate)
            {
                return _shutdownTask is not null;
            }
        }
    }

    public bool IsShutdownCompleted => Volatile.Read(ref _shutdownCompleted) != 0;

    public Task RequestShutdownAsync(
        IHost? host,
        Task? startupTask = null,
        int exitCode = 0)
    {
        lock (_gate)
        {
            return _shutdownTask ??= ShutdownAfterStartupAsync(host, startupTask, exitCode);
        }
    }

    public Task ShutdownAfterStartupFailureAsync(
        IHost? host,
        int exitCode = -1)
    {
        lock (_gate)
        {
            return _shutdownTask ??= ShutdownCoreAsync(host, exitCode);
        }
    }

    public void RunEmergencyCleanup()
    {
        InvokeSafe(_approvals.RejectAll, "Emergency tool approval rejection failed.");
        InvokeSafe(_questions.DismissAll, "Emergency user question dismissal failed.");

        foreach (var hook in _shellHooks)
        {
            InvokeSafe(hook.OnEmergencyCleanup, "Synchronous shell emergency cleanup failed.");
        }
    }

    private async Task ShutdownAfterStartupAsync(IHost? host, Task? startupTask, int exitCode)
    {
        if (startupTask is not null)
        {
            try
            {
                await startupTask.WaitAsync(_shutdownTimeout);
            }
            catch (TimeoutException exception)
            {
                _logger.LogError(exception, "Initialization did not settle before shutdown.");
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Initialization faulted before shutdown.");
            }
        }

        await ShutdownCoreAsync(host, exitCode);
    }

    private async Task ShutdownCoreAsync(IHost? host, int exitCode)
    {
        using var cancellation = new CancellationTokenSource();
        var timedOut = false;

        try
        {
            // Step 1: Stop admissions across shell hooks and application coordinators.
            var hookDrainTasks = StartShellStopAdmissions(cancellation.Token);
            _runs.StopAdmissions();
            _approvals.RejectAll();
            _questions.DismissAll();

            // Step 2: Cancel and wait for active work within the shutdown budget.
            var activeWork = new List<Task>(hookDrainTasks.Length + 3);
            activeWork.AddRange(hookDrainTasks);
            if (host is not null)
            {
                activeWork.Add(host.StopAsync(cancellation.Token));
            }

            activeWork.Add(_terminal.DisposeAsync().AsTask());
            activeWork.Add(_runs.StopAsync(cancellation.Token));

            await Task.WhenAll(activeWork).WaitAsync(_shutdownTimeout);
        }
        catch (TimeoutException)
        {
            timedOut = true;
            await cancellation.CancelAsync();
            _logger.LogError(
                "Application shutdown exceeded its {Seconds} second budget; unfinished work may require recovery.",
                _shutdownTimeout.TotalSeconds);
            exitCode = -1;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Application shutdown failed.");
            exitCode = -1;
        }
        finally
        {
            // Step 3: Release shell UI callbacks and shell-owned UI resources before disposing services.
            ReleaseShellUi();

            // Step 4: Dispose host services (skipped if Step 2 timed out to avoid hanging indefinitely).
            if (!timedOut)
            {
                if (await DisposeHostAsync(host))
                {
                    Interlocked.Exchange(ref _shutdownCompleted, 1);
                }
                else
                {
                    exitCode = -1;
                }
            }

            // Step 5: Stop shell with the computed exit code.
            StopShells(exitCode);
        }
    }

    private Task[] StartShellStopAdmissions(CancellationToken cancellationToken)
    {
        if (_shellHooks.Count == 0)
        {
            return [];
        }

        var tasks = new Task[_shellHooks.Count];
        for (var i = 0; i < _shellHooks.Count; i++)
        {
            tasks[i] = StopHookAdmissionsAsync(_shellHooks[i], cancellationToken);
        }

        return tasks;
    }

    private async Task StopHookAdmissionsAsync(IShellShutdownHook hook, CancellationToken cancellationToken)
    {
        try
        {
            await hook.StopAdmissionsAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Shell shutdown hook failed while stopping admissions.");
        }
    }

    private void ReleaseShellUi()
    {
        foreach (var hook in _shellHooks)
        {
            InvokeSafe(hook.ReleaseUi, "Shell shutdown hook failed while releasing UI callbacks.");
        }
    }

    private async Task<bool> DisposeHostAsync(IHost? host)
    {
        if (host is null)
        {
            return true;
        }

        try
        {
            if (host is IAsyncDisposable asyncHost)
            {
                await asyncHost.DisposeAsync().AsTask().WaitAsync(_shutdownTimeout);
            }
            else
            {
                host.Dispose();
            }

            return true;
        }
        catch (TimeoutException)
        {
            _logger.LogError(
                "Host disposal exceeded its {Seconds} second budget during shutdown.",
                _shutdownTimeout.TotalSeconds);
            return false;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Host disposal failed during shutdown.");
            return false;
        }
    }

    private void StopShells(int exitCode)
    {
        foreach (var hook in _shellHooks)
        {
            InvokeSafe(() => hook.StopShell(exitCode), "Shell shutdown hook failed while stopping shell.");
        }
    }

    private void InvokeSafe(Action action, string errorMessage)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "{Message}", errorMessage);
        }
    }
}
