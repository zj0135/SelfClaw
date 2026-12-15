using SelfClaw.Core.Interfaces;

namespace SelfClaw.Tests.TestDoubles;

internal sealed class NoOpShellActivationTarget : IShellActivationTarget
{
    public int RestoreCalls { get; private set; }

    public void RestoreMainWindow() => RestoreCalls++;
}
