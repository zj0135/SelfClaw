using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Core.Interfaces;

namespace SelfClaw.Application.Terminal;

/// <summary>
/// UI-framework-agnostic terminal session state machine and output buffer controller.
/// Owns PTY lifecycle, working-directory switching, input rate/size guards, resize, focus,
/// Escape routing, and 33ms output flushing without any dependency on WebView or WPF.
/// </summary>
public sealed class TerminalSessionController : IDisposable, IAsyncDisposable
{
    private const int DefaultColumns = 120;
    private const int DefaultRows = 24;
    private const int MaximumInputLength = 65536;
    private const int MaximumPendingInputs = 32;

    private readonly ITerminalSessionFactory _sessionFactory;
    private readonly IUiDispatcher _dispatcher;
    private readonly IUiTimer _outputTimer;
    private readonly ILogger<TerminalSessionController> _logger;
    private readonly TerminalOutputBuffer _output = new();
    private readonly SemaphoreSlim _transitions = new(1, 1);

    private ITerminalSession? _session;
    private string _workingDirectory = ResolveDefaultWorkingDirectory();
    private int _columns = DefaultColumns;
    private int _rows = DefaultRows;
    private bool _isReady;
    private bool _isDeliveryReady = true;
    private bool _isFocused;
    private int _pendingInputs;
    private bool _disposed;
    private Task? _disposeTask;

    public TerminalSessionController(
        ITerminalSessionFactory sessionFactory,
        IUiDispatcher dispatcher,
        IUiTimerFactory timerFactory,
        ILogger<TerminalSessionController>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sessionFactory);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(timerFactory);

