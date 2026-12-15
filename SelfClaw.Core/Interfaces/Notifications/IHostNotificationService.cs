using SelfClaw.Core.Models;

namespace SelfClaw.Core.Interfaces;

public interface IHostNotificationService
{
    event EventHandler<HostNotificationActivation>? Activated;

    void ShowConversationCompleted(Guid conversationId, string title, string message);

    void ShowSubagentContinuationFailed(Guid conversationId, string title, string message);

    void ShowToolApproval(Guid toolExecutionId, Guid? conversationId, string title, string message);

    void ShowAutomationRunFailed(Guid taskId, Guid runId, string title, string message);

    void ShowAutomationRunSucceeded(Guid taskId, Guid runId, string title, string message);
}
