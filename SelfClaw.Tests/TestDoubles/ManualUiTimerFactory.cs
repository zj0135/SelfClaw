using SelfClaw.Core.Interfaces;

namespace SelfClaw.Tests.TestDoubles;

internal sealed class ManualUiTimerFactory : IUiTimerFactory
{
    private readonly List<ManualUiTimer> _timers = [];

    public IReadOnlyList<ManualUiTimer> Timers => _timers;

    public IUiTimer Create(TimeSpan interval)
    {
        var timer = new ManualUiTimer(interval);
        _timers.Add(timer);
        return timer;
    }

    public int FireAllRunning()
    {
        var fired = 0;
        foreach (var timer in _timers.ToArray())
        {
            if (timer.FireTick())
            {
                fired++;
            }
        }

        return fired;
    }
}
