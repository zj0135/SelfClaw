namespace SelfClaw.AgentContracts.Inputs.Dtos;

public enum AgentInputReason
{
    None, Disabled, NotStarted, Closed, CapacityExceeded, TooLarge, InvalidContent, ConflictingId,
    Cancelled, RunFailed, ContextBudgetExceeded, RequestBudgetExceeded, CommitFailed, CommitUncertain
}
