using SelfClaw.Core.Models;

namespace SelfClaw.Application.Runtime;

public sealed record ConversationTurnExecutionResult(
    ConversationTurnRecord? Turn,
    bool Persisted,
    string? ErrorMessage = null);
