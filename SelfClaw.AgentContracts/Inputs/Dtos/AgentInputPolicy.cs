namespace SelfClaw.AgentContracts.Inputs.Dtos;

public sealed record AgentInputPolicy(int MaxPendingInputs = 32, int MaxAcceptedInputs = 128, int MaxInputBytes = 262144);
