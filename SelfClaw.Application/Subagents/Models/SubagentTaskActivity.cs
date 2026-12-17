using SelfClaw.Core.Models;

namespace SelfClaw.Application.Subagents.Models;

public sealed record SubagentTaskActivity(
    SubagentActivityTask Task,
    string Phase,
    int PendingApprovalCount,
    string? RecordingError);
