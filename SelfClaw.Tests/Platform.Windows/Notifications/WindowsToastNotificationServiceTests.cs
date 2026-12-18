using FluentAssertions;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Platform.Windows.Notifications;

namespace SelfClaw.Tests.Platform.Windows.Notifications;

public sealed class WindowsToastNotificationServiceTests
{
    [Fact]
    public void ShouldShowNotification_suppresses_toasts_only_when_main_window_is_visible()
    {
        var visibility = new StubVisibilitySource { IsMainWindowVisible = true };
        using var service = new WindowsToastNotificationService(visibilitySource: visibility);

        service.ShouldShowNotification().Should().BeFalse();

        visibility.IsMainWindowVisible = false;
        service.ShouldShowNotification().Should().BeTrue();
    }

    [Fact]
    public void ShouldShowNotification_allows_toasts_when_no_visibility_source_is_registered()
    {
        using var service = new WindowsToastNotificationService();

        service.ShouldShowNotification().Should().BeTrue();
    }

    [Fact]
    public void DispatchRawActivation_raises_strongly_typed_event_for_subscribers()
    {
        var conversationId = Guid.NewGuid();
        var received = new List<HostNotificationActivation>();
        using var service = new WindowsToastNotificationService();
        service.Activated += (_, activation) => received.Add(activation);

        var encoded = WindowsToastArguments.Build(
            (WindowsToastArguments.ActionKey, WindowsToastArguments.OpenConversationAction),
            (WindowsToastArguments.ConversationIdKey, conversationId.ToString("D")));
        service.DispatchRawActivation(encoded);

        received.Should().ContainSingle().Which.Should().BeEquivalentTo(new HostNotificationActivation(
            HostNotificationActionKind.OpenConversation,
            ConversationId: conversationId,
            RawAction: WindowsToastArguments.OpenConversationAction));
    }

    private sealed class StubVisibilitySource : IMainWindowVisibilitySource
    {
        public bool IsMainWindowVisible { get; set; }
    }
}
