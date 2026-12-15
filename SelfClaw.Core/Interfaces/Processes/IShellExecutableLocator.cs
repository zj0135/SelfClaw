using SelfClaw.Core.Models;

namespace SelfClaw.Core.Interfaces;

public interface IShellExecutableLocator
{
    string? TryFindExecutable(WorkspaceShellKind kind);
}
