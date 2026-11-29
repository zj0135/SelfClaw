namespace SelfClaw.LlmProvider.Vendors.Dtos;

/// <summary>Default protocols per operation; the caller always chooses the model.</summary>
public sealed record LlmVendorDefaults(string? Chat = null, string? Images = null, string? Embeddings = null);
