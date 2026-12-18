using SelfClaw.Core.Models;
using SelfClaw.Desktop.Services.ConversationInputs.Views;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Presentation.ConversationInputs;

namespace SelfClaw.Desktop.Services.ConversationInputs;

internal static class ConversationQueueStateFormatter
{
    internal const int MaximumSnapshotBytes = 256 * 1024;

    internal static ConversationQueueStateResponse Create(Guid subscriptionId, ConversationInputQueueState state, string? requestId)
        => Create(subscriptionId, ConversationQueueViewModel.ProjectState(state), requestId);

    internal static ConversationQueueStateResponse Create(Guid subscriptionId, ConversationQueueState queueState, string? requestId)
    {
        var payload = ToResponse(subscriptionId, queueState, requestId);
        while (WebViewHostChannel.SerializeToUtf8Bytes(payload).Length > MaximumSnapshotBytes)
        {
            if (payload.Items.Count == 0)
            {
                throw new InvalidOperationException("Queue response metadata exceeds its limit.");
            }

            payload = payload with { Items = payload.Items.Take(payload.Items.Count - 1).ToArray(), Truncated = true };
        }

        return payload;
    }

    private static ConversationQueueStateResponse ToResponse(Guid subscriptionId, ConversationQueueState state, string? requestId)
        => new("conversation-input/state", subscriptionId, state.ConversationId,
            state.QueueRevision, state.Paused, state.PauseReason, state.CanSteer,
            state.SteerReason, state.SteerTargetTurnId, state.Items, state.Truncated, Limit(requestId, 128));

    private static string? Limit(string? value, int length) => value?.Length > length ? value[..length] : value;
}
