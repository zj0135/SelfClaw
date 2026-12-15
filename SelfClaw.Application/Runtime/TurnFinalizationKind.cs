namespace SelfClaw.Application.Runtime;

public enum TurnFinalizationKind
{
    Succeeded = 0,
    Failed = 1,
    Cancelled = 2,
    Truncated = 3,
    Blocked = 4,
    Interrupted = 5
}
