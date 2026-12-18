namespace SelfClaw.Application.Attachments;

public sealed record QueuedAttachmentReference(
    Guid AttachmentId,
    string FileName,
    string MediaType,
    long ByteLength);
