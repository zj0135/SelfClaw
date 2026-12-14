using System.Windows.Threading;
using FluentAssertions;
using SelfClaw.Desktop.Services.Threading;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Desktop.Services.Threading;

public sealed class UiThreadingTests
{
    [Fact]
    public Task WpfUiDispatcher_marshals_post_and_invoke_onto_the_ui_thread()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            var uiThreadId = Environment.CurrentManagedThreadId;
            var uiDispatcher = new WpfUiDispatcher(Dispatcher.CurrentDispatcher);

            uiDispatcher.IsShuttingDown.Should().BeFalse();
            uiDispatcher.CheckAccess().Should().BeTrue();
            uiDispatcher.VerifyAccess();

            var posted = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var invokedValue = await Task.Run(async () =>
            {
                uiDispatcher.CheckAccess().Should().BeFalse();
                var verify = () => uiDispatcher.VerifyAccess();
                verify.Should().Throw<InvalidOperationException>();

                uiDispatcher.Post(() => posted.TrySetResult(Environment.CurrentManagedThreadId));
                await uiDispatcher.InvokeAsync(() => uiDispatcher.VerifyAccess());
                return await uiDispatcher.InvokeAsync(() => Environment.CurrentManagedThreadId);
            });

            invokedValue.Should().Be(uiThreadId);
            (await posted.Task.WaitAsync(TimeSpan.FromSeconds(5))).Should().Be(uiThreadId);
        });

    [Fact]
    public Task WpfUiDispatcher_honors_precanceled_token_on_invoke_async()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            var uiDispatcher = new WpfUiDispatcher(Dispatcher.CurrentDispatcher);
            using var cancellation = new CancellationTokenSource();
            await cancellation.CancelAsync();

            var executed = false;
            await FluentActions.Awaiting(() => uiDispatcher.InvokeAsync(() => executed = true, cancellation.Token))
                .Should().ThrowAsync<OperationCanceledException>();
            executed.Should().BeFalse();
        });

    [Fact]
    public Task WpfUiTimerFactory_fires_on_the_ui_thread_and_stops_on_dispose()
        => WpfDispatcherTest.RunAsync(async () =>
        {
            var uiThreadId = Environment.CurrentManagedThreadId;
            var factory = new WpfUiTimerFactory(Dispatcher.CurrentDispatcher);
            using var timer = factory.Create(TimeSpan.FromMilliseconds(15));
            var ticked = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            timer.Tick += (_, _) => ticked.TrySetResult(Environment.CurrentManagedThreadId);

            timer.Interval.Should().Be(TimeSpan.FromMilliseconds(15));
            timer.IsRunning.Should().BeFalse();
            timer.Start();
            timer.IsRunning.Should().BeTrue();

            (await ticked.Task.WaitAsync(TimeSpan.FromSeconds(5))).Should().Be(uiThreadId);

            timer.Dispose();
            timer.IsRunning.Should().BeFalse();
            var restart = () => timer.Start();
            restart.Should().Throw<ObjectDisposedException>();
        });

    [Fact]
    public async Task ImmediateUiDispatcher_executes_synchronously_and_respects_access_and_shutdown_flags()
    {
        var dispatcher = new ImmediateUiDispatcher();
        dispatcher.CheckAccess().Should().BeTrue();
        dispatcher.VerifyAccess();

        var ran = 0;
        dispatcher.Post(() => ran++);
        await dispatcher.InvokeAsync(() => ran++);
        (await dispatcher.InvokeAsync(() => ran + 1)).Should().Be(3);
        ran.Should().Be(2);

        dispatcher.HasAccess = false;
        dispatcher.CheckAccess().Should().BeFalse();
        var verify = () => dispatcher.VerifyAccess();
        verify.Should().Throw<InvalidOperationException>();

        dispatcher.IsShuttingDown = true;
        dispatcher.Post(() => ran = 99);
        ran.Should().Be(2);
        await FluentActions.Awaiting(() => dispatcher.InvokeAsync(() => ran = 100))
            .Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public void ManualUiTimerFactory_tracks_timers_and_fires_only_running_instances()
    {
        var factory = new ManualUiTimerFactory();
        var first = (ManualUiTimer)factory.Create(TimeSpan.FromMilliseconds(50));
        var second = (ManualUiTimer)factory.Create(TimeSpan.FromMilliseconds(100));
        var ticks = 0;
        first.Tick += (_, _) => ticks++;
        second.Tick += (_, _) => ticks += 10;

        factory.Timers.Should().HaveCount(2);
        factory.FireAllRunning().Should().Be(0);
        ticks.Should().Be(0);

        first.Start();
        factory.FireAllRunning().Should().Be(1);
        ticks.Should().Be(1);

        first.Stop();
        second.Start();
        factory.FireAllRunning().Should().Be(1);
        ticks.Should().Be(11);

        second.Dispose();
        second.FireTick().Should().BeFalse();
        var startDisposed = () => second.Start();
        startDisposed.Should().Throw<ObjectDisposedException>();
    }
}
