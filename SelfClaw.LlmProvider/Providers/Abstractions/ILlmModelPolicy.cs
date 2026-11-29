using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Profiles.Dtos;

namespace SelfClaw.LlmProvider.Providers.Abstractions;

/// <summary>Validates and normalizes provider options without mutating the caller's model or changing its protocol.</summary>
public interface ILlmModelPolicy
{
    LlmModel Apply(LlmConnection connection, LlmModel model);
}
