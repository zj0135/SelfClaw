using System.Security.Cryptography;
using System.Text.Json;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Runtime;

namespace SelfClaw.Application.ConversationInputs;

internal static class ConversationInputSnapshots
{
    internal static ConversationInputExecutionSnapshot Capture(IAgentRuntimeDefinitionSource agents, string agentId,
        Guid modelId, Guid? rootId, string? rootPath, ToolPermissionMode permission)
    {
        var definition = ReadAgent(agents, agentId)
            ?? throw new InvalidOperationException(ConversationInputReason.AgentMissing);
        return new(agentId, agents.Revision, AgentExecutionMode.Direct, modelId, rootId, rootPath,
            permission, definition, Hash(definition));
    }

    internal static AgentRuntimeDefinition? ReadAgent(IAgentRuntimeDefinitionSource agents, string agentId)
        => agents.GetRuntimeDefinition(agentId);

    internal static string Hash(AgentRuntimeDefinition definition)
        => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(definition)));
}
