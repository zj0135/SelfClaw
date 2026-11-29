namespace SelfClaw.AgentContracts.Inputs.Dtos;

public sealed record AgentInputOutcome(string InputId, AgentInputDisposition Disposition,
    AgentInputReason Reason = AgentInputReason.None, Guid? BoundaryId = null, string? Error = null);
