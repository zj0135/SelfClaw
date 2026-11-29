using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Tools.Dtos;

namespace SelfClaw.AgentCore.Tools.Implementations;

/// <summary>Creates functions without serializing away the optional agent result/control contract.</summary>
public static class AgentToolFactory
{
    public static AgentTool Create(
        Delegate method,
        string? name = null,
        string? description = null,
        bool requiresApproval = false,
        AgentToolControl control = AgentToolControl.Continue)
    {
        ArgumentNullException.ThrowIfNull(method);
        var function = AIFunctionFactory.Create(method, new AIFunctionFactoryOptions
        {
            Name = name,
            Description = description,
            MarshalResult = (value, _, _) => ValueTask.FromResult(value),
            ConfigureParameterBinding = parameter => parameter.ParameterType == typeof(AgentToolInvocationContext)
                ? new() { ExcludeFromSchema = true, BindParameter = (_, arguments) => GetInvocation(arguments) }
                : default
        });
        return new AgentTool(function, requiresApproval, control);
    }

    private static AgentToolInvocationContext GetInvocation(AIFunctionArguments arguments)
    {
        if (arguments.Context?.TryGetValue(nameof(AgentToolInvocationContext), out var value) == true
            && value is AgentToolInvocationContext invocation)
            return invocation;
        throw new InvalidOperationException("The tool requires a kernel-supplied AgentToolInvocationContext.");
    }
}
