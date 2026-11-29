using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Dtos;
using SelfClaw.AgentContracts.Events.Dtos;
using SelfClaw.AgentContracts.Inputs.Dtos;
using SelfClaw.AgentContracts.Runtime.Dtos;
using SelfClaw.AgentContracts.Tools.Dtos;
using SelfClaw.AgentCore.Context.Implementations;
using SelfClaw.AgentCore.Inputs.Implementations;

namespace SelfClaw.AgentCore.Runtime.Implementations;

/// <summary>A single-consumer run; dispose it to cancel and join its producer.</summary>
public sealed class AgentRun : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _lifetime;
    private readonly Channel<AgentEvent> _events;
    private readonly AgentExecution _execution;
    private readonly AgentInputSession _inputs;
    private readonly TaskCompletionSource<AgentResult> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _producer;
    private Task? _disposal;

    internal AgentRun(IChatClient client, ChatOptions options, IReadOnlyDictionary<string, AgentTool> tools,
        AgentLimits limits, AgentServices services, AgentContextPolicy contextPolicy, AgentConversationContext context,
        IReadOnlyList<AgentContextSource> sources, AgentInputPolicy? inputPolicy, HashSet<string> seen,
        CancellationToken cancellationToken)
    {
        RunId = Guid.NewGuid();
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _events = Channel.CreateBounded<AgentEvent>(new BoundedChannelOptions(32)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });
        _inputs = new AgentInputSession(inputPolicy);
        _execution = new AgentExecution(RunId, client, options, tools, limits, services, contextPolicy, context,
            sources, _inputs, seen, _events.Writer);
    }

    public Guid RunId { get; }

    /// <summary>Final state, including cancellation. Drain events or dispose the run before awaiting this task.</summary>
    public Task<AgentResult> Completion => _completion.Task;

    public ValueTask<AgentInputReceipt> SubmitInputAsync(AgentSteerInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return ValueTask.FromResult(_inputs.Submit(input, cancellationToken));
    }

    public Task<AgentInputOutcome> WaitForInputAsync(string inputId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputId);
        return _inputs.WaitAsync(inputId, cancellationToken);
    }

    public async IAsyncEnumerable<AgentEvent> ReadEventsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        CancellationTokenSource linked;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposal is not null, this);
            if (_producer is not null)
                throw new InvalidOperationException("A run can be enumerated only once.");
            linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, cancellationToken);
            _inputs.Start(linked.Token);
            _producer = Task.Run(() => ProduceAsync(linked.Token));
        }
        using (linked)
        {
            try
            {
                await foreach (var item in _events.Reader.ReadAllAsync(linked.Token).ConfigureAwait(false))
                {
                    linked.Token.ThrowIfCancellationRequested();
                    yield return item;
                }
                linked.Token.ThrowIfCancellationRequested();
            }
            finally
            {
                await DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_gate)
            return new ValueTask(_disposal ??= DisposeCoreAsync());
    }

    private async Task ProduceAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await _execution.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            _completion.TrySetResult(result);
            if (!cancellationToken.IsCancellationRequested)
                await _events.Writer.WriteAsync(new AgentCompleted(RunId, result), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _completion.TrySetCanceled(cancellationToken);
        }
        catch (Exception exception)
        {
            _completion.TrySetException(exception);
            _events.Writer.TryComplete(exception);
        }
        finally
        {
            _inputs.Close(cancellationToken.IsCancellationRequested ? AgentInputReason.Cancelled : AgentInputReason.RunFailed);
            _events.Writer.TryComplete();
        }
    }

    private async Task DisposeCoreAsync()
    {
        try
        {
            await _lifetime.CancelAsync().ConfigureAwait(false);
        }
        finally
        {
            if (_producer is not null)
                await _producer.ConfigureAwait(false);
            else
            {
                _inputs.Close(AgentInputReason.Cancelled);
                _completion.TrySetResult(_execution.Result());
                _events.Writer.TryComplete();
            }
            _lifetime.Dispose();
        }
    }
}
