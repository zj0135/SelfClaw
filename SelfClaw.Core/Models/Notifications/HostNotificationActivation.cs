namespace SelfClaw.Core.Models;

public sealed record HostNotificationActivation(
    HostNotificationActionKind Action,
    Guid? ConversationId = null,
    Guid? ToolExecutionId = null,
    Guid? TaskId = null,
    Guid? RunId = null,
    string? RawAction = null);
