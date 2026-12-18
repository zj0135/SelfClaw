namespace SelfClaw.Application.ImageGeneration;

public sealed record GeneratedImageArtifact(
    string Id,
    Uri ImageUri,
    string? StoredRelativePath,
    Uri? ExternalUri,
    string? RevisedPrompt);
