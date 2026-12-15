namespace SelfClaw.Application.Runtime;

public static class ConversationTitles
{
    public const string NewConversation = "New chat";
    private const int MaximumLength = 48;

    public static string FromPrompt(string prompt)
    {
        var title = prompt.ReplaceLineEndings(" ").Trim();
        return title.Length > MaximumLength ? title[..MaximumLength] + "..." : title;
    }
}
