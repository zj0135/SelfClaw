namespace SelfClaw.Application.ConversationInputs;

/// <summary>A queue operation refused for a known <see cref="SelfClaw.Core.Models.ConversationInputReason"/>.</summary>
public sealed class ConversationInputRejectedException(string reason) : InvalidOperationException(reason)
{
    public string Reason { get; } = reason;
}
