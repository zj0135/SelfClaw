using SelfClaw.Core.Models;

namespace SelfClaw.Presentation.Activities;

public sealed record ActivityPanelSection(
    SubagentActivityCounts Counts,
    string ListVersion,
    string? Cursor,
    string? NextCursor,
    bool ListReset,
    IReadOnlyList<ActivityPanelTask> Tasks,
    Guid? DetailSelectionId,
    ActivityPanelDetail? Detail,
    string? DetailError = null,
    string Id = "subagents",
    string Kind = "subagents",
    string Title = "子代理",
    ActivityPanelTask? SelectedTask = null);
