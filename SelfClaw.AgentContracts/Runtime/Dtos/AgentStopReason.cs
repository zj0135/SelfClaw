namespace SelfClaw.AgentContracts.Runtime.Dtos;

public enum AgentStopReason
{
    Completed,
    Cancelled,
    ModelFailure,
    InvalidResponse,
    ContentFiltered,
    OutputLimit,
    RequestLimit,
    ToolLimit,
    ToolFailures,
    NoProgress,
    ApprovalFailure,
    ExecutionBarrierFailure,
    InternalFailure,
    ContextWindowExceeded,
    ContextCountUnavailable,
    ContextPreparationFailure,
    InputCommitFailure,
    InputCommitUncertain
}
