using SelfClaw.Core.Models;

namespace SelfClaw.Application.ConversationInputs;

/// <summary>
/// The view-model facing input surface. The view model captures selection, prepares the workspace
/// and submits; it never starts a turn or owns queue state.
/// </summary>
public interface IConversationInputCoordinator
{
    Task StopAsync(Guid conversationId);

    Task<ConversationInputSubmitResult> SubmitAsync(ConversationInputSubmission submission, CancellationToken cancellationToken = default);
}
