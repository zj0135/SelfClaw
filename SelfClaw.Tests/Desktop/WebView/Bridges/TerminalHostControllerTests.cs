using System.Text.Json;
using FluentAssertions;
using SelfClaw.Application.Terminal;
using SelfClaw.Core.Interfaces;
using SelfClaw.Desktop.WebView.Bridges;
using SelfClaw.Desktop.WebView;
using SelfClaw.Presentation.Terminal;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Desktop.WebView.Bridges;

public sealed class TerminalHostControllerTests
{
    [Fact]
    public async Task Ready_open_input_resize_focus_and_dispose_share_one_lifecycle()
    {
        var messages = new List<string>();
        var channel = new WebViewHostChannel();
        channel.Attach(messages.Add);
        channel.MarkReady();
        var factory = new FakeTerminalSessionFactory();
        var timerFactory = new ManualUiTimerFactory();
        var uiDispatcher = new ImmediateUiDispatcher();
        var sessionController = new TerminalSessionController(factory, uiDispatcher, timerFactory);
        await using var paneViewModel = new TerminalPaneViewModel(sessionController, uiDispatcher);
        var controller = new TerminalHostController(paneViewModel, channel);
        using var ready = JsonDocument.Parse("""
            { "cols": 80, "rows": 30 }
            """);

        (await controller.TryHandleMessageAsync("terminal-ready", ready.RootElement)).Should().BeTrue();
        await controller.SetOpenAsync(true, Path.GetTempPath());

        var session = factory.Sessions.Should().ContainSingle().Subject;
        session.Started.Should().BeTrue();
        factory.Columns.Should().Be(80);
        factory.Rows.Should().Be(30);

        using var input = JsonDocument.Parse("""
            { "data": "dir\r" }
            """);
        (await controller.TryHandleMessageAsync("terminal-input", input.RootElement)).Should().BeTrue();
        session.Inputs.Should().ContainSingle().Which.Should().Be("dir\r");

        using var resize = JsonDocument.Parse("""
            { "cols": 100, "rows": 40 }
            """);
        (await controller.TryHandleMessageAsync("terminal-resize", resize.RootElement)).Should().BeTrue();
        session.LastSize.Should().Be((100, 40));

        using var focus = JsonDocument.Parse("""
            { "isFocused": true }
            """);
        (await controller.TryHandleMessageAsync("terminal-focus-change", focus.RootElement)).Should().BeTrue();
        (await controller.TryWriteEscapeAsync()).Should().BeTrue();
        session.Inputs.Should().EndWith("\x1b");

        session.PublishOutput("hello-pty");
        timerFactory.Timers.Single().FireTick().Should().BeTrue();
        messages.Should().Contain(message => message.Contains("hello-pty", StringComparison.Ordinal));

        await controller.SetOpenAsync(false, workspaceRootPath: null);
        session.Disposed.Should().BeFalse("closing the drawer keeps the shell session alive");

        controller.Dispose();
        await paneViewModel.DisposeAsync();
        await sessionController.DisposeAsync();
        timerFactory.Timers.Single().IsDisposed.Should().BeTrue();
        session.Disposed.Should().BeTrue();
        messages.Should().Contain(message => message.Contains("terminal-state", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Start_failure_disposes_the_failed_session_and_restart_can_create_another()
    {
        var messages = new List<string>();
        var channel = new WebViewHostChannel();
        channel.Attach(messages.Add);
        channel.MarkReady();
        var factory = new FakeTerminalSessionFactory
        {
            NextStartException = new InvalidOperationException("start failed")
        };
        var uiDispatcher = new ImmediateUiDispatcher();
        var sessionController = new TerminalSessionController(factory, uiDispatcher, new ManualUiTimerFactory());
        await using var paneViewModel = new TerminalPaneViewModel(sessionController, uiDispatcher);
        var controller = new TerminalHostController(paneViewModel, channel);
        using var payload = JsonDocument.Parse("{}");

        (await controller.TryHandleMessageAsync("terminal-ready", payload.RootElement)).Should().BeTrue();
        await controller.SetOpenAsync(true, Path.GetTempPath());

        factory.Sessions.Should().ContainSingle()
            .Which.Disposed.Should().BeTrue();
        messages.Should().Contain(message => message.Contains("Failed to start terminal: start failed", StringComparison.Ordinal));

        (await controller.TryHandleMessageAsync("terminal-restart", payload.RootElement)).Should().BeTrue();

        factory.Sessions.Should().HaveCount(2);
        factory.Sessions[1].Started.Should().BeTrue();
        factory.Sessions[1].Disposed.Should().BeFalse();
        controller.Dispose();
        await sessionController.DisposeAsync();
    }

    private sealed class FakeTerminalSessionFactory : ITerminalSessionFactory
    {
        public List<FakeTerminalSession> Sessions { get; } = [];

        public int Columns { get; private set; }

        public int Rows { get; private set; }

        public Exception? NextStartException { get; set; }

        public ITerminalSession Create(string workingDirectory, int columns, int rows)
        {
            Columns = columns;
            Rows = rows;
            var session = new FakeTerminalSession(NextStartException);
            NextStartException = null;
            Sessions.Add(session);
            return session;
        }
    }

    private sealed class FakeTerminalSession : ITerminalSession
    {
        private readonly Exception? _startException;

        public FakeTerminalSession(Exception? startException = null)
        {
            _startException = startException;
        }

        public event EventHandler<string>? OutputReceived;

        public event EventHandler<int?>? Exited;

        public bool Started { get; private set; }

        public bool Disposed { get; private set; }

        public List<string> Inputs { get; } = [];

        public (int Columns, int Rows) LastSize { get; private set; }

        public void Start()
        {
            if (_startException is not null)
            {
                throw _startException;
            }

            Started = true;
        }

        public Task WriteInputAsync(string input, CancellationToken cancellationToken = default) { Inputs.Add(input); return Task.CompletedTask; }

        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }

        public void Resize(int columns, int rows) => LastSize = (columns, rows);

        public void Dispose() => Disposed = true;

        public void PublishOutput(string output) => OutputReceived?.Invoke(this, output);

        public void PublishExit(int? exitCode) => Exited?.Invoke(this, exitCode);
    }
}
