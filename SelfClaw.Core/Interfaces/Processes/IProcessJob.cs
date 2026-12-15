using System.Diagnostics;

namespace SelfClaw.Core.Interfaces;

/// <summary>
/// Tracks a launched process and every descendant it spawns (including detached ones) so cancellation
/// or timeout can terminate the entire tree, while normal completion can detach long-lived children.
/// </summary>
public interface IProcessJob : IDisposable
{
    bool TryAssign(Process process);

    void Terminate();

    void Detach();
}
