using CommunityToolkit.WinUI.Notifications;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;

namespace SelfClaw.Platform.Windows.Notifications;

public sealed class WindowsToastNotificationService : IHostNotificationService, IDisposable
{
    private readonly object _activationGate = new();
    private readonly ILogger<WindowsToastNotificationService> _logger;
    private readonly IMainWindowVisibilitySource? _visibilitySource;
    private EventHandler<HostNotificationActivation>? _activated;
    private bool _toastActivationRegistered;
    private bool _disposed;

    public WindowsToastNotificationService(
        ILogger<WindowsToastNotificationService>? logger = null,
        IMainWindowVisibilitySource? visibilitySource = null)
    {
        _logger = logger ?? NullLogger<WindowsToastNotificationService>.Instance;
        _visibilitySource = visibilitySource;
    }

    public event EventHandler<HostNotificationActivation>? Activated
    {
        add
        {
            if (value is null)
            {
                return;
            }

            lock (_activationGate)
            {
                if (_disposed)
                {
                    return;
                }

                _activated += value;
                EnsureToastActivationRegisteredLocked();
            }
        }
        remove
        {
            if (value is null)
            {
                return;
            }

            lock (_activationGate)
            {
                _activated -= value;
                if (_activated is null)
                {
                    UnregisterToastActivationLocked();
                }
            }
        }
    }

    public void ShowConversationCompleted(Guid conversationId, string title, string message)
    {
        var openArguments = WindowsToastArguments.Build(
            (WindowsToastArguments.ActionKey, WindowsToastArguments.OpenConversationAction),
            (WindowsToastArguments.ConversationIdKey, conversationId.ToString()));

        ShowCore(builder =>
        {
            AddRootConversationArguments(builder, conversationId);
            AddNotificationText(builder, title, message);
            builder.AddButton(new ToastButton("Open", openArguments));
        });
    }

    public void ShowSubagentContinuationFailed(Guid conversationId, string title, string message)
    {
        var openArguments = WindowsToastArguments.Build(
            (WindowsToastArguments.ActionKey, WindowsToastArguments.OpenConversationAction),
            (WindowsToastArguments.ConversationIdKey, conversationId.ToString()));

        ShowCore(builder =>
        {
            AddRootConversationArguments(builder, conversationId);
            AddNotificationText(
                builder,
                string.IsNullOrWhiteSpace(title) ? "Subagent continuation failed" : title,
                message);
            builder.AddButton(new ToastButton("Open", openArguments));
        });
    }

    public void ShowToolApproval(Guid toolExecutionId, Guid? conversationId, string title, string message)
    {
        ShowCore(builder =>
        {
            if (conversationId is Guid targetConversationId)
            {
                AddRootConversationArguments(builder, targetConversationId);
            }
            else
            {
                builder.AddArgument(WindowsToastArguments.ActionKey, WindowsToastArguments.OpenAppAction);
            }

            AddNotificationText(builder, title, message);
            builder.AddButton(
                new ToastButton(
                    "允许",
                    WindowsToastArguments.Build(
                        (WindowsToastArguments.ActionKey, WindowsToastArguments.ApproveToolAction),
                        (WindowsToastArguments.ToolExecutionIdKey, toolExecutionId.ToString()))));
            builder.AddButton(
                new ToastButton(
                    "拒绝",
                    WindowsToastArguments.Build(
                        (WindowsToastArguments.ActionKey, WindowsToastArguments.RejectToolAction),
                        (WindowsToastArguments.ToolExecutionIdKey, toolExecutionId.ToString()))));
        });
    }

    public void ShowAutomationRunFailed(Guid taskId, Guid runId, string title, string message)
        => ShowAutomationRun(taskId, runId, title, message);

    public void ShowAutomationRunSucceeded(Guid taskId, Guid runId, string title, string message)
        => ShowAutomationRun(taskId, runId, title, message);

    public void Dispose()
    {
        lock (_activationGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _activated = null;
            UnregisterToastActivationLocked();
        }
    }

    internal bool ShouldShowNotification()
        => _visibilitySource?.IsMainWindowVisible != true;

    internal void DispatchRawActivation(string? argumentsText)
    {
        EventHandler<HostNotificationActivation>? handlers;
        lock (_activationGate)
        {
            if (_disposed)
            {
                return;
            }

            handlers = _activated;
        }

        if (handlers is null)
        {
            return;
        }

        var activation = WindowsToastArguments.ParseActivation(argumentsText);
        handlers.Invoke(this, activation);
    }

    private void ShowAutomationRun(Guid taskId, Guid runId, string title, string message)
    {
        var openArguments = WindowsToastArguments.Build(
            (WindowsToastArguments.ActionKey, WindowsToastArguments.OpenAutomationRunAction),
            (WindowsToastArguments.TaskIdKey, taskId.ToString()),
            (WindowsToastArguments.RunIdKey, runId.ToString()));

        ShowCore(builder =>
        {
            builder.AddArgument(WindowsToastArguments.ActionKey, WindowsToastArguments.OpenAutomationRunAction);
            builder.AddArgument(WindowsToastArguments.TaskIdKey, taskId.ToString());
            builder.AddArgument(WindowsToastArguments.RunIdKey, runId.ToString());
            AddNotificationText(builder, title, message);
            builder.AddButton(new ToastButton("查看", openArguments));
        });
    }

    private void ShowCore(Action<ToastContentBuilder> configure)
    {
        if (!ShouldShowNotification())
        {
            return;
        }

        try
        {
            var builder = new ToastContentBuilder();
            configure(builder);
            builder.Show();
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to show a Windows toast notification.");
        }
    }

    private void EnsureToastActivationRegisteredLocked()
    {
        if (_toastActivationRegistered)
        {
            return;
        }

        try
        {
            ToastNotificationManagerCompat.OnActivated += OnToastActivated;
            _toastActivationRegistered = true;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to register Windows toast activation.");
        }
    }

    private void UnregisterToastActivationLocked()
    {
        if (!_toastActivationRegistered)
        {
            return;
        }

        try
        {
            ToastNotificationManagerCompat.OnActivated -= OnToastActivated;
            _toastActivationRegistered = false;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to unregister Windows toast activation.");
        }
    }

    private void OnToastActivated(ToastNotificationActivatedEventArgsCompat args)
        => DispatchRawActivation(args.Argument);

    private static void AddRootConversationArguments(ToastContentBuilder builder, Guid conversationId)
    {
        builder.AddArgument(WindowsToastArguments.ActionKey, WindowsToastArguments.OpenConversationAction);
        builder.AddArgument(WindowsToastArguments.ConversationIdKey, conversationId.ToString());
    }

    private static void AddNotificationText(ToastContentBuilder builder, string title, string message)
    {
        builder.AddText(string.IsNullOrWhiteSpace(title) ? "SelfClaw" : title.Trim());

        if (!string.IsNullOrWhiteSpace(message))
        {
            builder.AddText(message.Trim());
        }
    }
}
