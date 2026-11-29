using Microsoft.Extensions.AI;

namespace SelfClaw.AgentContracts.Tools.Dtos;

public sealed record AgentTool(
    AIFunction Function,
    bool RequiresApproval = false,
    AgentToolControl Control = AgentToolControl.Continue);
