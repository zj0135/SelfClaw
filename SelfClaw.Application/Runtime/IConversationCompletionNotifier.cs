using SelfClaw.Core.Models;

namespace SelfClaw.Application.Runtime;

public interface IConversationCompletionNotifier
{
    void Notify(ConversationRecord conversation, ConversationTurnRecord turn, IReadOnlyList<MessageRecord> messages);
}
