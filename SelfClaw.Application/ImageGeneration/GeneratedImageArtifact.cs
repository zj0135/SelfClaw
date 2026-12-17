namespace SelfClaw.Application.ImageGeneration;

public sealed record GeneratedImageArtifact(
    string Id,
    string? StoredRelativePath,
    Uri? ExternalUri,
    string? RevisedPrompt);
