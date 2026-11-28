namespace SelfClaw.Tests.LlmProvider;

internal sealed record CapturedLlmRequest(Uri Uri, IReadOnlyDictionary<string, string> Headers, string? Body);
