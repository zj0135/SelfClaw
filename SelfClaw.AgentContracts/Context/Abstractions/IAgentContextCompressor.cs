using SelfClaw.AgentContracts.Context.Dtos;

namespace SelfClaw.AgentContracts.Context.Abstractions;

public interface IAgentContextCompressor
{
    ValueTask<AgentCompactionResult> CompressAsync(AgentCompactionRequest request, CancellationToken cancellationToken);
}
