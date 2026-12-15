using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;

namespace SelfClaw.Tests.TestDoubles;

internal sealed class NullHostNotificationService : IHostNotificationService
{
    public event EventHandler<HostNotificationActivation>? Activated
    {
        add { }
        remove { }
    }

    public void ShowConversationCompleted(Guid conversationId, string title, string message) { }

    public void ShowSubagentContinuationFailed(Guid conversationId, string title, string message) { }

    public void ShowToolApproval(Guid toolExecutionId, Guid? conversationId, string title, string message) { }

    public void ShowAutomationRunFailed(Guid taskId, Guid runId, string title, string message) { }

    public void ShowAutomationRunSucceeded(Guid taskId, Guid runId, string title, string message) { }
}
