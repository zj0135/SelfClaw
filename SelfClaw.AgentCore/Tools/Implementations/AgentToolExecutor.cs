using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Runtime.Dtos;
using SelfClaw.AgentContracts.Tools.Dtos;
using SelfClaw.AgentCore.Errors;
using SelfClaw.AgentCore.Inputs.Implementations;
using SelfClaw.AgentCore.Runtime.Implementations;

namespace SelfClaw.AgentCore.Tools.Implementations;

internal sealed class AgentToolExecutor
{
    private readonly IReadOnlyDictionary<string, AgentTool> _tools;
    private readonly AgentServices _services;
    private readonly AgentInputSession _inputs;

    internal AgentToolExecutor(IReadOnlyDictionary<string, AgentTool> tools, AgentServices services, AgentInputSession inputs)
    {
        _tools = tools;
        _services = services;
        _inputs = inputs;
    }

    internal async ValueTask<AgentToolResult> InvokeAsync(FunctionCallContent content,
        AgentToolCall call, AgentExecutionSnapshot snapshot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_inputs.TryPassInputBoundary()) return Superseded();
        if (!_tools.TryGetValue(call.Name, out var tool))
            return new(Status: AgentToolStatus.Failed, Error: $"Unknown tool: {call.Name}");
        if (content.Exception is not null)
            return new(Status: AgentToolStatus.Failed, Control: tool.Control, Error: content.Exception.Message);
        var invocation = new AgentToolInvocationContext(snapshot.RunId, call);
        var decision = await ApproveAsync(tool, invocation, cancellationToken).ConfigureAwait(false);
        if (decision == AgentApprovalDecision.Superseded) return Superseded();
        if (decision == AgentApprovalDecision.Denied)
            return new(Status: AgentToolStatus.Denied, Control: tool.Control, Error: "Tool approval was denied.",
                Reason: AgentToolResultReason.ApprovalDenied);
        if (!_inputs.TryPassInputBoundary()) return Superseded();
        await CrossBarrierAsync(invocation, snapshot, cancellationToken).ConfigureAwait(false);
        return await InvokeFunctionAsync(tool, invocation, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<AgentApprovalDecision> ApproveAsync(AgentTool tool, AgentToolInvocationContext invocation,
        CancellationToken cancellationToken)
    {
        if (!tool.RequiresApproval)
            return AgentApprovalDecision.Approved;
        if (_services.Approval is null)
            return AgentApprovalDecision.Denied;
        try
        {
            using var approvalCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var approval = _services.Approval.RequestApprovalAsync(
                invocation with { Call = AgentSnapshot.Call(invocation.Call) }, approvalCancellation.Token).AsTask();
            var input = _inputs.WaitForInputAsync(approvalCancellation.Token);
            try
            {
                return await ResolveApprovalAsync(approval, input, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await approvalCancellation.CancelAsync().ConfigureAwait(false);
                // Observe both tasks even when caller cancellation wins the race.
                await ObserveAsync(approval).ConfigureAwait(false);
                await ObserveAsync(input).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            throw new AgentExecutionException(AgentStopReason.ApprovalFailure, exception);
        }
    }

    private async ValueTask<AgentApprovalDecision> ResolveApprovalAsync(Task<AgentApprovalDecision> approval,
        Task input, CancellationToken cancellationToken)
    {
        await Task.WhenAny(approval, input).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!_inputs.TryPassInputBoundary())
            return AgentApprovalDecision.Superseded;
        var decision = await approval.ConfigureAwait(false);
        if (!Enum.IsDefined(decision) || decision == AgentApprovalDecision.Superseded)
            throw new InvalidOperationException("Approval returned a decision without a corresponding input boundary.");
        return decision;
    }

    private async ValueTask CrossBarrierAsync(AgentToolInvocationContext invocation, AgentExecutionSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        if (_services.ExecutionBarrier is null)
            return;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _services.ExecutionBarrier.BeforeToolAsync(invocation with { Call = AgentSnapshot.Call(invocation.Call) },
                snapshot, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            throw new AgentExecutionException(AgentStopReason.ExecutionBarrierFailure, exception);
        }
    }

    private static async ValueTask<AgentToolResult> InvokeFunctionAsync(AgentTool tool,
        AgentToolInvocationContext invocation, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var arguments = new AIFunctionArguments(invocation.Call.Arguments.ToDictionary(p => p.Key, p => AgentSnapshot.Value(p.Value)))
            {
                Context = new Dictionary<object, object?>
                {
                    [nameof(AgentToolInvocationContext)] = invocation with { Call = AgentSnapshot.Call(invocation.Call) }
                }
            };
            var value = await tool.Function.InvokeAsync(arguments, cancellationToken).ConfigureAwait(false);
            var result = value as AgentToolResult ?? new AgentToolResult(value);
            if (!Enum.IsDefined(result.Status) || !Enum.IsDefined(result.Control) || !Enum.IsDefined(result.Reason))
                throw new InvalidOperationException("Tool returned an unknown status or control value.");
            if (tool.Control == AgentToolControl.RequireModelDecision)
                result = result with { Control = tool.Control };
            return AgentSnapshot.Result(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            return new(Status: AgentToolStatus.Failed, Control: tool.Control, Error: exception.Message);
        }
    }

    private static AgentToolResult Superseded() => new(Status: AgentToolStatus.Skipped,
        Error: "A new input superseded this tool call.", Reason: AgentToolResultReason.SupersededByInput);

    private static async Task ObserveAsync(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception) { /* The decision or cancellation is propagated by the owning approval operation. */ }
    }
}
