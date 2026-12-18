using FluentAssertions;
using SelfClaw.Platform.Windows.SingleInstance;

namespace SelfClaw.Tests.Platform.Windows.SingleInstance;

public sealed class DesktopSingleInstanceGuardTests
{
    [Fact]
    public void Second_guard_cannot_acquire_while_the_first_holds_the_lock()
    {
        var instanceName = CreateInstanceName();
        using var primary = new WindowsSingleInstanceGuard(instanceName);
        primary.TryAcquire(TimeSpan.Zero).Should().BeTrue();

        // 命名 mutex 是按线程递归的：必须换一个独立 OS 线程去试，才能代表真正的第二个进程
        // （Task.Run 在线程池空闲时可能复用当前测试线程）。
        var acquired = RunOnDedicatedThread(() =>
        {
            using var second = new WindowsSingleInstanceGuard(instanceName);
            return second.TryAcquire(TimeSpan.Zero);
        });

        acquired.Should().BeFalse();
    }

    [Fact]
    public async Task Signal_reaches_the_running_instance_through_its_callback()
    {
        var instanceName = CreateInstanceName();
        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var primary = new WindowsSingleInstanceGuard(instanceName);
        primary.TryAcquire(TimeSpan.Zero).Should().BeTrue();
        primary.StartListening();
        primary.SetActivationHandler(() => activated.TrySetResult());

        var signaled = RunOnDedicatedThread(() =>
        {
            using var second = new WindowsSingleInstanceGuard(instanceName);
            return second.SignalPrimaryInstance();
        });
        signaled.Should().BeTrue();

        await activated.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Signal_arriving_before_the_window_exists_is_replayed_once_it_does()
    {
        var instanceName = CreateInstanceName();
        using var primary = new WindowsSingleInstanceGuard(instanceName);
        primary.TryAcquire(TimeSpan.Zero).Should().BeTrue();
        primary.StartListening();

        var signaled = RunOnDedicatedThread(() =>
        {
            using var second = new WindowsSingleInstanceGuard(instanceName);
            return second.SignalPrimaryInstance();
        });
        signaled.Should().BeTrue();

        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        primary.SetActivationHandler(() => activated.TrySetResult());

        await activated.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Signal_without_a_listening_instance_reports_failure()
    {
        var signaled = RunOnDedicatedThread(() =>
        {
            using var guard = new WindowsSingleInstanceGuard(CreateInstanceName());
            return guard.SignalPrimaryInstance();
        });

        signaled.Should().BeFalse();
    }

    [Fact]
    public void Dispose_releases_the_lock_for_the_next_process()
    {
        var instanceName = CreateInstanceName();
        var first = new WindowsSingleInstanceGuard(instanceName);
        first.TryAcquire(TimeSpan.Zero).Should().BeTrue();
        first.Dispose();

        var acquired = RunOnDedicatedThread(() =>
        {
            using var next = new WindowsSingleInstanceGuard(instanceName);
            return next.TryAcquire(TimeSpan.FromSeconds(2));
        });

        acquired.Should().BeTrue();
    }

    private static T RunOnDedicatedThread<T>(Func<T> action)
    {
        T result = default!;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        })
        {
            IsBackground = true
        };
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        return result;
    }

    private static string CreateInstanceName() => $"SelfClaw.Tests.SingleInstance.{Guid.NewGuid():N}";
}
