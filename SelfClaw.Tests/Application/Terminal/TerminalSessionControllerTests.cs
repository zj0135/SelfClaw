using FluentAssertions;
using SelfClaw.Application.Terminal;
using SelfClaw.Core.Interfaces;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Application.Terminal;

public sealed class TerminalSessionControllerTests
{
    [Fact]
    public async Task Controller_operates_without_webview_and_emits_state_output_focus_clear_and_exit_events()
    {
        var factory = new FakeTerminalSessionFactory();
        var timerFactory = new ManualUiTimerFactory();
        await using var controller = new TerminalSessionController(factory, new ImmediateUiDispatcher(), timerFactory);

        var states = new List<TerminalSessionState>();
        var outputs = new List<string>();
        var focusCount = 0;
        var clearCount = 0;
        controller.StateChanged += states.Add;
        controller.OutputAvailable += outputs.Add;
        controller.FocusRequested += () => focusCount++;
        controller.ClearRequested += () => clearCount++;

        await controller.MarkViewReadyAsync(90, 32);
        await controller.SetOpenAsync(true, Path.GetTempPath());

        controller.IsOpen.Should().BeTrue();
        controller.IsRunning.Should().BeTrue();
        focusCount.Should().Be(1);
        var session = factory.Sessions.Should().ContainSingle().Subject;
        factory.Columns.Should().Be(90);
        factory.Rows.Should().Be(32);

        controller.SetFocused(true);
        (await controller.TryWriteEscapeAsync()).Should().BeTrue();
        session.Inputs.Should().ContainSingle().Which.Should().Be("\x1b");

        var oversizeAction = () => controller.WriteInputAsync(new string('a', 65537));
        await oversizeAction.Should().ThrowAsync<ArgumentException>();

        session.PublishOutput("hello-app");
        timerFactory.Timers.Single().FireTick().Should().BeTrue();
        outputs.Should().Contain("hello-app");

        await controller.RestartSessionAsync();
        clearCount.Should().Be(1);
        factory.Sessions.Should().HaveCount(2);

        factory.Sessions[1].PublishExit(0);
        outputs.Should().Contain(chunk => chunk.Contains("[terminal exited with code 0]", StringComparison.Ordinal));
        controller.IsRunning.Should().BeFalse();
        states.Should().NotBeEmpty();
    }

    private sealed class FakeTerminalSessionFactory : ITerminalSessionFactory
    {
        public List<FakeTerminalSession> Sessions { get; } = [];
        public int Columns { get; private set; }
        public int Rows { get; private set; }

        public ITerminalSession Create(string workingDirectory, int columns, int rows)
        {
            Columns = columns;
            Rows = rows;
            var session = new FakeTerminalSession();
            Sessions.Add(session);
            return session;
        }
    }

    private sealed class FakeTerminalSession : ITerminalSession
    {
        public event EventHandler<string>? OutputReceived;
        public event EventHandler<int?>? Exited;
        public List<string> Inputs { get; } = [];

        public void Start() { }
        public Task WriteInputAsync(string input, CancellationToken cancellationToken = default) { Inputs.Add(input); return Task.CompletedTask; }
        public void Resize(int columns, int rows) { }
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public void PublishOutput(string text) => OutputReceived?.Invoke(this, text);
        public void PublishExit(int? exitCode) => Exited?.Invoke(this, exitCode);
    }
}
