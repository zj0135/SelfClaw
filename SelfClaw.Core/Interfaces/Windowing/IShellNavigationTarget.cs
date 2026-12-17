namespace SelfClaw.Core.Interfaces;

/// <summary>
/// Shell-side navigation surface driven by application-level activation workflows
/// (such as OS notification clicks and second-instance launches) without leaking
/// shell ViewModels or WebView channels into <c>SelfClaw.Application</c>.
/// </summary>
public interface IShellNavigationTarget
{
    Task EnsureInitializedAsync(CancellationToken cancellationToken = default);

    Task OpenConversationAsync(Guid conversationId, CancellationToken cancellationToken = default);

    void NotifyConversationUnavailable(Guid conversationId, string errorMessage);

    void OpenAutomationRun(Guid runId);
}