        _sessionFactory = sessionFactory;
        _dispatcher = dispatcher;
        _logger = logger ?? NullLogger<TerminalSessionController>.Instance;
        _outputTimer = timerFactory.Create(TimeSpan.FromMilliseconds(33));
        _outputTimer.Tick += OnOutputTick;
    }

    public event Action<TerminalSessionState>? StateChanged;

    public event Action<string>? OutputAvailable;

    public event Action? FocusRequested;

    public event Action? ClearRequested;

    public bool IsOpen { get; private set; }

    public bool IsRunning => _session is not null;

    public string WorkingDirectory => _workingDirectory;

    public TerminalSessionState GetState() => new(IsOpen, _session is not null, _workingDirectory);

    public async Task MarkViewReadyAsync(int? columns = null, int? rows = null)
    {
        _isReady = true;
        if (columns is int cols && rows is int rowCount)
        {
            Resize(cols, rowCount);
        }

        PublishState();
        if (IsOpen)
        {
            await _transitions.WaitAsync();
            try
            {
                await EnsureSessionAsync();
            }
            finally
            {
                _transitions.Release();
            }
        }
    }

    public void SetDeliveryReady(bool isReady)
    {
        _isDeliveryReady = isReady;
        if (!isReady)
        {
            _isReady = false;
            _isFocused = false;
        }
    }

    public void Resize(int columns, int rows)
    {
        _columns = Math.Max(1, columns);
        _rows = Math.Max(1, rows);
        _session?.Resize(_columns, _rows);
    }

    public void SetFocused(bool isFocused)
        => _isFocused = isFocused && IsOpen;

    public async Task SetOpenAsync(bool isOpen, string? workspaceRootPath)
    {
        await _transitions.WaitAsync();
        try
        {
            IsOpen = isOpen;
            if (!isOpen)
            {
                _isFocused = false;
                PublishState();
                return;
            }

            await UpdateWorkingDirectoryAsync(workspaceRootPath);
            await EnsureSessionAsync();
            PublishState();
        }
        finally
        {
            _transitions.Release();
        }
    }

    public async Task UpdateWorkspaceRootAsync(string? workspaceRootPath)
    {
        await _transitions.WaitAsync();
        try
        {
            if (!IsOpen)
            {
                return;
            }

            var nextWorkingDirectory = ResolveWorkingDirectory(workspaceRootPath);
            if (PathsEqual(_workingDirectory, nextWorkingDirectory))
            {
                return;
            }

            _workingDirectory = nextWorkingDirectory;
            await StopSessionAsync();
            await EnsureSessionAsync();
            PublishState();
        }
        finally
        {
            _transitions.Release();
        }
    }

    public async Task WriteInputAsync(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length > MaximumInputLength)
        {
            throw new ArgumentException("Terminal input exceeds 64 KiB of characters.");
        }

        if (Interlocked.Increment(ref _pendingInputs) > MaximumPendingInputs)
        {
            Interlocked.Decrement(ref _pendingInputs);
            throw new InvalidOperationException("Terminal input is busy; please retry.");
        }

        try
        {
            var session = _session;
            if (session is not null)
            {
                await session.WriteInputAsync(input).ConfigureAwait(false);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _pendingInputs);
        }
    }

    public async Task<bool> TryWriteEscapeAsync()
    {
        if (!_isFocused || _session is null)
        {
            return false;
        }

        await WriteInputAsync("\x1b").ConfigureAwait(false);
        return true;
    }

    public async Task RestartSessionAsync()
    {
        await _transitions.WaitAsync();
        try
        {
            await StopSessionAsync();
            ClearRequested?.Invoke();
            if (IsOpen)
            {
                await EnsureSessionAsync();
            }
        }
        finally
        {
            _transitions.Release();
        }
    }

    public void PublishState() => StateChanged?.Invoke(GetState());

    public void RequestFocus() => FocusRequested?.Invoke();

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public ValueTask DisposeAsync() => new(_disposeTask ??= DisposeCoreAsync());

    internal void FlushOutput()
    {
        if (_disposed || !IsOpen || !_isReady || !_isDeliveryReady)
        {
            return;
        }

        var text = _output.Drain();
        if (text.Length > 0)
        {
            OutputAvailable?.Invoke(text);
        }
    }

    private async Task DisposeCoreAsync()
    {
        _disposed = true;
        _outputTimer.Stop();
        _outputTimer.Tick -= OnOutputTick;
        _outputTimer.Dispose();
        await _transitions.WaitAsync();
        try
        {
            await StopSessionAsync();
        }
        finally
        {
            _transitions.Release();
        }
    }

    private void OnOutputTick(object? sender, EventArgs e) => FlushOutput();

    private async Task UpdateWorkingDirectoryAsync(string? workspaceRootPath)
    {
        var nextWorkingDirectory = ResolveWorkingDirectory(workspaceRootPath);
        if (PathsEqual(_workingDirectory, nextWorkingDirectory))
        {
            return;
        }

        _workingDirectory = nextWorkingDirectory;
        await StopSessionAsync();
    }

    private async Task EnsureSessionAsync()
    {
        if (_disposed || !_isReady || _session is not null)
        {
            return;
        }

        try
        {
            var session = _sessionFactory.Create(_workingDirectory, _columns, _rows);
            _session = session;
            _output.Reset(session);
            _outputTimer.Start();
            session.OutputReceived += OnOutputReceived;
            session.Exited += OnExited;
            session.Start();
            PublishState();
            RequestFocus();
        }
        catch (OperationCanceledException)
        {
            await StopSessionAsync();
            throw;
        }
        catch (Exception exception)
        {
            await StopSessionAsync();
            OutputAvailable?.Invoke($"\r\nFailed to start terminal: {exception.Message}\r\n");
        }
    }

    private async Task StopSessionAsync()
    {
        var session = _session;
        _session = null;
        if (session is null)
        {
            return;
        }

        session.OutputReceived -= OnOutputReceived;
        session.Exited -= OnExited;
        await session.DisposeAsync();
        _isFocused = false;
        PublishState();
    }

    private void OnOutputReceived(object? sender, string data) => _output.Append(sender, data);

    private void OnExited(object? sender, int? exitCode)
    {
        if (_disposed || _dispatcher.IsShuttingDown)
        {
            return;
        }

        _dispatcher.Post(() => _ = HandleExitedSessionAsync(sender, exitCode));
    }

    private async Task HandleExitedSessionAsync(object? sender, int? exitCode)
    {
        try
        {
            await CompleteExitedSessionAsync(sender, exitCode);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Terminal exit cleanup failed.");
        }
    }

    private async Task CompleteExitedSessionAsync(object? sender, int? exitCode)
    {
        await _transitions.WaitAsync();
        try
        {
            if (sender is not ITerminalSession exited || !ReferenceEquals(exited, _session))
            {
                return;
            }

            _output.Append(
                sender,
                exitCode is int code
                    ? $"\r\n[terminal exited with code {code}]\r\n"
                    : "\r\n[terminal exited]\r\n");
            FlushOutput();
            await StopSessionAsync();
        }
        finally
        {
            _transitions.Release();
        }
    }

    private static string ResolveWorkingDirectory(string? workspaceRootPath)
        => !string.IsNullOrWhiteSpace(workspaceRootPath) && Directory.Exists(workspaceRootPath)
            ? workspaceRootPath
            : ResolveDefaultWorkingDirectory();

    private static string ResolveDefaultWorkingDirectory()
    {
        var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (!string.IsNullOrWhiteSpace(desktopPath) && Directory.Exists(desktopPath))
        {
            return desktopPath;
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrWhiteSpace(userProfile) ? AppContext.BaseDirectory : userProfile;
    }

    private static bool PathsEqual(string left, string right)
        => string.Equals(
            Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
}
