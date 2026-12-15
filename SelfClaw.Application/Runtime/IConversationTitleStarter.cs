namespace SelfClaw.Application.Runtime;

/// <summary>
/// Fire-and-forget kick-off for first-message title generation. Implementations must never throw and
/// must never block the caller: the turn that starts the generation is on its critical path.
/// </summary>
public interface IConversationTitleStarter
{
    void TryStart(ConversationTitleStart start);
}
