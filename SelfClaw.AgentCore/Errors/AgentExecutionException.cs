using SelfClaw.AgentContracts.Runtime.Dtos;

namespace SelfClaw.AgentCore.Errors;

internal sealed class AgentExecutionException : Exception
{
    internal AgentExecutionException(AgentStopReason reason, Exception inner)
        : base(inner.Message, inner)
    {
        Reason = reason;
    }

    internal AgentStopReason Reason { get; }
}
