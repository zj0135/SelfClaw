using Microsoft.Extensions.AI;

namespace SelfClaw.AgentContracts.Context.Dtos;

/// <summary>Usage describes the summarization request, including an unsuccessful model response.</summary>
public sealed record AgentCompactionResult(string? Summary, UsageDetails? Usage = null, string? Error = null);
