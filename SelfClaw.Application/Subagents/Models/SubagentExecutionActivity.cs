namespace SelfClaw.Application.Subagents.Models;

public sealed record SubagentExecutionActivity(
    long Revision,
    string Phase,
    string? Model,
    int? InputTokens,
    int? OutputTokens,
    bool TerminalObserved,
    string? RecordingError);
