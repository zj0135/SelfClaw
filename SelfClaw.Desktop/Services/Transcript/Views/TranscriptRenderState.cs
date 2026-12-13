namespace SelfClaw.Desktop.Services.Transcript.Views;

public sealed record TranscriptRenderState(
    IReadOnlyList<TranscriptRenderItem> Items,
    bool AutoScroll,
    IReadOnlyList<TranscriptConversationItem> Conversations,
    string? SelectedConversationId,
    bool IsBusy,
    bool IsContinuation = false,
    string? ActivityText = null,
    string AgentMode = "direct",
    string? SelectedAgentId = null,
    string? SelectedAgentName = null,
    long CapabilityRevision = 0,
    string ToolPermissionMode = "require-approval",
    TranscriptUsageSummary? Usage = null,
    TranscriptTodoPlan? Todo = null);
