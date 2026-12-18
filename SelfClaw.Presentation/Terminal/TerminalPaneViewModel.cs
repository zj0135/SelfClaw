using CommunityToolkit.Mvvm.ComponentModel;
using SelfClaw.Application.Terminal;
using SelfClaw.Core.Interfaces;

namespace SelfClaw.Presentation.Terminal;

public sealed partial class TerminalPaneViewModel : ObservableObject, IDisposable, IAsyncDisposable
{
    private readonly TerminalSessionController _controller;
    private readonly IUiDispatcher _dispatcher;
    private TerminalSessionState _currentState;
    private int _disposed;

    public TerminalPaneViewModel(
        TerminalSessionController controller,
        IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(dispatcher);

        _controller = controller;
        _dispatcher = dispatcher;
        _currentState = controller.GetState();

        _controller.StateChanged += OnStateChanged;
        _controller.OutputAvailable += OnOutputAvailable;
        _controller.FocusRequested += OnFocusRequested;
        _controller.ClearRequested += OnClearRequested;
    }

    public event Action<TerminalSessionState>? StateChanged;

    public event Action<string>? OutputReceived;

    public event Action? FocusRequested;

    public event Action? ClearRequested;

    public bool IsOpen => _controller.IsOpen;

    public bool IsRunning => _controller.IsRunning;

    public string WorkingDirectory => _controller.WorkingDirectory;

    public TerminalSessionState CurrentState => _currentState;

    public Task MarkViewReadyAsync(int? columns = null, int? rows = null)
        => _controller.MarkViewReadyAsync(columns, rows);

    public void SetDeliveryReady(bool isReady)
        => _controller.SetDeliveryReady(isReady);

    public Task WriteInputAsync(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return _controller.WriteInputAsync(input);
    }

    public void Resize(int columns, int rows)
        => _controller.Resize(columns, rows);

    public void SetFocused(bool isFocused)
        => _controller.SetFocused(isFocused);

    public Task SetOpenAsync(bool isOpen, string? workspaceRootPath)
        => _controller.SetOpenAsync(isOpen, workspaceRootPath);

    public Task ToggleOpenAsync(string? workspaceRootPath)
        => _controller.SetOpenAsync(!_controller.IsOpen, workspaceRootPath);

    public Task UpdateWorkspaceRootAsync(string? workspaceRootPath)
        => _controller.UpdateWorkspaceRootAsync(workspaceRootPath);

    public Task<bool> TryWriteEscapeAsync()
        => _controller.TryWriteEscapeAsync();

    public Task RestartAsync()
        => _controller.RestartSessionAsync();

    public void PublishState()
        => _controller.PublishState();

    public void RequestFocus()
        => _controller.RequestFocus();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _controller.StateChanged -= OnStateChanged;
            _controller.OutputAvailable -= OnOutputAvailable;
            _controller.FocusRequested -= OnFocusRequested;
            _controller.ClearRequested -= OnClearRequested;
        }
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    private void OnStateChanged(TerminalSessionState state)
        => RunOnUi(() =>
        {
            _currentState = state;
            OnPropertyChanged(nameof(CurrentState));
            OnPropertyChanged(nameof(IsOpen));
            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(WorkingDirectory));
            StateChanged?.Invoke(state);
        });

    private void OnOutputAvailable(string data)
        => RunOnUi(() => OutputReceived?.Invoke(data));

    private void OnFocusRequested()
        => RunOnUi(() => FocusRequested?.Invoke());

    private void OnClearRequested()
        => RunOnUi(() => ClearRequested?.Invoke());

    private void RunOnUi(Action action)
    {
        if (Volatile.Read(ref _disposed) != 0 || _dispatcher.IsShuttingDown)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        _dispatcher.Post(() =>
        {
            if (Volatile.Read(ref _disposed) == 0 && !_dispatcher.IsShuttingDown)
            {
                action();
            }
        });
    }
}
