using SelfClaw.Core.Models;

namespace SelfClaw.Presentation.Transcript;

public sealed record TranscriptTurnOutcome(
    string TurnId,
    string Status,
    string? ErrorMessage,
    long? DurationMs,
    TurnUsage? Usage);
