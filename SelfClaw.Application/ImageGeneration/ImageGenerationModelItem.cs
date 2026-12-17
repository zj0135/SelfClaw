using SelfClaw.Core.Models;

namespace SelfClaw.Application.ImageGeneration;

public sealed record ImageGenerationModelItem(
    Guid ProfileId,
    string ProviderName,
    string Name,
    string Model,
    string Description,
    ImageGenerationModelCapabilities Capabilities);
