using SelfClaw.Core.Models;

namespace SelfClaw.Application.Automation;

public sealed record AutomationTaskUpsertCommand(
    Guid? Id,
    string? Title,
    string? Notes,
    AutomationTaskKind Kind,
    AutomationScheduleSpec? Schedule,
    string? Prompt,
    string? Instructions,
    string? ToolPolicy,
    IReadOnlyList<string>? PluginIds,
    IReadOnlyList<string>? SkillIds,
    IReadOnlyList<string>? McpServerIds,
    bool HasModelProfileId,
    Guid? ModelProfileId,
    bool HasWorkspaceRootId,
    Guid? WorkspaceRootId,
    AutomationTaskStatus? Status,
    DateTimeOffset? CompletedAtUtc,
    DateTimeOffset? DueAtUtc,
    bool? IsEnabled);
