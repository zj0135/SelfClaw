using SelfClaw.Core.Interfaces;

namespace SelfClaw.Infrastructure.Processes;

internal sealed class NullProcessJobFactory : IProcessJobFactory
{
    public static NullProcessJobFactory Instance { get; } = new();

    public IProcessJob? TryCreate() => null;
}
