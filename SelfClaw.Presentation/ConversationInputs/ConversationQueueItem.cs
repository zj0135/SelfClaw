namespace SelfClaw.Presentation.ConversationInputs;

public sealed record ConversationQueueItem(
    Guid InputId,
    long Sequence,
    string Kind,
    string Status,
    int Revision,
    string Preview,
    string? ReasonCode,
    string? ErrorMessage,
    int AttachmentCount);
