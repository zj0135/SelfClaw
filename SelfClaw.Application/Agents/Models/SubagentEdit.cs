namespace SelfClaw.Application.Agents.Models;

public sealed record SubagentEdit(string Id, string Name, string Description, Guid? ModelProfileId,
    string ToolPolicy, int MaxRunSeconds, string Instructions);
