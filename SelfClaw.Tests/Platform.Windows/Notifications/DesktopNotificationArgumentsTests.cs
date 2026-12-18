using FluentAssertions;
using SelfClaw.Core.Models;
using SelfClaw.Platform.Windows.Notifications;

namespace SelfClaw.Tests.Platform.Windows.Notifications;

public sealed class DesktopNotificationArgumentsTests
{
    [Theory]
    [InlineData(WindowsToastArguments.ApproveToolAction, HostNotificationActionKind.ApproveTool)]
    [InlineData(WindowsToastArguments.RejectToolAction, HostNotificationActionKind.RejectTool)]
    public void Build_and_parse_round_trip_tool_approval_actions(string action, HostNotificationActionKind expectedKind)
    {
        var executionId = Guid.NewGuid();

        var encoded = WindowsToastArguments.Build(
            (WindowsToastArguments.ActionKey, action),
            (WindowsToastArguments.ToolExecutionIdKey, executionId.ToString("D")));
        var parsed = WindowsToastArguments.Parse(encoded);
        var activation = WindowsToastArguments.ParseActivation(encoded);

        parsed[WindowsToastArguments.ActionKey].Should().Be(action);
        parsed[WindowsToastArguments.ToolExecutionIdKey].Should().Be(executionId.ToString("D"));
        activation.Action.Should().Be(expectedKind);
        activation.ToolExecutionId.Should().Be(executionId);
    }

    [Fact]
    public void Build_and_parse_round_trip_the_automation_run_action()
    {
        var taskId = Guid.NewGuid();
        var runId = Guid.NewGuid();

        var encoded = WindowsToastArguments.Build(
            (WindowsToastArguments.ActionKey, WindowsToastArguments.OpenAutomationRunAction),
            (WindowsToastArguments.TaskIdKey, taskId.ToString("D")),
            (WindowsToastArguments.RunIdKey, runId.ToString("D")));
        var parsed = WindowsToastArguments.Parse(encoded);
        var activation = WindowsToastArguments.ParseActivation(encoded);

        parsed[WindowsToastArguments.ActionKey].Should().Be(WindowsToastArguments.OpenAutomationRunAction);
        parsed[WindowsToastArguments.TaskIdKey].Should().Be(taskId.ToString("D"));
        parsed[WindowsToastArguments.RunIdKey].Should().Be(runId.ToString("D"));
        activation.Action.Should().Be(HostNotificationActionKind.OpenAutomationRun);
        activation.TaskId.Should().Be(taskId);
        activation.RunId.Should().Be(runId);
    }

    [Fact]
    public void Build_and_parse_escape_values_and_treat_keys_case_insensitively()
    {
        var encoded = WindowsToastArguments.Build(("Action", "open app & inspect"));

        var parsed = WindowsToastArguments.Parse(encoded);

        parsed["action"].Should().Be("open app & inspect");
    }

    [Fact]
    public void ParseActivation_maps_empty_open_app_and_unknown_actions()
    {
        WindowsToastArguments.ParseActivation(null).Action.Should().Be(HostNotificationActionKind.OpenApp);
        WindowsToastArguments.ParseActivation(string.Empty).Action.Should().Be(HostNotificationActionKind.OpenApp);
        WindowsToastArguments.ParseActivation("action=openApp").Action.Should().Be(HostNotificationActionKind.OpenApp);

        var unknown = WindowsToastArguments.ParseActivation("action=customAction");
        unknown.Action.Should().Be(HostNotificationActionKind.Unknown);
        unknown.RawAction.Should().Be("customAction");
    }
}
