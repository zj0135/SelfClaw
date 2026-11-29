namespace SelfClaw.AgentContracts.Tools.Dtos;

/// <summary>Run-scoped identity supplied by the kernel, separate from model-generated arguments.</summary>
public sealed record AgentToolInvocationContext(Guid RunId, AgentToolCall Call);
