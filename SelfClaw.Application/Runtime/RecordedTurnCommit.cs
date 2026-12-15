using SelfClaw.Core.Models;

namespace SelfClaw.Application.Runtime;

public sealed record RecordedTurnCommit(
    ConversationTurnCommit Finalization,
    TurnFinalizationKind Kind,
    string? FinalText,
    string? ErrorMessage);
