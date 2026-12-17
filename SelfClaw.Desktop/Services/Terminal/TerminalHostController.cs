using System.Text.Json;
using SelfClaw.Application.Terminal;
using SelfClaw.Core.Interfaces;
using SelfClaw.Desktop.Services.WebView;

namespace SelfClaw.Desktop.Services.Terminal;

/// <summary>
/// Thin WebView protocol adapter bridging <c>terminal-*</c> messages and push events onto
/// <see cref="TerminalSessionController"/>.
/// </summary>
public sealed class TerminalHostController : IDisposable, IAsyncDisposable
{
    private readonly TerminalSessionController _controller;
    private readonly WebViewHostChannel _webViewHostChannel;
    private readonly IUiDispatcher _dispatcher;
    private int _disposed;

    internal TerminalHostController(
        TerminalSessionController controller,
        WebViewHostChannel webViewHostChannel,
        IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(webViewHostChannel);
        ArgumentNullException.ThrowIfNull(dispatcher);

        _controller = controller;
        _webViewHostChannel = webViewHostChannel;
        _dispatcher = dispatcher;
        _controller.SetDeliveryReady(_webViewHostChannel.IsReady);
        _controller.StateChanged += OnStateChanged;
        _controller.OutputAvailable += OnOutputAvailable;
        _controller.FocusRequested += OnFocusRequested;
        _controller.ClearRequested += OnClearRequested;
        _webViewHostChannel.ReadyChanged += OnReadyChanged;
    }

    public bool IsOpen => _controller.IsOpen;

    public async Task<bool> TryHandleMessageAsync(string type, JsonElement payload)
    {
        switch (type)
        {
            case "terminal-ready":
            {
                var (cols, rows) = TryReadSize(payload);
                await _controller.MarkViewReadyAsync(cols, rows);
                return true;
            }
            case "terminal-input":
                if (_controller.IsRunning && payload.TryGetProperty("data", out var dataElement))
                {
                    await _controller.WriteInputAsync(dataElement.GetString() ?? string.Empty);
                }
                return true;
            case "terminal-resize":
            {
                var (cols, rows) = TryReadSize(payload);
                if (cols is int columns && rows is int rowCount)
                {
                    _controller.Resize(columns, rowCount);
                }
                return true;
            }
            case "terminal-focus-change":
            {
                var isFocused = payload.TryGetProperty("isFocused", out var focusedElement) &&
                                focusedElement.GetBoolean();
                _controller.SetFocused(isFocused);
                return true;
            }
            case "terminal-close":
                await _controller.SetOpenAsync(false, workspaceRootPath: null);
                return true;
            case "terminal-restart":
                await _controller.RestartSessionAsync();
                return true;
            default:
                return false;
        }
    }

    public Task SetOpenAsync(bool isOpen, string? workspaceRootPath)
        => _controller.SetOpenAsync(isOpen, workspaceRootPath);

    public Task UpdateWorkspaceRootAsync(string? workspaceRootPath)
        => _controller.UpdateWorkspaceRootAsync(workspaceRootPath);

    public Task<bool> TryWriteEscapeAsync()
        => _controller.TryWriteEscapeAsync();

    public void PublishState() => _controller.PublishState();

    public void Focus() => _controller.RequestFocus();

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _webViewHostChannel.ReadyChanged -= OnReadyChanged;
            _controller.StateChanged -= OnStateChanged;
            _controller.OutputAvailable -= OnOutputAvailable;
            _controller.FocusRequested -= OnFocusRequested;
            _controller.ClearRequested -= OnClearRequested;
        }

        await _controller.DisposeAsync();
    }

    private void OnReadyChanged(bool ready) => _controller.SetDeliveryReady(ready);

    private void OnStateChanged(TerminalSessionState state)
        => PostPushOnUi(new
        {
            type = "terminal-state",
            isOpen = state.IsOpen,
            isRunning = state.IsRunning,
            cwd = state.WorkingDirectory
        });

    private void OnOutputAvailable(string data)
        => PostPushOnUi(new
        {
            type = "terminal-output",
            data
        });

    private void OnFocusRequested()
        => PostPushOnUi(new { type = "terminal-focus" });

    private void OnClearRequested()
        => PostPushOnUi(new { type = "terminal-clear" });

    private void PostPushOnUi(object payload)
    {
        if (Volatile.Read(ref _disposed) != 0 || _dispatcher.IsShuttingDown)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            _webViewHostChannel.PostPush(payload);
            return;
        }

        _dispatcher.Post(() =>
        {
            if (Volatile.Read(ref _disposed) == 0 && !_dispatcher.IsShuttingDown)
            {
                _webViewHostChannel.PostPush(payload);
            }
        });
    }

    private static (int? Columns, int? Rows) TryReadSize(JsonElement payload)
        => payload.TryGetProperty("cols", out var columnsElement) &&
           payload.TryGetProperty("rows", out var rowsElement)
            ? (columnsElement.GetInt32(), rowsElement.GetInt32())
            : (null, null);
}
