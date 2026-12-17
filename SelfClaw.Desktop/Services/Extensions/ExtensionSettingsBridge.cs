using System.Text.Json;
using System.Text.Json.Serialization;
using SelfClaw.Application.Extensions;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Desktop.Services.WebView;

namespace SelfClaw.Desktop.Services.Extensions;

internal sealed class ExtensionSettingsBridge : IDisposable
{
    private const string MessagePrefix = "extensions/";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly ExtensionWorkbenchService _workbench;
    private readonly WebViewHostChannel _channel;
    private readonly IUiDispatcher _dispatcher;
    private bool _disposed;

    public ExtensionSettingsBridge(
        ExtensionWorkbenchService workbench,
        WebViewHostChannel channel,
        IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(workbench);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(dispatcher);

        _workbench = workbench;
        _channel = channel;
        _dispatcher = dispatcher;
        _workbench.StateChanged += OnStateChanged;
    }

    public void Dispose()
    {
        _disposed = true;
        _workbench.StateChanged -= OnStateChanged;
    }

    private void OnStateChanged(long revision)
    {
        if (_disposed || _dispatcher.IsShuttingDown) return;
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.Post(() => OnStateChanged(revision));
            return;
        }
        _channel.PostPush(new { type = "extensions/state-changed", revision });
    }

    public async Task<object?> TryHandleAsync(
        string type,
        JsonElement payload,
        string? activeAgentId = null,
        nint ownerHandle = default,
        CancellationToken cancellationToken = default)
    {
        if (!type.StartsWith(MessagePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var requestId = ReadOptionalString(payload, "requestId");
        try
        {
            return type switch
            {
                "extensions/import-package" => await HandleImportAsync(type, requestId, payload, ownerHandle, cancellationToken).ConfigureAwait(false),
                "extensions/get-state" => new
                {
                    type,
                    requestId,
                    state = await _workbench.GetStateAsync(activeAgentId, cancellationToken).ConfigureAwait(false)
                },
                "extensions/list-effective-skills" => await HandleListEffectiveSkillsAsync(type, requestId, payload, activeAgentId, cancellationToken).ConfigureAwait(false),
                "extensions/set-enabled" => new
                {
                    type,
                    requestId,
                    ok = true,
                    revision = await _workbench.SetEnabledAsync(
                        ReadItemKey(payload),
                        ReadRequiredBoolean(payload, "enabled"),
                        cancellationToken).ConfigureAwait(false)
                },
                "extensions/delete" => new
                {
                    type,
                    requestId,
                    ok = true,
                    revision = await _workbench.DeleteAsync(ReadItemKey(payload), cancellationToken).ConfigureAwait(false)
                },
                "extensions/save-mcp" => await HandleSaveMcpAsync(type, requestId, payload, cancellationToken).ConfigureAwait(false),
                "extensions/test-mcp" => await HandleTestMcpAsync(type, requestId, payload, cancellationToken).ConfigureAwait(false),
                _ => new { type, requestId, error = $"Unsupported extension message type '{type}'." }
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new { type, requestId, error = exception.Message };
        }
    }

    private async Task<object> HandleImportAsync(
        string type,
        string? requestId,
        JsonElement payload,
        nint ownerHandle,
        CancellationToken cancellationToken)
    {
        var kind = ReadRequiredEnum<ExtensionKind>(payload, "kind");
        var imported = await _workbench.PickAndImportPackageAsync(ownerHandle, kind, cancellationToken).ConfigureAwait(false);
        if (imported is null)
        {
            return new { type, requestId, ok = false, cancelled = true };
        }

        return new
        {
            type,
            requestId,
            ok = true,
            package = imported.Package,
            revision = imported.Revision,
            summary = new
            {
                manifest = imported.Summary.Manifest,
                contentHash = imported.Summary.ContentHash,
                fileCount = imported.Summary.FileCount
            }
        };
    }

    private async Task<object> HandleListEffectiveSkillsAsync(
        string type,
        string? requestId,
        JsonElement payload,
        string? activeAgentId,
        CancellationToken cancellationToken)
    {
        var result = await _workbench.ListEffectiveSkillsAsync(
            ReadOptionalString(payload, "agentId"),
            activeAgentId,
            cancellationToken).ConfigureAwait(false);
        return new { type, requestId, agentId = result.Agent.Id, skills = result.Skills, revision = result.Revision };
    }

    private async Task<object> HandleSaveMcpAsync(
        string type,
        string? requestId,
        JsonElement payload,
        CancellationToken cancellationToken)
    {
        var result = await _workbench.SaveMcpServerAsync(ReadSaveMcpServerCommand(payload), cancellationToken).ConfigureAwait(false);
        return new { type, requestId, server = result.Server, revision = result.Revision };
    }

    private async Task<object> HandleTestMcpAsync(
        string type,
        string? requestId,
        JsonElement payload,
        CancellationToken cancellationToken)
    {
        var result = await _workbench.TestMcpServerAsync(ReadRequiredString(payload, "id"), cancellationToken).ConfigureAwait(false);
        return new { type, requestId, result = result.Result, revision = result.Revision };
    }

    private static SaveMcpServerCommand ReadSaveMcpServerCommand(JsonElement payload)
        => new(
            ReadOptionalString(payload, "id"),
            ReadOptionalString(payload, "displayName") ?? ReadRequiredString(payload, "name"),
            ReadRequiredEnum<McpTransportKind>(payload, "transport"),
            ReadOptionalString(payload, "command"),
            ReadStringArray(payload, "arguments"),
            ReadOptionalString(payload, "workingDirectoryMode"),
            ReadOptionalBoolean(payload, "requiresWorkspace") ?? false,
            ReadEntries(payload, "environment"),
            ReadOptionalString(payload, "endpoint"),
            ReadOptionalString(payload, "transportMode"),
            ReadOptionalInt32(payload, "connectionTimeoutSeconds"),
            ReadEntries(payload, "headers"),
            ReadOptionalBoolean(payload, "enabled"));

    private static IReadOnlyList<McpKeyValueCommand> ReadEntries(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new ArgumentException($"Property '{propertyName}' must be an array.");
        }

        return element.Deserialize<McpKeyValueCommand[]>(JsonOptions) ?? [];
    }

    private static IReadOnlyList<string> ReadStringArray(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var element))
        {
            throw new ArgumentException($"Array property '{propertyName}' is required.");
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new ArgumentException($"Property '{propertyName}' must be an array.");
        }

        return element.EnumerateArray().Select(item =>
            item.ValueKind == JsonValueKind.String
                ? item.GetString()!
                : throw new ArgumentException($"Property '{propertyName}' must contain only strings.")).ToArray();
    }

    private static ExtensionItemKey ReadItemKey(JsonElement payload)
        => new(
            ReadRequiredEnum<ExtensionKind>(payload, "kind"),
            ReadRequiredString(payload, "id"));

    private static TEnum ReadRequiredEnum<TEnum>(JsonElement payload, string propertyName)
        where TEnum : struct, Enum
    {
        if (!payload.TryGetProperty(propertyName, out var element))
        {
            throw new ArgumentException($"Property '{propertyName}' is required.");
        }

        var result = element.Deserialize<TEnum>(JsonOptions);
        return Enum.IsDefined(result)
            ? result
            : throw new ArgumentException($"Property '{propertyName}' has an unsupported value.");
    }

    private static bool ReadRequiredBoolean(JsonElement payload, string propertyName)
        => ReadOptionalBoolean(payload, propertyName)
            ?? throw new ArgumentException($"Boolean property '{propertyName}' is required.");

    private static bool? ReadOptionalBoolean(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return element.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? element.GetBoolean()
            : throw new ArgumentException($"Property '{propertyName}' must be a boolean.");
    }

    private static int? ReadOptionalInt32(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return element.TryGetInt32(out var value)
            ? value
            : throw new ArgumentException($"Property '{propertyName}' must be an integer.");
    }

    private static string ReadRequiredString(JsonElement payload, string propertyName)
        => ReadOptionalString(payload, propertyName)
            ?? throw new ArgumentException($"String property '{propertyName}' is required.");

    private static string? ReadOptionalString(JsonElement payload, string propertyName)
    {
        if (!payload.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = element.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
