using System.Text.Json;
using SelfClaw.Application.Terminal;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Presentation.Terminal;

namespace SelfClaw.Desktop.Services.Terminal;

/// <summary>
/// Thin WebView protocol adapter bridging <c>terminal-*</c> messages and push events onto
/// <see cref="TerminalPaneViewModel"/>.
/// </summary>
public sealed class TerminalHostController : IDisposable, IAsyncDisposable
{
    private readonly TerminalPaneViewModel _viewModel;
    private readonly WebViewHostChannel _webViewHostChannel;
    private int _disposed;

    internal TerminalHostController(
        TerminalPaneViewModel viewModel,
        WebViewHostChannel webViewHostChannel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(webViewHostChannel);

        _viewModel = viewModel;
        _webViewHostChannel = webViewHostChannel;
        _viewModel.SetDeliveryReady(_webViewHostChannel.IsReady);
        _viewModel.StateChanged += OnStateChanged;
        _viewModel.OutputReceived += OnOutputReceived;
        _viewModel.FocusRequested += OnFocusRequested;
        _viewModel.ClearRequested += OnClearRequested;
        _webViewHostChannel.ReadyChanged += OnReadyChanged;
    }

    public bool IsOpen => _viewModel.IsOpen;

    public async Task<bool> TryHandleMessageAsync(string type, JsonElement payload)
    {
        switch (type)
        {
            case "terminal-ready":
            {
                var (cols, rows) = TryReadSize(payload);
                await _viewModel.MarkViewReadyAsync(cols, rows);
                return true;
            }
            case "terminal-input":
                if (_viewModel.IsRunning && payload.TryGetProperty("data", out var dataElement))
                {
                    await _viewModel.WriteInputAsync(dataElement.GetString() ?? string.Empty);
                }
                return true;
            case "terminal-resize":
            {
                var (cols, rows) = TryReadSize(payload);
                if (cols is int columns && rows is int rowCount)
                {
                    _viewModel.Resize(columns, rowCount);
                }
                return true;
            }
            case "terminal-focus-change":
            {
                var isFocused = payload.TryGetProperty("isFocused", out var focusedElement) &&
                                focusedElement.GetBoolean();
                _viewModel.SetFocused(isFocused);
                return true;
            }
            case "terminal-close":
                await _viewModel.SetOpenAsync(false, workspaceRootPath: null);
                return true;
            case "terminal-restart":
                await _viewModel.RestartAsync();
                return true;
            default:
                return false;
        }
    }

    public Task SetOpenAsync(bool isOpen, string? workspaceRootPath)
        => _viewModel.SetOpenAsync(isOpen, workspaceRootPath);

    public Task UpdateWorkspaceRootAsync(string? workspaceRootPath)
        => _viewModel.UpdateWorkspaceRootAsync(workspaceRootPath);

    public Task<bool> TryWriteEscapeAsync()
        => _viewModel.TryWriteEscapeAsync();

    public void PublishState() => _viewModel.PublishState();

    public void Focus() => _viewModel.RequestFocus();

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _webViewHostChannel.ReadyChanged -= OnReadyChanged;
            _viewModel.StateChanged -= OnStateChanged;
            _viewModel.OutputReceived -= OnOutputReceived;
            _viewModel.FocusRequested -= OnFocusRequested;
            _viewModel.ClearRequested -= OnClearRequested;
        }

        return ValueTask.CompletedTask;
    }

    private void OnReadyChanged(bool ready) => _viewModel.SetDeliveryReady(ready);

    private void OnStateChanged(TerminalSessionState state)
        => PostPush(new
        {
            type = "terminal-state",
            isOpen = state.IsOpen,
            isRunning = state.IsRunning,
            cwd = state.WorkingDirectory
        });

    private void OnOutputReceived(string data)
        => PostPush(new
        {
            type = "terminal-output",
            data
        });

    private void OnFocusRequested()
        => PostPush(new { type = "terminal-focus" });

    private void OnClearRequested()
        => PostPush(new { type = "terminal-clear" });

    private void PostPush(object payload)
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            _webViewHostChannel.PostPush(payload);
        }
    }

    private static (int? Columns, int? Rows) TryReadSize(JsonElement payload)
        => payload.TryGetProperty("cols", out var columnsElement) &&
           payload.TryGetProperty("rows", out var rowsElement)
            ? (columnsElement.GetInt32(), rowsElement.GetInt32())
            : (null, null);
}
