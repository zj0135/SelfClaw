using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;

namespace SelfClaw.Infrastructure.Processes;

internal sealed class NullShellExecutableLocator : IShellExecutableLocator
{
    public static NullShellExecutableLocator Instance { get; } = new();

    public string? TryFindExecutable(WorkspaceShellKind kind) => null;
}
