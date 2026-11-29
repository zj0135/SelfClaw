using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.AI;

namespace SelfClaw.AgentCore.Runtime.Implementations;

internal static class AgentModelDataJson
{
    internal static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(AIJsonUtilities.DefaultOptions);
        var resolver = options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver();
        options.TypeInfoResolver = resolver.WithAddedModifier(info =>
        {
            if (!typeof(AIContent).IsAssignableFrom(info.Type) && !typeof(AIAnnotation).IsAssignableFrom(info.Type))
                return;
            // Error envelopes and progress fingerprints contain model data, never borrowed provider objects.
            foreach (var property in info.Properties)
                if (property.Name.Equals(nameof(AIContent.RawRepresentation), StringComparison.OrdinalIgnoreCase)
                    || property.Name.Equals(nameof(AIContent.AdditionalProperties), StringComparison.OrdinalIgnoreCase))
                    property.ShouldSerialize = (_, _) => false;
        });
        options.MakeReadOnly();
        return options;
    }
}
