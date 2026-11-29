using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Profiles.Dtos;

namespace SelfClaw.LlmProvider.Client.Implementations;

internal static class LlmInputValidation
{
    internal static void ValidateConnection(LlmConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(connection.VendorId);
        if (connection.Endpoint is not { IsAbsoluteUri: true, Scheme: "https" or "http" })
            throw new ArgumentException("A provider endpoint must be an absolute HTTP(S) URI.", nameof(connection));
        ArgumentNullException.ThrowIfNull(connection.Credential);
        var credential = connection.Credential;
        ArgumentException.ThrowIfNullOrWhiteSpace(credential.Value);
        if (!Enum.IsDefined(credential.Kind))
            throw new ArgumentException("Unknown credential kind.", nameof(connection));
        if (credential.Kind is LlmCredentialKind.Header or LlmCredentialKind.Query)
            ArgumentException.ThrowIfNullOrWhiteSpace(credential.Name);
        if (credential.Kind == LlmCredentialKind.Header)
        {
            using var request = new HttpRequestMessage();
            request.Headers.Add(credential.Name ?? string.Empty, credential.Value);
        }
    }

    internal static void ValidateModel(LlmModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(model.ModelId);
        if (model.Protocol is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(model.Protocol);
        if (model.Limits.MaxOutputTokens is <= 0 || model.Limits.ContextWindowTokens is <= 0)
            throw new ArgumentOutOfRangeException(nameof(model), "Declared token limits must be positive.");
    }
}
