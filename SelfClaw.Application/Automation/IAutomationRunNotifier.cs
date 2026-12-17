using SelfClaw.Core.Models;

namespace SelfClaw.Application.Automation;

public interface IAutomationRunNotifier
{
    Task NotifyAsync(AutomationTaskRecord task, AutomationRunRecord run, CancellationToken cancellationToken = default);
}
