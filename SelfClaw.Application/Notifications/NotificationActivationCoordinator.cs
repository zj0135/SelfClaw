using Microsoft.Extensions.Logging;
using SelfClaw.Application.Approvals;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Runtime;

namespace SelfClaw.Application.Notifications;

/// <summary>
/// Routes OS notification activations and shell foreground activation requests across tool approval
/// resolution, interactive conversation lookup (unwrapping subagent conversations to their parent),
/// and automation run navigation, delegating window restoration and view navigation to the UI shell.
/// </summary>
public sealed class NotificationActivationCoordinator
{
    private readonly IConversationRepository _conversations;
    private readonly ToolApprovalCoordinator _approvals;
    private readonly IShellActivationTarget _shellTarget;
    private readonly IShellNavigationTarget _navigationTarget;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<NotificationActivationCoordinator> _logger;
    private int _generation;

    public NotificationActivationCoordinator(
        IConversationRepository conversations,
        ToolApprovalCoordinator approvals,
        IShellActivationTarget shellTarget,
        IShellNavigationTarget navigationTarget,
        IUiDispatcher dispatcher,
        ILogger<NotificationActivationCoordinator> logger)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(shellTarget);
        ArgumentNullException.ThrowIfNull(navigationTarget);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(logger);

        _conversations = conversations;
        _approvals = approvals;
        _shellTarget = shellTarget;
        _navigationTarget = navigationTarget;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    public async Task<bool> HandleActivationAsync(
        HostNotificationActivation activation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(activation);

        switch (activation.Action)
        {
            case HostNotificationActionKind.ApproveTool:
            case HostNotificationActionKind.RejectTool:
            {
                if (activation.ToolExecutionId is not Guid executionId)
                {
                    return false;
                }

                var decision = activation.Action == HostNotificationActionKind.ApproveTool
                    ? ToolApprovalDecision.Approved
                    : ToolApprovalDecision.Denied;
                var resolved = _approvals.TryResolve(executionId, decision);
                await ActivateAsync(conversationId: null, cancellationToken).ConfigureAwait(false);
                return resolved;
            }
            case HostNotificationActionKind.OpenConversation:
                return activation.ConversationId is Guid conversationId &&
                       await ActivateAsync(conversationId, cancellationToken).ConfigureAwait(false);
            case HostNotificationActionKind.OpenAutomationRun:
                return activation.RunId is Guid runId &&
                       await ActivateAutomationRunAsync(runId, cancellationToken).ConfigureAwait(false);
            case HostNotificationActionKind.OpenApp:
                return await ActivateAsync(conversationId: null, cancellationToken).ConfigureAwait(false);
            default:
                _logger.LogWarning("Unsupported notification action {Action}.", activation.RawAction);
                return false;
        }
    }

    public async Task<bool> ActivateAsync(
        Guid? conversationId = null,
        CancellationToken cancellationToken = default)
    {
        if (_dispatcher.IsShuttingDown)
        {
            return false;
        }

        var generation = Interlocked.Increment(ref _generation);
        await RunOnUiAsync(_shellTarget.RestoreMainWindow, cancellationToken).ConfigureAwait(false);
        if (conversationId is not Guid id)
        {
            return true;
        }

        try
        {
            await RunOnUiAsync(() => _navigationTarget.EnsureInitializedAsync(cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            var conversation = await _conversations.GetConversationAsync(id, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("该会话已删除，无法打开。");
            var parentId = conversation.Kind == ConversationKind.Subagent
                ? conversation.ParentConversationId
                : conversation.Id;
            if (parentId is not Guid target)
            {
                throw new InvalidOperationException("该通知没有可打开的交互会话。");
            }

            if (Volatile.Read(ref _generation) != generation || _dispatcher.IsShuttingDown)
            {
                return false;
            }

            return await RunOnUiAsync(
                async () =>
                {
                    if (Volatile.Read(ref _generation) != generation || _dispatcher.IsShuttingDown)
                    {
                        return false;
                    }

                    await _navigationTarget.OpenConversationAsync(target, cancellationToken);
                    return true;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Could not activate conversation {ConversationId}.", conversationId);
            if (!_dispatcher.IsShuttingDown)
            {
                await RunOnUiAsync(
                    () => _navigationTarget.NotifyConversationUnavailable(id, exception.Message),
                    cancellationToken).ConfigureAwait(false);
            }

            return false;
        }
    }

    public async Task<bool> ActivateAutomationRunAsync(
        Guid runId,
        CancellationToken cancellationToken = default)
    {
        if (_dispatcher.IsShuttingDown)
        {
            return false;
        }

        await RunOnUiAsync(
            () =>
            {
                _shellTarget.RestoreMainWindow();
                _navigationTarget.OpenAutomationRun(runId);
            },
            cancellationToken).ConfigureAwait(false);
        return true;
    }

    private Task RunOnUiAsync(Action action, CancellationToken cancellationToken)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        return _dispatcher.InvokeAsync(action, cancellationToken);
    }

    private Task RunOnUiAsync(Func<Task> action, CancellationToken cancellationToken)
        => _dispatcher.CheckAccess()
            ? action()
            : InvokeUiTaskAsync(action, cancellationToken);

    private Task<T> RunOnUiAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
        => _dispatcher.CheckAccess()
            ? action()
            : InvokeUiTaskAsync(action, cancellationToken);

    private async Task InvokeUiTaskAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        var task = await _dispatcher.InvokeAsync(action, cancellationToken).ConfigureAwait(false);
        await task.ConfigureAwait(false);
    }

    private async Task<T> InvokeUiTaskAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        var task = await _dispatcher.InvokeAsync(action, cancellationToken).ConfigureAwait(false);
        return await task.ConfigureAwait(false);
    }
}
