using SelfClaw.Core.Models;

namespace SelfClaw.Application.Subagents.Models;

public sealed record SubagentActivityPageSnapshot(
    SubagentActivityCounts Counts,
    string ListVersion,
    IReadOnlyList<SubagentTaskActivity> Activities,
    string? NextCursor);
