namespace SelfClaw.Core.Interfaces;

public interface IUiTimer : IDisposable
{
    TimeSpan Interval { get; set; }

    bool IsRunning { get; }

    event EventHandler? Tick;

    void Start();

    void Stop();
}
