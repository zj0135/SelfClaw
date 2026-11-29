using System.Security.Cryptography;
using System.Text.Json;
using SelfClaw.AgentContracts.Tools.Dtos;

namespace SelfClaw.AgentCore.Runtime.Implementations;

internal sealed class AgentProgressGuard
{
    private string? _previous;
    private int _repetitions;

    internal void Reset()
    {
        _previous = null;
        _repetitions = 0;
    }

    internal bool Repeated(IReadOnlyList<AgentToolCall> calls, IReadOnlyList<AgentToolResult> results, int maximum)
    {
        var value = JsonSerializer.SerializeToElement(new
        {
            Calls = calls.Select(c => new { c.Name, c.Arguments }),
            Results = results
        }, AgentModelDataJson.Options);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            WriteCanonical(writer, value);
        var fingerprint = Convert.ToHexString(SHA256.HashData(stream.ToArray()));
        _repetitions = fingerprint == _previous ? _repetitions + 1 : 1;
        _previous = fingerprint;
        return _repetitions >= maximum;
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();
            foreach (var property in value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                writer.WritePropertyName(property.Name);
                WriteCanonical(writer, property.Value);
            }
            writer.WriteEndObject();
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            writer.WriteStartArray();
            foreach (var item in value.EnumerateArray())
                WriteCanonical(writer, item);
            writer.WriteEndArray();
        }
        else
        {
            value.WriteTo(writer);
        }
    }
}
