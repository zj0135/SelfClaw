using System.Net.Http.Headers;
using SelfClaw.LlmProvider.Connections.Dtos;

namespace SelfClaw.LlmProvider.Transport.Implementations;

internal sealed class LlmCredentialHandler : DelegatingHandler
{
    private readonly LlmCredential _credential;

    internal LlmCredentialHandler(HttpMessageHandler inner, LlmCredential credential) : base(inner)
    {
        _credential = credential;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Apply(request);
        return base.SendAsync(request, cancellationToken);
    }

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Apply(request);
        return base.Send(request, cancellationToken);
    }

    private void Apply(HttpRequestMessage request)
    {
        // SDKs install their native authentication first; the connection is authoritative for every protocol.
        request.Headers.Remove("Authorization");
        request.Headers.Remove("x-api-key");
        switch (_credential.Kind)
        {
            case LlmCredentialKind.Bearer:
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _credential.Value);
                break;
            case LlmCredentialKind.Header when _credential.Name is { } name:
                request.Headers.Remove(name);
                request.Headers.Add(name, _credential.Value);
                break;
            case LlmCredentialKind.Query when _credential.Name is { } name && request.RequestUri is { } uri:
                request.RequestUri = RequestUriQuery.SetValue(uri, name, _credential.Value);
                break;
            default:
                throw new InvalidOperationException("The connection credential was not validated.");
        }
    }
}
