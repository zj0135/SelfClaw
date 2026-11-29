namespace SelfClaw.AgentContracts.Tools.Dtos;

public sealed record AgentToolCall(
    string CallId,
    string Name,
    IReadOnlyDictionary<string, object?> Arguments);
