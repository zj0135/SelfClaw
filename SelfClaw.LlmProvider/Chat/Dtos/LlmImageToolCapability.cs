namespace SelfClaw.LlmProvider.Chat.Dtos;

public sealed record LlmImageToolCapability(LlmImageToolDelivery Delivery, string? UnavailableReason = null);
