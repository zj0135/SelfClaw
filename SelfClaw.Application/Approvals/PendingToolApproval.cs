using SelfClaw.Core.Runtime;

namespace SelfClaw.Application.Approvals;

internal sealed record PendingToolApproval(
    ToolApprovalRequest Request,
    TaskCompletionSource<ToolApprovalDecision> CompletionSource,
    CancellationTokenRegistration CancellationRegistration);
