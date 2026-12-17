namespace SelfClaw.Application.ImageGeneration;

public sealed record ImageGenerationWorkbenchResult(
    IReadOnlyList<GeneratedImageArtifact> Images,
    TimeSpan Duration,
    Guid? ModelProfileId,
    bool Cancelled = false);
