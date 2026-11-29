using System.Text.Json;
using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Providers.Abstractions;

namespace SelfClaw.LlmProvider.Providers.DeepSeek;

internal sealed class DeepSeekRequestPolicy : ILlmModelPolicy
{
    public LlmModel Apply(LlmConnection connection, LlmModel model)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(model);
        var effort = NormalizeEffort(model.ReasoningEffort ?? ReadOption(model, "reasoning_effort"));
        var thinking = ReadOption(model, "thinking.type");
        if (thinking is not (null or "enabled" or "disabled"))
            throw new ArgumentException("DeepSeek thinking.type must be 'enabled' or 'disabled'.", nameof(model));

        // Typed effort is an explicit decision; null leaves the server's default unchanged.
        if (effort is not null)
            thinking = effort == "none" ? "disabled" : "enabled";

        var options = model.Options?.ToDictionary(pair => pair.Key, pair => pair.Value.Clone(), StringComparer.Ordinal)
            ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        options.Remove("reasoning_effort");
        if (thinking is not null)
            options["thinking.type"] = JsonSerializer.SerializeToElement(thinking);

        return model with
        {
            ReasoningEffort = effort == "none" ? null : effort,
            Options = options,
            // DeepSeek ignores temperature in thinking mode, which is also its server default.
            Sampling = thinking == "disabled" ? model.Sampling : model.Sampling with { Temperature = null }
        };
    }

    private static string? NormalizeEffort(string? effort) => effort?.Trim().ToLowerInvariant() switch
    {
        null => null,
        "none" => "none",
        "minimal" or "low" => "low",
        "medium" or "high" or "xhigh" => "high",
        "max" or "ultra" => "max",
        _ => throw new ArgumentException("Unsupported DeepSeek reasoning effort.", nameof(effort))
    };

    private static string? ReadOption(LlmModel model, string key)
    {
        if (model.Options is null || !model.Options.TryGetValue(key, out var value))
            return null;
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new ArgumentException($"DeepSeek option '{key}' must be a non-empty string.", nameof(model));
        return value.GetString();
    }
}
