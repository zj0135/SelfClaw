namespace SelfClaw.AgentContracts.Tools.Dtos;

public sealed record AgentToolResult(
    object? Value = null,
    AgentToolStatus Status = AgentToolStatus.Succeeded,
    AgentToolControl Control = AgentToolControl.Continue,
    string? Error = null,
    AgentToolResultReason Reason = AgentToolResultReason.None);
