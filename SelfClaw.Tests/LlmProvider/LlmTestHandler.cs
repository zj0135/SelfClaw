using System.Net;
using System.Text;

namespace SelfClaw.Tests.LlmProvider;

internal sealed class LlmTestHandler : HttpMessageHandler
{
    internal List<CapturedLlmRequest> Requests { get; } = [];
    internal bool Disposed { get; private set; }
    internal Func<HttpRequestMessage, int, HttpResponseMessage>? Respond { get; init; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri ?? throw new InvalidOperationException("Missing request URI.");
        Requests.Add(new CapturedLlmRequest(uri,
            request.Headers.ToDictionary(header => header.Key, header => string.Join(",", header.Value), StringComparer.OrdinalIgnoreCase),
            request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
        return Respond?.Invoke(request, Requests.Count) ?? JsonResponse(uri.AbsolutePath switch
        {
            var path when path.EndsWith("/models") => """{"data":[],"has_more":false}""",
            var path when path.EndsWith("/responses") => """
                {"id":"resp_1","object":"response","created_at":0,"status":"completed","model":"test-model",
                 "output":[{"type":"message","id":"msg_1","status":"completed","role":"assistant",
                 "content":[{"type":"output_text","text":"ok","annotations":[]}]}]}
                """,
            var path when path.EndsWith("/messages") => """
                {"id":"msg_1","type":"message","role":"assistant","model":"test-model","content":[{"type":"text","text":"ok"}],
                 "stop_reason":"end_turn","stop_sequence":null,"usage":{"input_tokens":1,"output_tokens":1}}
                """,
            var path when path.EndsWith("/images/generations") => """{"created":0,"data":[{"b64_json":"aGk="}]}""",
            var path when path.EndsWith("/embeddings") => """
                {"object":"list","model":"test-model","data":[{"object":"embedding","index":0,"embedding":"AACAPw=="}],
                 "usage":{"prompt_tokens":1,"total_tokens":1}}
                """,
            _ => """
                {"id":"x","object":"chat.completion","created":0,"model":"test-model",
                 "choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}]}
                """
        });
    }

    internal static HttpResponseMessage JsonResponse(string body)
        => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    protected override void Dispose(bool disposing)
    {
        Disposed = true;
        base.Dispose(disposing);
    }
}
