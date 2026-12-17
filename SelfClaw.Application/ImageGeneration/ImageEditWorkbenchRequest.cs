using SelfClaw.Core.Models;

namespace SelfClaw.Application.ImageGeneration;

public sealed record ImageEditWorkbenchRequest(
    Guid? ModelProfileId,
    string? JobId,
    string? ImageBase64,
    string? Prompt,
    int? Count = null,
    string? Size = null,
    ImageGenerationQuality? Quality = null,
    ImageGenerationBackground? Background = null,
    ImageGenerationOutputFormat? OutputFormat = null,
    int? OutputCompression = null);
