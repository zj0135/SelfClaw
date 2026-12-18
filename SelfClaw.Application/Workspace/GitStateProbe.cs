using SelfClaw.Core.Models;

namespace SelfClaw.Application.Workspace;

internal sealed record GitStateProbe(
    Task<GitWorkspaceState>? InFlight,
    GitWorkspaceState? State,
    long ProbedAt);
