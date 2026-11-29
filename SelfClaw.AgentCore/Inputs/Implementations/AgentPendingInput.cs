using SelfClaw.AgentContracts.Inputs.Dtos;

namespace SelfClaw.AgentCore.Inputs.Implementations;

internal sealed class AgentPendingInput
{
    internal AgentPendingInput(AgentSteerInput input, string fingerprint)
    {
        Input = input;
        Fingerprint = fingerprint;
    }

    internal AgentSteerInput Input { get; }
    internal string Fingerprint { get; }
    internal TaskCompletionSource<AgentInputOutcome> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}
