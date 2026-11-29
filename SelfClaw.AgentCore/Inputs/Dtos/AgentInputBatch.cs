using SelfClaw.AgentContracts.Inputs.Dtos;

namespace SelfClaw.AgentCore.Inputs.Dtos;

internal sealed record AgentInputBatch(Guid BoundaryId, IReadOnlyList<AgentSteerInput> Inputs);
