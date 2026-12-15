using SelfClaw.Core.Runtime;

namespace SelfClaw.Core.Interfaces;

/// <summary>
/// Resolves the current runtime definition and revision of a configured agent without coupling
/// application services to desktop settings management.
/// </summary>
public interface IAgentRuntimeDefinitionSource
{
    long Revision { get; }

    AgentRuntimeDefinition? GetRuntimeDefinition(string agentId);
}
