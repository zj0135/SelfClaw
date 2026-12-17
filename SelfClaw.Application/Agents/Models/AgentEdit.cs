using SelfClaw.Core.Runtime;

namespace SelfClaw.Application.Agents.Models;

public sealed record AgentEdit(string Id, string Name, string Description, AgentExecutionMode Mode, string Instructions);
