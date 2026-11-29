using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Inputs.Dtos;
using SelfClaw.AgentCore.Inputs.Dtos;
using SelfClaw.AgentCore.Runtime.Implementations;

namespace SelfClaw.AgentCore.Inputs.Implementations;

internal sealed class AgentInputSession
{
    private readonly object _gate = new();
    private readonly AgentInputPolicy? _policy;
    private readonly Dictionary<string, AgentPendingInput> _accepted = new(StringComparer.Ordinal);
    private readonly Queue<AgentPendingInput> _queue = new();
    private TaskCompletionSource _pulse = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationToken _runCancellation;
    private bool _started;
    private bool _closed;
    private int _unsettled;

    internal AgentInputSession(AgentInputPolicy? policy) => _policy = policy;

    internal static void ValidatePolicy(AgentInputPolicy? policy)
    {
        if (policy is null) return;
        ArgumentOutOfRangeException.ThrowIfLessThan(policy.MaxPendingInputs, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(policy.MaxAcceptedInputs, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(policy.MaxInputBytes, 1);
    }

    internal void Start(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _started = true;
            _runCancellation = cancellationToken;
        }
    }

    internal AgentInputReceipt Submit(AgentSteerInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.InputId);
        ArgumentNullException.ThrowIfNull(input.Messages);
        cancellationToken.ThrowIfCancellationRequested();
        if (_policy is null) return new(input.InputId, false, AgentInputReason.Disabled);
        if (!IsValid(input)) return new(input.InputId, false, AgentInputReason.InvalidContent);
        var captured = Copy(input);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(captured.Messages, AIJsonUtilities.DefaultOptions);
        if (bytes.Length > _policy.MaxInputBytes) return new(input.InputId, false, AgentInputReason.TooLarge);
        var fingerprint = Convert.ToHexString(SHA256.HashData(bytes));
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_accepted.TryGetValue(input.InputId, out var existing))
                return existing.Fingerprint != fingerprint ? new(input.InputId, false, AgentInputReason.ConflictingId)
                    : new(input.InputId, true, Outcome: existing.Completion.Task.IsCompletedSuccessfully ? existing.Completion.Task.Result : null);
            if (_closed || _runCancellation.IsCancellationRequested) return new(input.InputId, false, AgentInputReason.Closed);
            if (!_started) return new(input.InputId, false, AgentInputReason.NotStarted);
            if (_accepted.Count >= _policy.MaxAcceptedInputs || _unsettled >= _policy.MaxPendingInputs)
                return new(input.InputId, false, AgentInputReason.CapacityExceeded);
            var entry = new AgentPendingInput(captured, fingerprint);
            _accepted.Add(input.InputId, entry);
            _queue.Enqueue(entry);
            _unsettled++;
            _pulse.TrySetResult();
            return new(input.InputId, true);
        }
    }

    internal Task<AgentInputOutcome> WaitAsync(string inputId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputId);
        lock (_gate)
        {
            if (!_accepted.TryGetValue(inputId, out var entry))
                throw new ArgumentException("Input was not accepted by this run.", nameof(inputId));
            return entry.Completion.Task.WaitAsync(cancellationToken);
        }
    }

    internal bool TryPassInputBoundary()
    {
        lock (_gate) return _unsettled == 0;
    }

    internal void CloseIntake()
    {
        lock (_gate) _closed = true;
    }

    internal Task WaitForInputAsync(CancellationToken cancellationToken)
    {
        lock (_gate) return _pulse.Task.WaitAsync(cancellationToken);
    }

    internal AgentInputBatch? TakeBatch(bool closeWhenEmpty)
    {
        lock (_gate)
        {
            if (_queue.Count == 0)
            {
                if (closeWhenEmpty) _closed = true;
                return null;
            }
            var inputs = _queue.Select(entry => Copy(entry.Input)).ToArray();
            _queue.Clear();
            return new(Guid.NewGuid(), inputs);
        }
    }

    internal IReadOnlyList<AgentInputOutcome> Settle(AgentInputBatch batch, AgentInputDisposition disposition,
        AgentInputReason reason = AgentInputReason.None, string? error = null)
    {
        lock (_gate)
        {
            var outcomes = new List<AgentInputOutcome>();
            foreach (var input in batch.Inputs)
            {
                var entry = _accepted[input.InputId];
                var outcome = new AgentInputOutcome(input.InputId, disposition, reason, batch.BoundaryId, error);
                if (entry.Completion.TrySetResult(outcome))
                {
                    _unsettled--;
                    outcomes.Add(outcome);
                }
            }
            if (_unsettled == 0) _pulse = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return outcomes;
        }
    }

    internal IReadOnlyList<AgentInputOutcome> Close(AgentInputReason reason)
    {
        lock (_gate)
        {
            _closed = true;
            var outcomes = new List<AgentInputOutcome>();
            foreach (var entry in _accepted.Values)
            {
                var outcome = new AgentInputOutcome(entry.Input.InputId, AgentInputDisposition.NotApplied, reason);
                if (entry.Completion.TrySetResult(outcome)) outcomes.Add(outcome);
            }
            _unsettled = 0;
            _queue.Clear();
            return outcomes;
        }
    }

    internal IReadOnlyList<AgentInputOutcome> Outcomes()
    {
        lock (_gate)
            return _accepted.Values.Where(entry => entry.Completion.Task.IsCompletedSuccessfully)
                .Select(entry => entry.Completion.Task.Result).ToArray();
    }

    private static AgentSteerInput Copy(AgentSteerInput input) =>
        input with { Messages = input.Messages.Select(AgentSnapshot.Message).ToArray() };

    private static bool IsValid(AgentSteerInput input) => input.InputId.Length <= 256 && input.Messages.Count > 0
        && input.Messages.All(message => message is not null && message.Role == ChatRole.User
            && message.RawRepresentation is null && message.AdditionalProperties is null && message.Contents.Count > 0
            && message.Contents.All(content => content is TextContent or DataContent or UriContent
                && content.RawRepresentation is null && content.AdditionalProperties is null));
}
