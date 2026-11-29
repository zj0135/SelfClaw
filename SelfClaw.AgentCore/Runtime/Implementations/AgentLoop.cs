using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Context.Dtos;
using SelfClaw.AgentContracts.Events.Dtos;
using SelfClaw.AgentContracts.Inputs.Dtos;
using SelfClaw.AgentContracts.Runtime.Dtos;
using SelfClaw.AgentContracts.Tools.Dtos;
using SelfClaw.AgentCore.Context.Implementations;
using SelfClaw.AgentCore.Inputs.Implementations;

namespace SelfClaw.AgentCore.Runtime.Implementations;

/// <summary>A reusable loop configuration. The caller owns its client, tools and services.</summary>
public sealed class AgentLoop
{
    private readonly IChatClient _client;
    private readonly ChatOptions _options;
    private readonly IReadOnlyDictionary<string, AgentTool> _tools;
    private readonly AgentLimits _limits;
    private readonly AgentServices _services;
    private readonly AgentContextPolicy _contextPolicy;
    private readonly IReadOnlyList<AgentContextSource> _contextSources;
    private readonly AgentInputPolicy? _inputPolicy;

    public AgentLoop(IChatClient client, ChatOptions? options = null,
        IEnumerable<AgentTool>? tools = null, AgentLimits? limits = null, AgentServices? services = null,
        AgentContextPolicy? contextPolicy = null, IEnumerable<AgentContextSource>? contextSources = null,
        AgentInputPolicy? inputPolicy = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (options?.Tools is { Count: > 0 })
            throw new ArgumentException("Register bound tools through the tools argument.", nameof(options));
        _client = client;
        _options = options?.Clone() ?? new ChatOptions();
        _limits = limits ?? new AgentLimits();
        _services = services ?? new AgentServices();
        _contextPolicy = contextPolicy ?? new AgentContextPolicy();
        var reserve = AgentContextRules.ValidatePolicy(_contextPolicy, _options);
        if (_options.MaxOutputTokens is null && reserve > 0)
            _options.MaxOutputTokens = reserve;
        AgentValidation.Limits(_limits);
        _tools = BuildTools(tools ?? []);
        _contextSources = BuildSources(contextSources ?? []);
        AgentInputSession.ValidatePolicy(inputPolicy);
        _inputPolicy = inputPolicy;
    }

    /// <summary>Creates a single-consumer run. Execution starts when ReadEventsAsync is enumerated.</summary>
    public AgentRun CreateRun(AgentInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var context = AgentContextFactory.Create(input);
        AgentContributionRules.ValidateStored(context.Contributions, _contextSources, _contextPolicy.MaxContributions);
        var seen = AgentValidation.History(context.Units.SelectMany(unit => unit.Messages));
        return new AgentRun(_client, _options.Clone(), _tools, _limits, _services, _contextPolicy, context,
            _contextSources, _inputPolicy, seen, cancellationToken);
    }

    public async IAsyncEnumerable<AgentEvent> RunAsync(AgentInput input,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var run = CreateRun(input, cancellationToken);
        await using (run.ConfigureAwait(false))
        {
            await foreach (var item in run.ReadEventsAsync(cancellationToken).ConfigureAwait(false))
                yield return item;
        }
    }

    private static Dictionary<string, AgentTool> BuildTools(IEnumerable<AgentTool> tools)
    {
        var result = new Dictionary<string, AgentTool>(StringComparer.Ordinal);
        foreach (var tool in tools)
        {
            ArgumentNullException.ThrowIfNull(tool);
            ArgumentNullException.ThrowIfNull(tool.Function);
            ArgumentException.ThrowIfNullOrWhiteSpace(tool.Function.Name);
            if (!Enum.IsDefined(tool.Control))
                throw new ArgumentOutOfRangeException(nameof(tools), "Unknown tool control.");
            if (!result.TryAdd(tool.Function.Name, tool))
                throw new ArgumentException($"Duplicate tool name: {tool.Function.Name}", nameof(tools));
        }
        return result;
    }

    private static IReadOnlyList<AgentContextSource> BuildSources(IEnumerable<AgentContextSource> sources)
    {
        var result = new List<AgentContextSource>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentException.ThrowIfNullOrWhiteSpace(source.Id);
            ArgumentNullException.ThrowIfNull(source.Contributor);
            if (!ids.Add(source.Id)) throw new ArgumentException("Duplicate context source ID.", nameof(sources));
            result.Add(source);
        }
        return result;
    }
}
