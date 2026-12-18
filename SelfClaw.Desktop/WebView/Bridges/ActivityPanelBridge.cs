using System.Text.Json;
using SelfClaw.Core.Interfaces;
using SelfClaw.Desktop.WebView.Delivery;

namespace SelfClaw.Desktop.WebView.Bridges;

internal sealed class ActivityPanelBridge
{
    private readonly ActivityPanelPublisher _publisher;
    private readonly WebViewHostChannel _channel;
    private readonly IUiDispatcher _dispatcher;

    public ActivityPanelBridge(
        ActivityPanelPublisher publisher,
        WebViewHostChannel channel,
        IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(dispatcher);

        _publisher = publisher;
        _channel = channel;
        _dispatcher = dispatcher;
    }

    internal async Task HandleAsync(string type, JsonElement payload, CancellationToken cancellationToken)
    {
        string? requestId = null;
        try
        {
            requestId = ReadString(payload, "requestId", 128);
            var subscription = ReadGuid(payload, "subscriptionId");
            switch (type)
            {
                case "activity-panel/subscribe":
                    await _publisher.SubscribeAsync(subscription, ReadOptionalGuid(payload, "parentConversationId"), requestId, cancellationToken);
                    break;
                case "activity-panel/get-state":
                    await _publisher.GetStateAsync(subscription, ReadString(payload, "cursor", 2048), requestId, cancellationToken);
                    break;
                case "activity-panel/select-detail":
                    await _publisher.SelectDetailAsync(subscription, ReadGuid(payload, "detailSelectionId"),
                        ReadOptionalGuid(payload, "taskId"), ReadInteger(payload, "blockOffset"),
                        ReadString(payload, "contentVersion", 128), requestId, cancellationToken);
                    break;
                case "activity-panel/cancel-task":
                    await CancelTaskAsync(subscription, payload, requestId, cancellationToken);
                    break;
                case "activity-panel/unsubscribe":
                    _publisher.Unsubscribe(subscription);
                    Reply(new { type, requestId, subscriptionId = subscription, ok = true });
                    break;
                case "activity-panel/rendered":
                    if (payload.TryGetProperty("revision", out var revision) && revision.ValueKind == JsonValueKind.Number && revision.TryGetInt64(out var value))
                        _publisher.Acknowledge(subscription, value);
                    break;
                default:
                    throw new ArgumentException("unsupported-activity-operation");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            await _dispatcher.InvokeAsync(() => Reply(new { type = "activity-panel/error", requestId, error = exception.Message }));
        }
    }

    private async Task CancelTaskAsync(Guid subscription, JsonElement payload, string? requestId, CancellationToken cancellationToken)
    {
        var taskId = ReadGuid(payload, "taskId");
        var result = await _publisher.CancelTaskAsync(subscription, taskId, cancellationToken);
        await _dispatcher.InvokeAsync(() => Reply(new
        {
            type = "activity-panel/cancelled",
            requestId,
            subscriptionId = subscription,
            taskId,
            accepted = true,
            status = result.Status.ToString().ToLowerInvariant()
        }));
    }

    private void Reply(object response)
    {
        _dispatcher.VerifyAccess();
        _channel.PostResponse(response);
    }

    private static string? ReadString(JsonElement payload, string name, int maximum)
    {
        if (!payload.TryGetProperty(name, out var element) || element.ValueKind == JsonValueKind.Null) return null;
        if (element.ValueKind != JsonValueKind.String) throw new ArgumentException($"invalid-{name}");
        var value = element.GetString();
        if (value is null || value.Length == 0 || value.Length > maximum) throw new ArgumentException($"invalid-{name}");
        return value;
    }

    private static Guid ReadGuid(JsonElement payload, string name)
        => ReadOptionalGuid(payload, name) ?? throw new ArgumentException($"missing-{name}");

    private static Guid? ReadOptionalGuid(JsonElement payload, string name)
    {
        var value = ReadString(payload, name, 36);
        if (value is null) return null;
        return Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty ? id : throw new ArgumentException($"invalid-{name}");
    }

    private static int? ReadInteger(JsonElement payload, string name)
    {
        if (!payload.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number : throw new ArgumentException($"invalid-{name}");
    }
}
