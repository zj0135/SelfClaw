using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SelfClaw.Core.Interfaces;
using TickerQ.DependencyInjection;
using TickerQ.Utilities.Enums;

namespace SelfClaw.Infrastructure.Automation;

public static class AutomationTickerSchedulingExtensions
{
    public static IServiceCollection AddSelfClawAutomationTickerScheduling(
        this IServiceCollection services,
        Func<IServiceProvider, Guid, DateTimeOffset, CancellationToken, Task> onTickerTriggered)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(onTickerTriggered);

        services.AddSingleton<IAutomationScheduleRegistrar, TickerQAutomationScheduleRegistrar>();
        services.AddTickerQ(options =>
        {
            options.ConfigureScheduler(scheduler =>
            {
                scheduler.SchedulerTimeZone = TimeZoneInfo.Local;
                scheduler.MaxConcurrency = 1;
                scheduler.MinPollingInterval = TimeSpan.FromSeconds(1);
            });
        });
        services.MapTicker<AutomationTickerPayload>(
            TickerQAutomationScheduleRegistrar.FunctionName,
            (context, provider, cancellationToken) =>
            {
                var payload = context.Request;
                var scheduledFor = payload.ScheduledForUtc ?? new DateTimeOffset(
                    context.ScheduledFor.Kind == DateTimeKind.Utc
                        ? context.ScheduledFor
                        : TimeZoneInfo.ConvertTimeToUtc(
                            DateTime.SpecifyKind(context.ScheduledFor, DateTimeKind.Unspecified),
                            TimeZoneInfo.Local));
                return onTickerTriggered(provider, payload.TaskId, scheduledFor, cancellationToken);
            });
        return services;
    }

    public static IHost UseSelfClawAutomationScheduling(this IHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.UseTickerQ(TickerQStartMode.Immediate);
        return host;
    }
}
