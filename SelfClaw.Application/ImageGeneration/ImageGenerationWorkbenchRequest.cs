using SelfClaw.Core.Models;

namespace SelfClaw.Application.ImageGeneration;

public sealed record ImageGenerationWorkbenchRequest(
    Guid? ModelProfileId,
    string? JobId,
    string? Prompt,
    int? Count = null,
    string? Size = null,
    ImageGenerationQuality? Quality = null,
    ImageGenerationStyle? Style = null,
    ImageGenerationBackground? Background = null,
    ImageGenerationOutputFormat? OutputFormat = null,
    int? OutputCompression = null,
    ImageGenerationModeration? Moderation = null);
