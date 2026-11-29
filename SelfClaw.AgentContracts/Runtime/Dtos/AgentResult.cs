using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Inputs.Dtos;

namespace SelfClaw.AgentContracts.Runtime.Dtos;

public sealed record AgentResult(
    AgentRunStatus Status,
    AgentStopReason Reason,
    AgentState State,
    int ModelRequests,
    int ToolCalls,
    UsageDetails? Usage = null,
    string? Error = null,
    int CompactionAttempts = 0,
    UsageDetails? CompactionUsage = null,
    IReadOnlyList<AgentInputOutcome>? Inputs = null);
