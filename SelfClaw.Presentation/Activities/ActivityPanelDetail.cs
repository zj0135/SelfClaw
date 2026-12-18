using SelfClaw.Presentation.Transcript;

namespace SelfClaw.Presentation.Activities;

public sealed record ActivityPanelDetail(
    Guid TaskId,
    ActivityPanelTask Task,
    string TaskText,
    string ContentVersion,
    string ContentOrigin,
    string HistoryCompleteness,
    int BlockOffset,
    int TotalBlocks,
    int? EarlierOffset,
    int? LaterOffset,
    TranscriptRenderItem? Message,
    TranscriptTurnOutcome? TurnOutcome,
    IReadOnlyList<TranscriptRenderSegment> UnplacedTools);
