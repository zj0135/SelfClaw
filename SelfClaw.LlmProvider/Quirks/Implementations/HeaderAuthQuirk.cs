
using SelfClaw.LlmProvider.Errors;
using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Transport.Implementations;
using SelfClaw.LlmProvider.Quirks.Abstractions;
using SelfClaw.LlmProvider.Quirks.Dtos;

namespace SelfClaw.LlmProvider.Quirks.Implementations;

/// <summary>
/// 用描述符声明的认证方式覆盖 SDK 的默认放置。用于 Azure 这类要求 <c>api-key</c> 头而不是
/// <c>Authorization: Bearer</c> 的端点。
/// </summary>
internal sealed class HeaderAuthQuirk : ILlmRequestQuirk
{
    internal const string QuirkId = "header-auth";
    private const string HeaderNameParameter = "header";

    public string Id => QuirkId;

    public HttpMessageHandler Wrap(HttpMessageHandler inner, LlmQuirkContext context)
    {
        var name = context.Parameters.GetValueOrDefault(HeaderNameParameter)
            ?? context.Connection.Credential.Name
            ?? throw new LlmProviderException(
                $"The '{QuirkId}' quirk needs a header name, either as its 'header' parameter or on the credential.");
        return new LlmCredentialHandler(inner,
            new LlmCredential(LlmCredentialKind.Header, context.Connection.Credential.Value, name));
    }
}
