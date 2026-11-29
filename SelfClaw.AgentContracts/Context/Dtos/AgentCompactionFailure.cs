namespace SelfClaw.AgentContracts.Context.Dtos;

public enum AgentCompactionFailure
{
    ServiceFailure,
    InvalidSummary,
    CountUnavailable,
    CountFailure,
    CandidateTooLarge,
    NoReduction,
    StaleContext
}
