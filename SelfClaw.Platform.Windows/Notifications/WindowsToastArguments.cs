using System.Text;
using SelfClaw.Core.Models;

namespace SelfClaw.Platform.Windows.Notifications;

internal static class WindowsToastArguments
{
    public const string ActionKey = "action";
    public const string ConversationIdKey = "conversationId";
    public const string ToolExecutionIdKey = "toolExecutionId";
    public const string TaskIdKey = "taskId";
    public const string RunIdKey = "runId";

    public const string OpenAppAction = "openApp";
    public const string OpenConversationAction = "openConversation";
    public const string OpenAutomationRunAction = "openAutomationRun";
    public const string ApproveToolAction = "approveTool";
    public const string RejectToolAction = "rejectTool";

    public static string Build(params (string Key, string Value)[] arguments)
    {
        var builder = new StringBuilder();

        foreach (var (key, value) in arguments)
        {
            if (builder.Length > 0)
            {
                builder.Append('&');
            }

            builder.Append(Uri.EscapeDataString(key));
            builder.Append('=');
            builder.Append(Uri.EscapeDataString(value));
        }

        return builder.ToString();
    }

    public static IReadOnlyDictionary<string, string> Parse(string? arguments)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return values;
        }

        foreach (var segment in arguments.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separatorIndex = segment.IndexOf('=');
            if (separatorIndex < 0)
            {
                values[Uri.UnescapeDataString(segment)] = string.Empty;
                continue;
            }

            var key = Uri.UnescapeDataString(segment[..separatorIndex]);
            var value = Uri.UnescapeDataString(segment[(separatorIndex + 1)..]);
            values[key] = value;
        }

        return values;
    }

    public static HostNotificationActivation ParseActivation(string? argumentsText)
    {
        var arguments = Parse(argumentsText);
        arguments.TryGetValue(ActionKey, out var action);
        return action switch
        {
            ApproveToolAction => new HostNotificationActivation(
                HostNotificationActionKind.ApproveTool,
                ToolExecutionId: TryReadGuid(arguments, ToolExecutionIdKey),
                RawAction: action),
            RejectToolAction => new HostNotificationActivation(
                HostNotificationActionKind.RejectTool,
                ToolExecutionId: TryReadGuid(arguments, ToolExecutionIdKey),
                RawAction: action),
            OpenConversationAction => new HostNotificationActivation(
                HostNotificationActionKind.OpenConversation,
                ConversationId: TryReadGuid(arguments, ConversationIdKey),
                RawAction: action),
            OpenAutomationRunAction => new HostNotificationActivation(
                HostNotificationActionKind.OpenAutomationRun,
                TaskId: TryReadGuid(arguments, TaskIdKey),
                RunId: TryReadGuid(arguments, RunIdKey),
                RawAction: action),
            null or "" or OpenAppAction => new HostNotificationActivation(
                HostNotificationActionKind.OpenApp,
                RawAction: action),
            _ => new HostNotificationActivation(
                HostNotificationActionKind.Unknown,
                RawAction: action)
        };
    }

    private static Guid? TryReadGuid(IReadOnlyDictionary<string, string> arguments, string key)
        => arguments.TryGetValue(key, out var raw) && Guid.TryParse(raw, out var value)
            ? value
            : null;
}
