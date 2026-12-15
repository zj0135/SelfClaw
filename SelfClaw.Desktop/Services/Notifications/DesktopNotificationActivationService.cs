using Microsoft.Extensions.Logging;
using SelfClaw.Core.Models;
using SelfClaw.Core.Runtime;
using SelfClaw.Desktop.Services.Tools;
using SelfClaw.Desktop.Services.Windowing;

namespace SelfClaw.Desktop.Services.Notifications;

internal sealed class DesktopNotificationActivationService
{
    private readonly DesktopConversationActivationService _activation;
    private readonly DesktopToolApprovalHandler _approvals;
    private readonly ILogger<DesktopNotificationActivationService> _logger;

    public DesktopNotificationActivationService(
        DesktopConversationActivationService activation,
        DesktopToolApprovalHandler approvals,
        ILogger<DesktopNotificationActivationService> logger)
    {
        ArgumentNullException.ThrowIfNull(activation);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(logger);
        _activation = activation;
        _approvals = approvals;
        _logger = logger;
    }

    public async Task<bool> HandleActivationAsync(HostNotificationActivation activation)
    {
        ArgumentNullException.ThrowIfNull(activation);
        switch (activation.Action)
        {
            case HostNotificationActionKind.ApproveTool:
            case HostNotificationActionKind.RejectTool:
                if (activation.ToolExecutionId is not Guid executionId) return false;
                var resolved = _approvals.TryResolve(
                    executionId,
                    activation.Action == HostNotificationActionKind.ApproveTool
                        ? ToolApprovalDecision.Approved
                        : ToolApprovalDecision.Denied);
                await _activation.ActivateAsync();
                return resolved;
            case HostNotificationActionKind.OpenConversation:
                if (activation.ConversationId is Guid conversationId)
                    return await _activation.ActivateAsync(conversationId);
                return false;
            case HostNotificationActionKind.OpenAutomationRun:
                if (activation.RunId is Guid runId)
                    return await _activation.ActivateAutomationAsync(runId);
                return false;
            case HostNotificationActionKind.OpenApp:
                return await _activation.ActivateAsync();
            default:
                _logger.LogWarning("Unsupported notification action {Action}.", activation.RawAction);
                return false;
        }
    }
}
