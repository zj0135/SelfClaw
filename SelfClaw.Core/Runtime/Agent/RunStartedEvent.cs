namespace SelfClaw.Core.Runtime.Agent;

/// <summary>
/// Emitted once when a run begins. Carries the optional session id (for runtimes that support resume)
/// and the resolved model name.
/// </summary>
public sealed record RunStartedEvent(
    string? SessionId,
    string? Model) : AgentStreamEvent;
