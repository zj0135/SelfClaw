using SelfClaw.Core.Models;
using SelfClaw.Desktop.Services.ConversationInputs.Views;
using SelfClaw.Desktop.Services.WebView;
using SelfClaw.Presentation.ConversationInputs;

namespace SelfClaw.Desktop.Services.ConversationInputs;

internal static class ConversationQueueStateFormatter
{
    internal const int MaximumSnapshotBytes = 256 * 1024;

    internal static ConversationQueueStateResponse Create(Guid subscriptionId, ConversationInputQueueState state, string? requestId)
    {
        var queueState = CreatePresentationState(state);
        var payload = ToResponse(subscriptionId, queueState, requestId);
        while (WebViewHostChannel.SerializeToUtf8Bytes(payload).Length > MaximumSnapshotBytes)
        {
            if (payload.Items.Count == 0) throw new InvalidOperationException("Queue response metadata exceeds its limit.");
            payload = payload with { Items = payload.Items.Take(payload.Items.Count - 1).ToArray(), Truncated = true };
        }
        return payload;
    }

    internal static ConversationQueueState CreatePresentationState(ConversationInputQueueState state)
    {
        var items = state.Items.Select(item => new ConversationQueueItem(
            item.InputId,
            item.Sequence,
            item.Kind.ToString().ToLowerInvariant(),
            item.Status.ToString().ToLowerInvariant(),
            item.Revision,
            Limit(item.Preview, 200) ?? string.Empty,
            Limit(item.ReasonCode, 128),
            Limit(item.ErrorMessage, 1024),
            item.AttachmentCount)).ToArray();

        return new ConversationQueueState(
            state.ConversationId,
            state.QueueRevision,
            state.Paused,
            Limit(state.PauseReason, 1024),
            state.CanSteer,
            Limit(state.SteerReason, 128),
            state.SteerTargetTurnId,
            items);
    }

    private static ConversationQueueStateResponse ToResponse(Guid subscriptionId, ConversationQueueState state, string? requestId)
        => new("conversation-input/state", subscriptionId, state.ConversationId,
            state.QueueRevision, state.Paused, state.PauseReason, state.CanSteer,
            state.SteerReason, state.SteerTargetTurnId, state.Items, state.Truncated, Limit(requestId, 128));

    private static string? Limit(string? value, int length) => value?.Length > length ? value[..length] : value;
}
