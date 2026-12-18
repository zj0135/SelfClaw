namespace SelfClaw.Presentation.ImageGeneration;

public sealed record GeneratedImageItem(
    string Id,
    string Url,
    string? RevisedPrompt = null);
