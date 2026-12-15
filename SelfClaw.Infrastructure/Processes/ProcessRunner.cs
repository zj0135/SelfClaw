using System.Diagnostics;
using System.Text;
using SelfClaw.Core.Interfaces;

namespace SelfClaw.Infrastructure.Processes;

/// <summary>
/// Runs a child process with bounded output, full-tree cancellation and a hard timeout. Every
/// process-launching feature shares this one implementation: the drain loop has to keep reading both
/// pipes after the caller stops caring or the child blocks on a full pipe and never exits.
/// </summary>
internal static class ProcessRunner
{
    internal const int MaxOutputCharacters = 24_000;
    internal const int MinTimeoutSeconds = 1;
    internal const int MaxTimeoutSeconds = 600;

    internal static int ClampTimeoutSeconds(int timeoutSeconds)
        => Math.Clamp(timeoutSeconds, MinTimeoutSeconds, MaxTimeoutSeconds);

    /// <param name="timeoutSubject">
    /// Named in the timeout message, e.g. "PowerShell command", so the failure still reads like the
    /// feature the user invoked.
    /// </param>
    internal static async Task<ProcessRunResult> RunAsync(
        ProcessStartInfo startInfo,
        int timeoutSeconds,
        string timeoutSubject,
        CancellationToken cancellationToken = default,
        IProcessJobFactory? processJobFactory = null)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        cancellationToken.ThrowIfCancellationRequested();
        startInfo.UseShellExecute = false;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.CreateNoWindow = true;
        // UTF-8 is the right decode for every caller that emits it deliberately (PowerShell is scripted to,
        // bash and the CLIs are native UTF-8); a caller whose child writes another code page sets its own
        // encodings on the start info first, because there is no way to detect it from the byte stream.
        startInfo.StandardOutputEncoding ??= Encoding.UTF8;
        startInfo.StandardErrorEncoding ??= Encoding.UTF8;
        var boundedTimeoutSeconds = ClampTimeoutSeconds(timeoutSeconds);
        var timeout = TimeSpan.FromSeconds(boundedTimeoutSeconds);

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start '{startInfo.FileName}'.");
        }

        // Enrolled immediately after the start, before the first read, so the command cannot get far enough
        // to spawn a service that would miss the job. A job that cannot be created (or a process that exits
        // first) leaves the tree kill below as the only owner, which is the previous behaviour.
        using var job = (processJobFactory ?? NullProcessJobFactory.Instance).TryCreate();
        var ownsJob = job?.TryAssign(process) == true;
        var completedNormally = false;

        using var drainCancellation = new CancellationTokenSource();
        var standardOutputTask = DrainAsync(process.StandardOutput, drainCancellation.Token);
        var standardErrorTask = DrainAsync(process.StandardError, drainCancellation.Token);
        var drains = Task.WhenAll(standardOutputTask, standardErrorTask);

        using var registration = cancellationToken.Register(() =>
        {
            // The job dies first because it is the only handle on a service the command detached; the tree
            // kill then covers a command whose descendants never entered the job.
            if (ownsJob)
            {
                job!.Terminate();
            }

            ProcessTree.TryKill(process);
        });
        try
        {
            await Task.WhenAll(process.WaitForExitAsync(cancellationToken), drains)
                .WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
            // The cancellation callback kills the process, which can let the wait above complete
            // normally before the token is observed; caller cancellation stays authoritative.
            cancellationToken.ThrowIfCancellationRequested();
            var standardOutput = await standardOutputTask.ConfigureAwait(false);
            var standardError = await standardErrorTask.ConfigureAwait(false);
            completedNormally = true;
            return new ProcessRunResult(
                process.ExitCode,
                standardOutput.Text,
                standardError.Text,
                standardOutput.Truncated || standardError.Truncated);
        }
        catch (TimeoutException exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException(
                $"The {timeoutSubject} timed out after {boundedTimeoutSeconds} seconds.", exception);
        }
        finally
        {
            if (ownsJob)
            {
                // A command that finished on its own may have started something meant to outlive it
                // (`start chrome`, `code .`); every other ending owns everything it started.
                if (completedNormally)
                {
                    job!.Detach();
                }
                else
                {
                    job!.Terminate();
                }
            }

            ProcessTree.TryKill(process);
            // These readers use an internal shutdown token; caller cancellation still propagates
            // from the wait above, while inherited pipes get at most two seconds to close.
            drainCancellation.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                await drains.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (drainCancellation.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
    }

    private static async Task<(string Text, bool Truncated)> DrainAsync(
        StreamReader reader,
        CancellationToken cancellationToken)
    {
        var output = new StringBuilder(MaxOutputCharacters);
        var buffer = new char[4096];
        var truncated = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
        {
            var retained = Math.Min(read, MaxOutputCharacters - output.Length);
            output.Append(buffer, 0, retained);
            truncated |= retained < read;
        }

        if (truncated && output.Length > 0 && char.IsHighSurrogate(output[^1]))
        {
            output.Length--;
        }

        return (output.ToString(), truncated);
    }
}
