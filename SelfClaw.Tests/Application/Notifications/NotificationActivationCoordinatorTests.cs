using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Application.Approvals;
using SelfClaw.Application.Notifications;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Options;
using SelfClaw.Core.Runtime;
using SelfClaw.Infrastructure.Data.Sqlite;
using SelfClaw.Infrastructure.Data.Sqlite.Repositories;
using SelfClaw.Tests.TestDoubles;

namespace SelfClaw.Tests.Application.Notifications;

public sealed class NotificationActivationCoordinatorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
    private readonly StoragePaths _paths;

    public NotificationActivationCoordinatorTests()
    {
        _paths = StoragePathDefaults.Create(_root, Path.Combine(_root, "test.db"), Path.Combine(_root, "secrets"));
    }

    [Fact]
    public async Task HandleActivationAsync_routes_approvals_subagent_parent_lookup_and_automation_runs()
    {
        var database = new SqliteDatabase(_paths);
        await database.EnsureInitializedAsync();
        var conversations = new SqliteConversationRepository(database);
        var now = DateTimeOffset.UtcNow;

        var parent = await conversations.UpsertConversationAsync(new ConversationRecord(
            Guid.NewGuid(), "Parent", null, ToolPermissionMode.RequireApproval, "build", now, now));
        var child = await conversations.UpsertConversationAsync(new ConversationRecord(
            Guid.NewGuid(), "Child", null, ConversationMode.Programming, ToolPermissionMode.RequireApproval,
            "explorer", now, now, Kind: ConversationKind.Subagent, ParentConversationId: parent.Id));

        var approvals = new ToolApprovalCoordinator();
        var executionId = Guid.NewGuid();
        var approvalTask = approvals.RequestApprovalAsync(new ToolApprovalRequest(
            executionId, "run_command", "Run", "Run command", "{}", parent.Id));

        var shellTarget = new NoOpShellActivationTarget();
        var navigation = new RecordingNavigationTarget();
        var coordinator = new NotificationActivationCoordinator(
            conversations,
            approvals,
            shellTarget,
            navigation,
            new ImmediateUiDispatcher(),
            NullLogger<NotificationActivationCoordinator>.Instance);

        (await coordinator.HandleActivationAsync(new HostNotificationActivation(
            HostNotificationActionKind.ApproveTool, ToolExecutionId: executionId))).Should().BeTrue();
        (await approvalTask).Should().Be(ToolApprovalDecision.Approved);

        (await coordinator.HandleActivationAsync(new HostNotificationActivation(
            HostNotificationActionKind.OpenConversation, ConversationId: child.Id))).Should().BeTrue();
        navigation.OpenedConversations.Should().ContainSingle().Which.Should().Be(parent.Id);

        var runId = Guid.NewGuid();
        (await coordinator.HandleActivationAsync(new HostNotificationActivation(
            HostNotificationActionKind.OpenAutomationRun, RunId: runId))).Should().BeTrue();
        navigation.OpenedAutomationRuns.Should().ContainSingle().Which.Should().Be(runId);

        var missingId = Guid.NewGuid();
        (await coordinator.HandleActivationAsync(new HostNotificationActivation(
            HostNotificationActionKind.OpenConversation, ConversationId: missingId))).Should().BeFalse();
        navigation.UnavailableNotifications.Should().ContainSingle().Which.ConversationId.Should().Be(missingId);

        shellTarget.RestoreCalls.Should().Be(4);
    }

    public void Dispose()
    {
        SqliteTestPools.ClearFor(_paths.DatabasePath);
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class RecordingNavigationTarget : IShellNavigationTarget
    {
        public List<Guid> OpenedConversations { get; } = [];
        public List<Guid> OpenedAutomationRuns { get; } = [];
        public List<(Guid ConversationId, string Error)> UnavailableNotifications { get; } = [];

        public Task EnsureInitializedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task OpenConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
        {
            OpenedConversations.Add(conversationId);
            return Task.CompletedTask;
        }

        public void NotifyConversationUnavailable(Guid conversationId, string errorMessage)
            => UnavailableNotifications.Add((conversationId, errorMessage));

        public void OpenAutomationRun(Guid runId) => OpenedAutomationRuns.Add(runId);
    }
}
