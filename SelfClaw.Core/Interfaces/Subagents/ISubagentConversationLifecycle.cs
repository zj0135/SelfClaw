namespace SelfClaw.Core.Interfaces;

public interface ISubagentConversationLifecycle
{
    Task CancelAndWaitAsync(
        Guid parentConversationId,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
