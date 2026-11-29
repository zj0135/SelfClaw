namespace SelfClaw.AgentContracts.Inputs.Dtos;

public sealed record AgentInputReceipt(string InputId, bool Accepted, AgentInputReason Reason = AgentInputReason.None,
    AgentInputOutcome? Outcome = null);
