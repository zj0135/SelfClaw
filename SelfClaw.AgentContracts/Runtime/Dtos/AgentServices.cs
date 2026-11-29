using SelfClaw.AgentContracts.Context.Abstractions;
using SelfClaw.AgentContracts.Inputs.Abstractions;
using SelfClaw.AgentContracts.Tools.Abstractions;

namespace SelfClaw.AgentContracts.Runtime.Dtos;

public sealed record AgentServices(
    IAgentToolApproval? Approval = null,
    IAgentExecutionBarrier? ExecutionBarrier = null,
    IAgentTokenCounter? TokenCounter = null,
    IAgentContextCompressor? ContextCompressor = null,
    IAgentCompactionPlanner? CompactionPlanner = null,
    IAgentContextProjector? ContextProjector = null,
    IAgentInputCommitter? InputCommitter = null);
