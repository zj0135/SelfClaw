namespace SelfClaw.Core.Interfaces;

public interface ISubagentActivityScopeController
{
    void SetScopeClosed(Guid parentConversationId, bool closed);
}
