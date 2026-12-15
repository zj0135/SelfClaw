using SelfClaw.Core.Interfaces;

namespace SelfClaw.Platform.Windows.Processes;

public sealed class WindowsProcessJobFactory : IProcessJobFactory
{
    public IProcessJob? TryCreate() => WindowsProcessJob.TryCreate();
}
